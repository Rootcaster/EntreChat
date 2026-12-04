using System;
using System.Collections.Generic;
using System.Diagnostics;
using Dalamud.Game.Text;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Client.UI.Shell;

namespace EntreChat;

/// <summary>Joue une chorégraphie : déclenche chaque repère à son heure.</summary>
public sealed class Player
{
    private enum EvKind
    {
        /// <summary>Affiché chez soi seulement.</summary>
        Local,
        /// <summary>Ligne envoyée dans le chat du jeu.</summary>
        Chat,
        /// <summary>Macro du joueur à exécuter.</summary>
        Macro,
    }

    private readonly record struct Ev(double Time, EvKind Kind, string Line, int Set = 0, int Number = 0);

    private readonly Configuration config;
    private readonly Stopwatch clock = new();
    private readonly List<Ev> events = [];
    private readonly Queue<Ev> outbox = new();
    private double basePos;
    private double duration;
    private double countLeft;
    private int next;
    private int lastCount;
    private bool rehearsal;
    private DateTime lastSend = DateTime.MinValue;
    private Choreography? armed;

    public Player(Configuration config) => this.config = config;

    public bool Playing { get; private set; }

    public bool Paused { get; private set; }

    /// <summary>Vrai : on attend le mot de départ dans le chat.</summary>
    public bool Armed => this.armed != null;

    /// <summary>Position de la tête de lecture, en secondes. Elle ne bouge pas pendant le décompte.</summary>
    public double Position => this.basePos + (this.clock.IsRunning && this.countLeft <= 0 ? this.clock.Elapsed.TotalSeconds : 0);

    /// <summary>Secondes de décompte restantes avant que la lecture démarre. 0 hors décompte.</summary>
    public double CountdownLeft => this.countLeft <= 0 ? 0 : Math.Max(0, this.countLeft - (this.clock.IsRunning ? this.clock.Elapsed.TotalSeconds : 0));

    /// <summary>
    /// Lance la lecture depuis la tête de lecture. Avec décompte au tout début ou sur demande ;
    /// sans décompte quand on reprend en cours de route.
    /// </summary>
    public void Start(Choreography c, bool? countdown = null)
    {
        this.armed = null;
        this.outbox.Clear();
        this.rehearsal = this.config.Rehearsal;
        this.duration = c.Duration;
        var skipped = this.Build(c);
        if (this.basePos < 0 || this.basePos >= this.duration) this.basePos = 0;
        this.countLeft = countdown ?? this.basePos <= 0 ? Math.Max(0, this.config.Countdown) : 0;
        this.lastCount = int.MaxValue;
        this.SkipTo(this.basePos);
        this.Playing = true;
        this.Paused = false;
        this.clock.Restart();
        if (skipped > 0) Print($"Attention : {skipped} repère(s) dépassent la limite du jeu ({ChatLimits.MaxBytes} octets) et ne seront pas envoyés.");
        if (this.countLeft <= 0) this.Announce();
        this.RememberRun();
    }

    /// <summary>Reprend à une position précise, sans décompte : sert à rattraper une lecture interrompue.</summary>
    public void StartAt(Choreography c, double pos)
    {
        this.Halt();
        this.basePos = Math.Max(0, pos);
        this.Start(c, false);
    }

    /// <summary>Attend le mot de départ. La lecture partira de la tête de lecture, après le décompte.</summary>
    public void Arm(Choreography c)
    {
        var pos = this.Playing ? 0 : this.basePos;
        this.Stop();
        this.basePos = pos;
        this.armed = c;
    }

    public void TogglePause()
    {
        if (!this.Playing) return;
        if (this.Paused)
        {
            this.clock.Restart();
            this.Paused = false;
        }
        else
        {
            if (this.countLeft > 0) this.countLeft = Math.Max(0.01, this.CountdownLeft);
            else this.basePos = this.Position;
            this.clock.Reset();
            this.Paused = true;
        }

        this.RememberRun();
    }

    public void Stop()
    {
        this.Halt();
        this.ForgetRun();
    }

    /// <summary>Arrête tout sans effacer la lecture notée : au déchargement du plugin, elle reste proposée à la reprise.</summary>
    public void Halt()
    {
        this.Playing = false;
        this.Paused = false;
        this.armed = null;
        this.clock.Reset();
        this.basePos = 0;
        this.countLeft = 0;
        this.outbox.Clear();
    }

    /// <summary>Déplace la tête de lecture. Les repères déjà passés ne sont pas rejoués.</summary>
    public void Seek(double pos)
    {
        this.basePos = Math.Max(0, pos);
        if (this.clock.IsRunning && this.countLeft <= 0) this.clock.Restart();
        this.SkipTo(this.basePos);
    }

    /// <summary>À appeler quand un déplacement de la tête de lecture est terminé, pour noter la nouvelle position.</summary>
    public void CommitSeek()
    {
        if (this.Playing) this.RememberRun();
    }

    /// <summary>À appeler à chaque frame.</summary>
    public void Update()
    {
        if (this.outbox.Count > 0 && (DateTime.UtcNow - this.lastSend).TotalSeconds >= this.config.SendDelay)
        {
            this.lastSend = DateTime.UtcNow;
            var ev = this.outbox.Dequeue();
            try
            {
                if (ev.Kind == EvKind.Macro) RunMacro(ev.Set, ev.Number);
                else SendChat(ev.Line);
            }
            catch (Exception e)
            {
                Plugin.Log.Error(e, "Envoi impossible : {Line}", ev.Line);
            }
        }

        if (!this.Playing || this.Paused) return;
        if (this.countLeft > 0)
        {
            var left = this.CountdownLeft;
            if (left > 0)
            {
                var count = (int)Math.Ceiling(left);
                if (count < this.lastCount)
                {
                    this.lastCount = count;
                    Print($"Départ dans {count}…");
                }

                return;
            }

            this.countLeft = 0;
            this.clock.Restart();
            this.Announce();
        }

        var pos = this.Position;
        while (this.next < this.events.Count && this.events[this.next].Time <= pos)
        {
            var ev = this.events[this.next++];
            if (ev.Kind == EvKind.Local) Print(ev.Line);
            else if (this.rehearsal) Print("[Répétition] " + ev.Line);
            else this.outbox.Enqueue(ev);
        }

        if (pos >= this.duration)
        {
            // Pas de Stop() : il viderait les derniers messages encore en file.
            this.Playing = false;
            this.clock.Reset();
            this.basePos = 0;
            this.ForgetRun();
            Print("Chorégraphie terminée.");
        }
    }

    /// <summary>Lance la chorégraphie en attente si le mot de départ passe dans le chat.</summary>
    public void OnChat(string text)
    {
        if (this.armed == null) return;
        var word = this.config.TriggerWord.Trim();
        if (word.Length == 0 || !text.Contains(word, StringComparison.OrdinalIgnoreCase)) return;
        this.Start(this.armed, true);
    }

    /// <summary>Déclenche un seul repère tout de suite, pour l'essayer.</summary>
    public void Test(Track t, Cue c)
    {
        var line = LineFor(t, c);
        if (line.Length == 0) return;
        if (t.Kind == TrackKind.Echo) Print(line);
        else if (this.config.Rehearsal) Print("[Répétition] " + line);
        else if (TooLong(t, c)) Print($"Repère trop long pour le jeu ({ChatLimits.Bytes(line)} / {ChatLimits.MaxBytes} octets) : non envoyé.");
        else this.outbox.Enqueue(EventFor(t, c, line));
    }

    /// <summary>Ce que le repère enverra : la ligne de chat complète, ou la description de la macro. Vide si le repère est inutilisable.</summary>
    public static string LineFor(Track t, Cue c)
    {
        var text = c.Text.Trim();
        if (text.Length == 0) return "";
        switch (t.Kind)
        {
            case TrackKind.Emote:
                if (!text.StartsWith('/')) text = "/" + text;
                return t.Silent && !text.EndsWith(" motion", StringComparison.Ordinal) ? text + " motion" : text;
            case TrackKind.Echo:
                return text;
            case TrackKind.Macro:
                return Macros.TryNumber(text, out var number) ? Macros.Label(Macros.SetOf(t), number) : "";
            default:
                var prefix = Channels.All[Math.Clamp(t.Channel, 0, Channels.All.Length - 1)].Prefix;
                if (prefix.Length > 0) return prefix + " " + text;
                return text.StartsWith('/') ? text : "";
        }
    }

    /// <summary>Vrai si la ligne dépasse ce que le chat du jeu accepte. Les échos et les macros ne sont pas concernés.</summary>
    public static bool TooLong(Track t, Cue c) =>
        t.Kind is TrackKind.Text or TrackKind.Emote && ChatLimits.Bytes(LineFor(t, c)) > ChatLimits.MaxBytes;

    /// <summary>
    /// Lecture notée dans la configuration et pas terminée : la chorégraphie, et la position où elle en serait maintenant.
    /// Efface la note si elle n'a plus de sens.
    /// </summary>
    public bool TryGetInterrupted(out Choreography choreography, out double position, out bool paused)
    {
        choreography = null!;
        position = 0;
        paused = false;
        if (!this.config.RunActive || this.Playing) return false;
        var list = this.config.Choreographies;
        var i = this.config.RunIndex;
        if (i < 0 || i >= list.Count || list[i].Name != this.config.RunName)
        {
            this.ForgetRun();
            return false;
        }

        choreography = list[i];
        paused = this.config.RunPausedAt >= 0;
        position = paused ? this.config.RunPausedAt : (DateTime.UtcNow - new DateTime(this.config.RunStartTicks, DateTimeKind.Utc)).TotalSeconds;
        position = Math.Max(0, position);
        if (position >= choreography.Duration)
        {
            this.ForgetRun();
            return false;
        }

        return true;
    }

    /// <summary>Nom d'une macro du joueur, ou vide si elle n'existe pas.</summary>
    public static unsafe string MacroName(int set, int number)
    {
        try
        {
            var module = RaptureMacroModule.Instance();
            if (module == null || number is < 0 or >= Macros.Count) return "";
            var macro = module->GetMacro((uint)set, (uint)number);
            return macro == null || !macro->IsNotEmpty() ? "" : macro->Name.ToString();
        }
        catch (Exception)
        {
            return "";
        }
    }

    public static void Print(string text) =>
        Plugin.ChatGui.Print(new XivChatEntry { Message = "[EntreChat] " + text, Type = XivChatType.Echo });

    private static Ev EventFor(Track t, Cue c, string line) =>
        t.Kind == TrackKind.Macro && Macros.TryNumber(c.Text, out var number)
            ? new Ev(c.Time, EvKind.Macro, line, Macros.SetOf(t), number)
            : new Ev(c.Time, EvKind.Chat, line);

    private void Announce()
    {
        var mode = this.rehearsal ? " (répétition : rien n'est envoyé aux autres)" : "";
        Print(this.basePos > 0 ? $"Reprise à {FormatClock(this.basePos)}{mode}." : $"C'est parti !{mode}");
        this.lastCount = 0;
    }

    private static string FormatClock(double seconds)
    {
        var m = (int)(seconds / 60);
        return $"{m:00}:{(int)(seconds - (m * 60)):00}";
    }

    /// <summary>Note la lecture en cours dans la configuration, pour la retrouver après un plantage.</summary>
    private void RememberRun()
    {
        var c = this.config.ActiveChoreography;
        this.config.RunActive = true;
        this.config.RunIndex = this.config.Active;
        this.config.RunName = c.Name;
        this.config.RunPausedAt = this.Paused ? this.Position : -1;
        this.config.RunStartTicks = DateTime.UtcNow.AddSeconds(this.CountdownLeft - this.Position).Ticks;
        this.config.Save();
    }

    private void ForgetRun()
    {
        if (!this.config.RunActive) return;
        this.config.RunActive = false;
        this.config.RunPausedAt = -1;
        this.config.Save();
    }

    /// <summary>Prépare la liste des événements. Renvoie le nombre de repères écartés parce que trop longs pour le jeu.</summary>
    private int Build(Choreography c)
    {
        var skipped = 0;
        this.events.Clear();
        foreach (var t in c.Tracks)
        {
            foreach (var cue in t.Cues)
            {
                var line = LineFor(t, cue);
                if (line.Length == 0 || cue.Time > c.Duration) continue;
                if (t.Kind == TrackKind.Echo)
                {
                    if (cue.Lead > 0 && cue.Time - cue.Lead >= 0)
                        this.events.Add(new Ev(cue.Time - cue.Lead, EvKind.Local, $"Dans {cue.Lead:0.#} s : {line}"));
                    this.events.Add(new Ev(cue.Time, EvKind.Local, ">> " + line));
                }
                else if (TooLong(t, cue))
                {
                    skipped++;
                }
                else
                {
                    this.events.Add(EventFor(t, cue, line));
                }
            }
        }

        this.events.Sort((a, b) => a.Time.CompareTo(b.Time));
        return skipped;
    }

    private void SkipTo(double pos)
    {
        this.next = 0;
        while (this.next < this.events.Count && this.events[this.next].Time < pos) this.next++;
    }

    private static unsafe void RunMacro(int set, int number)
    {
        var module = RaptureMacroModule.Instance();
        var shell = RaptureShellModule.Instance();
        if (module == null || shell == null) return;
        var macro = module->GetMacro((uint)set, (uint)number);
        if (macro == null || !macro->IsNotEmpty())
        {
            Print($"{Macros.Label(set, number)} : elle est vide, rien n'a été lancé.");
            return;
        }

        shell->ExecuteMacro(macro);
    }

    private static unsafe void SendChat(string line)
    {
        line = line.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (line.Length == 0) return;
        var str = Utf8String.FromString(line);
        try
        {
            str->SanitizeString((AllowedEntities)0x27F, null);
            if (str->Length is 0 or > ChatLimits.MaxBytes)
            {
                Plugin.Log.Warning("Message vide ou trop long, non envoyé.");
                return;
            }

            UIModule.Instance()->ProcessChatBoxEntry(str);
        }
        finally
        {
            str->Dtor(true);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.Text;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Client.UI.Shell;

namespace EntreChat;

/// <summary>Un repère à venir, pour la fenêtre de scène et le prompteur.</summary>
public readonly record struct Upcoming(double Time, TrackKind Kind, string Text, bool Manual, string Line);

/// <summary>Joue une chorégraphie : déclenche chaque repère à son heure.</summary>
public sealed class Player
{
    private enum EvKind
    {
        /// <summary>Affiché chez soi seulement.</summary>
        Local,
        /// <summary>Rappel privé : affiché chez soi, et en grand si le réglage le demande.</summary>
        Echo,
        /// <summary>Ligne envoyée dans le chat du jeu.</summary>
        Chat,
        /// <summary>Macro du joueur à exécuter.</summary>
        Macro,
        /// <summary>Changement de cible, juste avant le repère qui suit.</summary>
        Target,
        /// <summary>Changement d'état d'un mod Penumbra.</summary>
        Mod,
    }

    private readonly record struct Ev(double Time, EvKind Kind, string Line, int Set = 0, int Number = 0, string Big = "", Cue? Mod = null);

    private readonly Configuration config;
    private readonly Stopwatch clock = new();
    private bool restoreMods;
    private readonly List<Ev> events = [];
    private readonly Queue<Ev> outbox = new();
    private double basePos;
    private double duration;
    private double countLeft;
    private int next;
    private int lastCount;
    private bool rehearsal;
    private DateTime lastSend = DateTime.MinValue;

    private DateTime lastCheck = DateTime.MinValue;

    public Player(Configuration config) => this.config = config;

    /// <summary>Les signaux et les réponses de vérification partent toujours dans le canal Groupe, sans réglage.</summary>
    private const string SignalPrefix = "/p";

    /// <summary>Appelé pour chaque rappel privé, avec le texte à afficher en grand.</summary>
    public event Action<string>? EchoShown;
    /// <summary>Le top de départ, à afficher en très grand : c'est le moment de lancer la musique.</summary>
    public event Action<string>? TopShown;

    public bool Playing { get; private set; }

    public bool Paused { get; private set; }

    /// <summary>Vrai : on écoute les signaux d'un concert dans le chat.</summary>
    public bool Armed => this.config.ListenConcert.Length > 0;

    /// <summary>Concert écouté, ou vide.</summary>
    public string Concert => this.config.ListenConcert;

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
        if (c.NeedsRole)
        {
            Print("Choisis d'abord ton rôle dans la fenêtre d'EntreChat (« Je joue »).");
            return;
        }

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

    /// <summary>Écoute les signaux d'un concert : le meneur lancera les chansons pour tout le groupe. Vide : n'écoute plus.</summary>
    public void Listen(string concert)
    {
        this.config.ListenConcert = Library.Clean(concert);
        this.config.Save();
    }

    /// <summary>Envoie un signal de concert dans le chat. On écoute aussi ce concert, pour partir en même temps que les autres.</summary>
    public void SendSignal(string concert, string signal)
    {
        if (concert.Length == 0) return;
        if (this.config.ListenConcert != concert) this.Listen(concert);
        this.outbox.Enqueue(new Ev(0, EvKind.Chat, $"{SignalPrefix} {signal}"));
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
        this.clock.Reset();
        this.basePos = 0;
        this.countLeft = 0;
        this.outbox.Clear();

        // Un arrêt remet toujours les mods comme avant : on ne reste pas coincé dans un état de spectacle.
        this.restoreMods = false;
        Plugin.Penumbra?.Restore();
    }

    /// <summary>Applique le repère de mod : un réglage temporaire dans Penumbra, sur son propre personnage.</summary>
    private static void ApplyMod(Cue c)
    {
        var problem = Plugin.Penumbra.Apply(c.Text.Trim(), c.ModName, c.Group, c.Options, c.Redraw);
        if (problem.Length > 0) Print($"Mod « {ModLabel(c)} » inchangé : {problem}.");
    }

    private static string ModLabel(Cue c) => c.ModName.Length > 0 ? c.ModName : c.Text.Trim();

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
            var ev = this.outbox.Dequeue();

            // Un changement de cible n'est pas un message : le repère qui le suit part dès l'image suivante.
            if (ev.Kind is not (EvKind.Target or EvKind.Mod)) this.lastSend = DateTime.UtcNow;
            try
            {
                if (ev.Kind == EvKind.Mod) ApplyMod(ev.Mod!);
                else if (ev.Kind == EvKind.Target) ApplyTarget(ev.Line);
                else if (ev.Kind == EvKind.Macro) RunMacro(ev.Set, ev.Number);
                else SendChat(ev.Line);
            }
            catch (Exception e)
            {
                Plugin.Log.Error(e, "Envoi impossible : {Line}", ev.Line);
            }
        }

        // Fin de chorégraphie : une fois les derniers envois partis, les mods reviennent comme avant.
        if (this.restoreMods && !this.Playing && this.outbox.Count == 0)
        {
            this.restoreMods = false;
            if (!this.config.KeepMods) Plugin.Penumbra.Restore();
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
            else if (ev.Kind == EvKind.Echo) this.ShowEcho(ev.Line, ev.Big);
            else if (this.rehearsal) Print("[Répétition] " + (ev.Kind == EvKind.Target ? (ev.Line == Targets.None ? "(aucune cible)" : $"(cible {ev.Line})") : ev.Line));
            else this.outbox.Enqueue(ev);
        }

        if (pos >= this.duration)
        {
            // Pas de Stop() : il viderait les derniers messages encore en file.
            this.Playing = false;
            this.clock.Reset();
            this.basePos = 0;
            this.ForgetRun();
            this.restoreMods = true;
            Print("Chorégraphie terminée.");
        }
    }

    /// <summary>Réagit aux signaux du concert écouté : lancer une chanson, pause, reprise, arrêt, pour tout le groupe à la fois.</summary>
    public void OnChat(string text)
    {
        var concert = this.config.ListenConcert;
        switch (Signal.Parse(text, concert, out var number, out var pos, out var prints))
        {
            case SignalKind.Check:
                // Une réponse par vérification : on ne se laisse pas entraîner à inonder le canal.
                if ((DateTime.UtcNow - this.lastCheck).TotalSeconds < 5) return;
                this.lastCheck = DateTime.UtcNow;
                var songs = this.config.Choreographies.Where(x => x.Folder == concert).ToList();
                var noRole = Enumerable.Range(0, songs.Count).Where(i => songs[i].NeedsRole).Select(i => i + 1).ToList();
                var answer = Signal.Compare(concert, prints, songs.Select(Library.Fingerprint).ToList(), noRole, out _);
                this.outbox.Enqueue(new Ev(0, EvKind.Chat, $"{SignalPrefix} {answer}"));
                return;

            case SignalKind.Stop:
                if (!this.Playing) return;
                this.Stop();
                Print("Arrêt demandé par le signal du concert.");
                return;

            case SignalKind.Pause:
                if (!this.Playing || this.Paused) return;
                this.TogglePause();
                Print($"Pause demandée par le signal du concert. « {Signal.Resume(concert)} » relance la lecture.");
                return;

            case SignalKind.Resume:
                if (this.Playing && this.Paused) this.TogglePause();
                return;

            case SignalKind.Start:
                var song = Library.Song(this.config, concert, number);
                if (song == null)
                {
                    Print($"Signal reçu, mais le concert « {concert} » n'a pas de chanson n° {number} chez toi.");
                    return;
                }

                if (song.NeedsRole)
                {
                    Print($"Signal reçu pour « {song.Name} », mais tu n'as pas choisi ton rôle : elle n'est pas lancée.");
                    return;
                }

                this.Halt();
                this.config.Active = this.config.Choreographies.IndexOf(song);
                this.basePos = pos < song.Duration ? pos : 0;
                Print($"Concert « {concert} », chanson n° {number} : {song.Name}");
                this.Start(song, true);
                return;
        }
    }

    /// <summary>Vrai si une lecture ou une attente est en cours : il faut alors écouter le chat.</summary>
    public bool Listening => this.Armed;

    /// <summary>Déclenche un seul repère tout de suite, pour l'essayer.</summary>
    public void Test(Track t, Cue c)
    {
        var line = LineFor(t, c);
        if (line.Length == 0 || t.Kind == TrackKind.Place) return;
        if (t.Kind == TrackKind.Echo) this.ShowEcho(line, line);
        else if (t.Kind == TrackKind.Text && t.Manual) Print("[À taper] " + line);
        else if (t.Kind == TrackKind.Mod && !this.config.Rehearsal) this.outbox.Enqueue(new Ev(c.Time, EvKind.Mod, line, Mod: c));
        else if (this.config.Rehearsal) Print("[Répétition] " + TargetPrefix(t, c) + line);
        else if (TooLong(t, c)) Print($"Repère trop long pour le jeu ({ChatLimits.Bytes(line)} / {ChatLimits.MaxBytes} octets) : non envoyé.");
        else
        {
            if (TargetOf(t, c) is { Length: > 0 } target) this.outbox.Enqueue(new Ev(c.Time, EvKind.Target, target));
            this.outbox.Enqueue(EventFor(t, c, line));
        }
    }

    /// <summary>Ce que le repère enverra : la ligne de chat complète, ou la description de la macro. Vide si le repère est inutilisable.</summary>
    public static string LineFor(Track t, Cue c)
    {
        var text = c.Text.Replace('\r', ' ').Replace('\n', ' ').Trim();

        // Un repère de mod dit quel mod, quel groupe d'options et quels choix. Sans mod ni groupe, il est inutilisable.
        if (t.Kind == TrackKind.Mod)
            return text.Length == 0 || c.Group.Length == 0 ? "" : $"Mod {ModLabel(c)} · {c.Group} : {(c.Options.Count == 0 ? "rien de coché" : string.Join(", ", c.Options))}";

        // Un placement vaut par sa position : son nom est facultatif.
        if (t.Kind == TrackKind.Place) return text.Length > 0 ? text : "Placement";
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

    /// <summary>
    /// Cible demandée par un repère de texte ou d'emote, ou vide s'il ne touche pas à la cible.
    /// <see cref="Targets.None"/> : désélectionner. « &lt;t&gt; », « &lt;f&gt; »… : désignation du jeu. Sinon le nom d'un personnage.
    /// </summary>
    public static string TargetOf(Track t, Cue c)
    {
        if (t.Kind != TrackKind.Emote && !(t.Kind == TrackKind.Text && !t.Manual)) return "";
        return (c.Target ?? "").Replace('"', ' ').Trim();
    }

    /// <summary>Ce que le repère fera de la cible, en clair, ou vide.</summary>
    public static string TargetLabel(Track t, Cue c)
    {
        var target = TargetOf(t, c);
        return target.Length == 0 ? "" : target == Targets.None ? "aucune cible" : "cible " + target;
    }

    private static string TargetPrefix(Track t, Cue c) => TargetLabel(t, c) is { Length: > 0 } label ? $"({label}) " : "";

    /// <summary>Change la cible du joueur. Un nom se cherche parmi les personnages affichés autour de lui.</summary>
    private static void ApplyTarget(string target)
    {
        if (target == Targets.None)
        {
            Plugin.TargetManager.Target = null;
            return;
        }

        if (target.StartsWith('<'))
        {
            SendChat("/target " + target);
            return;
        }

        Targets.Split(target, out var name, out var world);
        var me = Plugin.ObjectTable[0];
        var found = Plugin.ObjectTable
            .OfType<IPlayerCharacter>()
            .Where(p => string.Equals(p.Name.TextValue, name, StringComparison.OrdinalIgnoreCase)
                        && (world.Length == 0 || string.Equals(p.HomeWorld.ValueNullable?.Name.ExtractText() ?? "", world, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(p => me == null ? 0 : Vector3.DistanceSquared(p.Position, me.Position))
            .FirstOrDefault();
        if (found == null) Print($"Cible introuvable près de toi : {target}. La cible n'a pas changé.");
        else Plugin.TargetManager.Target = found;
    }

    /// <summary>Vrai si la ligne dépasse ce que le chat du jeu accepte. Les échos, les macros et le prompteur ne sont pas concernés.</summary>
    public static bool TooLong(Track t, Cue c) =>
        ((t.Kind == TrackKind.Text && !t.Manual) || t.Kind == TrackKind.Emote) && ChatLimits.Bytes(LineFor(t, c)) > ChatLimits.MaxBytes;

    /// <summary>Les prochains repères que ce joueur jouera ou devra taper, à partir d'une position.</summary>
    public static List<Upcoming> NextCues(Choreography c, double pos, int max)
    {
        var list = new List<Upcoming>();
        foreach (var t in c.Tracks)
        {
            if (!c.IsMine(t)) continue;
            foreach (var cue in t.Cues)
            {
                if (cue.Time < pos || cue.Time > c.Duration) continue;
                var line = LineFor(t, cue);
                if (line.Length == 0) continue;
                var text = t.Kind is TrackKind.Text or TrackKind.Echo ? cue.Text.Replace('\n', ' ').Trim() : line;
                list.Add(new Upcoming(cue.Time, t.Kind, text, t.Kind == TrackKind.Text && t.Manual, line));
            }
        }

        list.Sort((a, b) => a.Time.CompareTo(b.Time));
        if (list.Count > max) list.RemoveRange(max, list.Count - max);
        return list;
    }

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

        // La bibliothèque a pu changer l'ordre depuis : on retrouve alors la chorégraphie par son nom.
        if (i < 0 || i >= list.Count || list[i].Name != this.config.RunName) i = list.FindIndex(x => x.Name == this.config.RunName);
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

    /// <summary>Joue un des sons de chat du jeu (&lt;se.1&gt; à &lt;se.16&gt;).</summary>
    public static void PlaySound(int number)
    {
        if (number is < 1 or > 16) return;
        try
        {
            UIGlobals.PlayChatSoundEffect((uint)number);
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Son impossible.");
        }
    }

    public static void Print(string text) =>
        Plugin.ChatGui.Print(new XivChatEntry { Message = "[EntreChat] " + text, Type = XivChatType.Echo });

    private static Ev EventFor(Track t, Cue c, string line) =>
        t.Kind == TrackKind.Macro && Macros.TryNumber(c.Text, out var number)
            ? new Ev(c.Time, EvKind.Macro, line, Macros.SetOf(t), number)
            : new Ev(c.Time, EvKind.Chat, line);

    private void ShowEcho(string line, string big)
    {
        Print(line);
        PlaySound(this.config.EchoSound);
        if (this.config.BigEcho) this.EchoShown?.Invoke(big);
    }

    private void Announce()
    {
        var mode = this.rehearsal ? " (répétition : rien n'est envoyé aux autres)" : "";
        if (this.basePos > 0)
        {
            Print($"Reprise à {FormatClock(this.basePos)}{mode}.");
        }
        else
        {
            // Le top de départ : en très grand et avec un son, quel que soit le réglage des rappels,
            // parce qu'à cet instant on regarde le bouton « play » de la musique, pas le chat.
            Print($"TOP MUSIQUE ! Lance la musique maintenant.{mode}");
            PlaySound(this.config.EchoSound > 0 ? this.config.EchoSound : 1);
            this.TopShown?.Invoke("TOP MUSIQUE");
        }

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

    /// <summary>
    /// Prépare la liste des événements : seulement les lignes du rôle choisi.
    /// Renvoie le nombre de repères écartés parce que trop longs pour le jeu.
    /// </summary>
    private int Build(Choreography c)
    {
        var skipped = 0;
        this.events.Clear();
        foreach (var t in c.Tracks)
        {
            if (!c.IsMine(t)) continue;
            foreach (var cue in t.Cues)
            {
                var line = LineFor(t, cue);
                if (line.Length == 0 || cue.Time > c.Duration) continue;

                // Un placement ne déclenche rien : sa marque se dessine au sol, d'après le temps.
                if (t.Kind == TrackKind.Place) continue;
                if (t.Kind == TrackKind.Echo)
                {
                    if (cue.Lead > 0 && cue.Time - cue.Lead >= 0)
                        this.events.Add(new Ev(cue.Time - cue.Lead, EvKind.Echo, $"Dans {cue.Lead:0.#} s : {line}", Big: $"Dans {cue.Lead:0.#} s : {line}"));
                    this.events.Add(new Ev(cue.Time, EvKind.Echo, ">> " + line, Big: line));
                }
                else if (t.Kind == TrackKind.Text && t.Manual)
                {
                    this.events.Add(new Ev(cue.Time, EvKind.Local, "[À taper] " + line));
                }
                else if (t.Kind == TrackKind.Mod)
                {
                    this.events.Add(new Ev(cue.Time, EvKind.Mod, line, Mod: cue));
                }
                else if (TooLong(t, cue))
                {
                    skipped++;
                }
                else
                {
                    // Le ciblage passe juste avant le repère ; le tri est stable, il reste donc devant lui.
                    if (TargetOf(t, cue) is { Length: > 0 } target) this.events.Add(new Ev(cue.Time, EvKind.Target, target));
                    this.events.Add(EventFor(t, cue, line));
                }
            }
        }

        var ordered = this.events.OrderBy(e => e.Time).ToList();
        this.events.Clear();
        this.events.AddRange(ordered);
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

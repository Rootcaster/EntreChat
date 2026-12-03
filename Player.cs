using System;
using System.Collections.Generic;
using System.Diagnostics;
using Dalamud.Game.Text;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace EntreChat;

/// <summary>Joue une chorégraphie : déclenche chaque repère à son heure.</summary>
public sealed class Player
{
    private readonly record struct Ev(double Time, bool Local, string Line);

    private readonly Configuration config;
    private readonly Stopwatch clock = new();
    private readonly List<Ev> events = [];
    private readonly Queue<string> outbox = new();
    private double basePos;
    private double duration;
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

    /// <summary>Position en secondes. Négative pendant le décompte.</summary>
    public double Position => this.basePos + (this.clock.IsRunning ? this.clock.Elapsed.TotalSeconds : 0);

    public void Start(Choreography c)
    {
        this.armed = null;
        this.Build(c);
        this.rehearsal = this.config.Rehearsal;
        this.duration = c.Duration;
        if (this.basePos <= 0 || this.basePos >= this.duration) this.basePos = -Math.Max(0, this.config.Countdown);
        this.lastCount = int.MaxValue;
        this.SkipTo(this.basePos);
        this.Playing = true;
        this.Paused = false;
        this.clock.Restart();
    }

    public void Arm(Choreography c)
    {
        this.Stop();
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
            this.basePos = this.Position;
            this.clock.Reset();
            this.Paused = true;
        }
    }

    public void Stop()
    {
        this.Playing = false;
        this.Paused = false;
        this.armed = null;
        this.clock.Reset();
        this.basePos = 0;
        this.outbox.Clear();
    }

    /// <summary>Déplace la tête de lecture. Les repères déjà passés ne sont pas rejoués.</summary>
    public void Seek(double pos)
    {
        this.basePos = pos;
        if (this.clock.IsRunning) this.clock.Restart();
        this.SkipTo(pos);
    }

    /// <summary>À appeler à chaque frame.</summary>
    public void Update()
    {
        if (this.outbox.Count > 0 && (DateTime.UtcNow - this.lastSend).TotalSeconds >= this.config.SendDelay)
        {
            this.lastSend = DateTime.UtcNow;
            var line = this.outbox.Dequeue();
            try
            {
                SendChat(line);
            }
            catch (Exception e)
            {
                Plugin.Log.Error(e, "Envoi impossible : {Line}", line);
            }
        }

        if (!this.Playing || this.Paused) return;
        var pos = this.Position;
        if (pos < 0)
        {
            var count = (int)Math.Ceiling(-pos);
            if (count < this.lastCount)
            {
                this.lastCount = count;
                Print($"Départ dans {count}…");
            }

            return;
        }

        if (this.lastCount != 0)
        {
            this.lastCount = 0;
            Print(this.rehearsal ? "C'est parti ! (répétition : rien n'est envoyé aux autres)" : "C'est parti !");
        }

        while (this.next < this.events.Count && this.events[this.next].Time <= pos)
        {
            var ev = this.events[this.next++];
            if (ev.Local) Print(ev.Line);
            else if (this.rehearsal) Print("[Répétition] " + ev.Line);
            else this.outbox.Enqueue(ev.Line);
        }

        if (pos >= this.duration)
        {
            // Pas de Stop() : il viderait les derniers messages encore en file.
            this.Playing = false;
            this.clock.Reset();
            this.basePos = 0;
            Print("Chorégraphie terminée.");
        }
    }

    /// <summary>Lance la chorégraphie en attente si le mot de départ passe dans le chat.</summary>
    public void OnChat(string text)
    {
        if (this.armed == null) return;
        var word = this.config.TriggerWord.Trim();
        if (word.Length == 0 || !text.Contains(word, StringComparison.OrdinalIgnoreCase)) return;
        var c = this.armed;
        this.basePos = 0;
        this.Start(c);
    }

    /// <summary>Déclenche un seul repère tout de suite, pour l'essayer.</summary>
    public void Test(Track t, Cue c)
    {
        var line = LineFor(t, c);
        if (line.Length == 0) return;
        if (t.Kind == TrackKind.Echo) Print(line);
        else if (this.config.Rehearsal) Print("[Répétition] " + line);
        else this.outbox.Enqueue(line);
    }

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
            default:
                var prefix = Channels.All[Math.Clamp(t.Channel, 0, Channels.All.Length - 1)].Prefix;
                if (prefix.Length > 0) return prefix + " " + text;
                return text.StartsWith('/') ? text : "";
        }
    }

    private void Build(Choreography c)
    {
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
                        this.events.Add(new Ev(cue.Time - cue.Lead, true, $"Dans {cue.Lead:0.#} s : {line}"));
                    this.events.Add(new Ev(cue.Time, true, ">> " + line));
                }
                else
                {
                    this.events.Add(new Ev(cue.Time, false, line));
                }
            }
        }

        this.events.Sort((a, b) => a.Time.CompareTo(b.Time));
    }

    private void SkipTo(double pos)
    {
        this.next = 0;
        while (this.next < this.events.Count && this.events[this.next].Time < pos) this.next++;
    }

    public static void Print(string text) =>
        Plugin.ChatGui.Print(new XivChatEntry { Message = "[EntreChat] " + text, Type = XivChatType.Echo });

    private static unsafe void SendChat(string line)
    {
        line = line.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (line.Length == 0) return;
        var str = Utf8String.FromString(line);
        try
        {
            str->SanitizeString((AllowedEntities)0x27F, null);
            if (str->Length is 0 or > 500)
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

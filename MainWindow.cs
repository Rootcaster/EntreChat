using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace EntreChat;

public sealed class MainWindow : Window
{
    private const float HeaderWidth = 150;
    private const float RulerHeight = 24;
    private const float RowHeight = 34;

    private static readonly Vector4 Green = new(0.45f, 0.85f, 0.55f, 1f);
    private static readonly Vector4 Red = new(0.95f, 0.45f, 0.45f, 1f);
    private static readonly Vector4 Gold = new(0.90f, 0.72f, 0.35f, 1f);
    private static readonly Vector4 Soft = new(0.62f, 0.67f, 0.73f, 1f);
    private static readonly Vector4[] KindColors =
    [
        new(0.36f, 0.62f, 0.90f, 1f),
        new(0.85f, 0.45f, 0.75f, 1f),
        new(0.90f, 0.72f, 0.35f, 1f),
        new(0.36f, 0.79f, 0.72f, 1f),
    ];

    private static readonly string[] KindNames = ["Texte", "Emote", "Écho privé", "Macro"];
    private static readonly float[] TickSteps = [1, 2, 5, 10, 15, 30, 60, 120, 300, 600];

    private readonly Plugin plugin;
    private int selTrack;
    private Cue? selCue;
    private Cue? dragCue;
    private float dragOffset;
    private bool seeking;
    private string emoteFilter = "";
    private int gotoMinutes;
    private int gotoSeconds;
    private string message = "";
    private bool messageIsError;
    private DateTime lastSave = DateTime.UtcNow;

    public MainWindow(Plugin plugin)
        : base("EntreChat###EntreChatMain")
    {
        this.plugin = plugin;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(620, 420),
            MaximumSize = new Vector2(3000, 2000),
        };
        this.Size = new Vector2(900, 620);
        this.SizeCondition = ImGuiCond.FirstUseEver;
    }

    private Configuration Config => this.plugin.Config;

    private Player Player => this.plugin.Player;

    public override void OnClose() => this.Config.Save();

    public override void Draw()
    {
        var c = this.Config.ActiveChoreography;
        this.selTrack = Math.Clamp(this.selTrack, 0, Math.Max(0, c.Tracks.Count - 1));
        if (this.selCue != null && !c.Tracks.Any(t => t.Cues.Contains(this.selCue))) this.selCue = null;

        this.DrawInterrupted();
        this.DrawChoreographyBar(c);
        ImGui.Separator();
        this.DrawTransport(c);
        ImGui.Spacing();
        this.DrawTimeline(c);
        ImGui.Spacing();
        this.DrawTrackTools(c);
        ImGui.Separator();
        this.DrawCueEditor(c);

        if ((DateTime.UtcNow - this.lastSave).TotalSeconds > 15)
        {
            this.lastSave = DateTime.UtcNow;
            this.Config.Save();
        }
    }

    private static string FormatTime(double seconds)
    {
        var sign = seconds < 0 ? "-" : "";
        seconds = Math.Abs(seconds);
        var m = (int)(seconds / 60);
        return $"{sign}{m:00}:{seconds - (m * 60):00.0}";
    }

    private static uint Col(Vector4 v, float alpha = 1f) => ImGui.GetColorU32(new Vector4(v.X, v.Y, v.Z, v.W * alpha));

    // ---------------------------------------------------------------- reprise après plantage

    /// <summary>Bandeau affiché quand une lecture a été coupée par un plantage du jeu ou du plugin.</summary>
    private void DrawInterrupted()
    {
        if (!this.Player.TryGetInterrupted(out var c, out var pos, out var paused)) return;
        ImGui.TextColored(Gold, $"Lecture interrompue : « {c.Name} ».");
        ImGui.SameLine();
        ImGui.TextColored(this.Config.Rehearsal ? Soft : Red, this.Config.Rehearsal ? "(répétition)" : "(EN DIRECT)");
        ImGui.TextUnformatted(paused ? $"Elle était en pause à {FormatTime(pos)}." : $"Sans la coupure, elle en serait à {FormatTime(pos)} sur {FormatTime(c.Duration)}.");
        ImGui.SameLine();
        if (ImGui.Button(paused ? "Reprendre à cet endroit" : "Reprendre en rythme"))
        {
            this.Config.Active = this.Config.RunIndex;
            this.selCue = null;
            this.Player.StartAt(c, pos);
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Reprend à l'endroit où la chorégraphie en serait sans la coupure :\ntu restes calé sur le reste du groupe. Les repères déjà passés ne sont pas rejoués.");
        ImGui.SameLine();
        if (ImGui.Button("Ignorer")) this.Player.Stop();
        ImGui.Separator();
    }

    // ---------------------------------------------------------------- chorégraphie

    private void DrawChoreographyBar(Choreography c)
    {
        var list = this.Config.Choreographies;
        ImGui.SetNextItemWidth(240);
        if (ImGui.BeginCombo("##choreo", c.Name))
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (ImGui.Selectable($"{list[i].Name}##c{i}", i == this.Config.Active))
                {
                    this.Player.Stop();
                    this.Config.Active = i;
                    this.selCue = null;
                }
            }

            ImGui.EndCombo();
        }

        ImGui.SameLine();
        if (ImGui.Button("Nouvelle"))
        {
            this.Player.Stop();
            list.Add(new Choreography
            {
                Tracks =
                [
                    new Track { Name = "Paroles", Kind = TrackKind.Text },
                    new Track { Name = "Emotes", Kind = TrackKind.Emote },
                    new Track { Name = "Rappels", Kind = TrackKind.Echo },
                ],
            });
            this.Config.Active = list.Count - 1;
            this.selCue = null;
        }

        ImGui.SameLine();
        if (ImGui.Button("Dupliquer"))
        {
            var copy = c.Clone();
            copy.Name += " (copie)";
            list.Add(copy);
            this.Config.Active = list.Count - 1;
            this.selCue = null;
        }

        ImGui.SameLine();
        if (ImGui.Button("Copier le code"))
        {
            ImGui.SetClipboardText(ShareCode.Encode(c));
            this.Say("Code copié : colle-le à tes partenaires, ou dans l'atelier web.", false);
        }

        ImGui.SameLine();
        if (ImGui.Button("Importer un code"))
        {
            if (ShareCode.TryDecode(ImGui.GetClipboardText(), out var imported, out var error))
            {
                this.Player.Stop();
                list.Add(imported);
                this.Config.Active = list.Count - 1;
                this.selCue = null;
                this.Say($"« {imported.Name} » importée.", false);
            }
            else
            {
                this.Say(error, true);
            }
        }

        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Lit le code CHOR1:… qui se trouve dans le presse-papiers.");

        ImGui.SameLine();
        var ctrl = ImGui.GetIO().KeyCtrl;
        ImGui.BeginDisabled(!ctrl);
        if (ImGui.Button("Supprimer"))
        {
            this.Player.Stop();
            list.Remove(c);
            this.selCue = null;
            ImGui.EndDisabled();
            return;
        }

        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Maintiens Ctrl pour supprimer cette chorégraphie.");

        ImGui.SetNextItemWidth(240);
        ImGui.InputTextWithHint("##nom", "Nom de la chorégraphie", ref c.Name, 80);
        ImGui.SameLine();
        ImGui.TextUnformatted("Durée");
        var minutes = (int)(c.Duration / 60);
        var seconds = (int)(c.Duration % 60);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(90);
        var changed = ImGui.InputInt("min##dmin", ref minutes);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(90);
        changed |= ImGui.InputInt("s##dsec", ref seconds);
        if (changed)
        {
            c.Duration = Math.Clamp((Math.Max(0, minutes) * 60) + seconds, 5, Choreography.MaxDuration);
            foreach (var cue in c.Tracks.SelectMany(t => t.Cues)) cue.Time = Math.Min(cue.Time, c.Duration);
        }

        if (this.message.Length > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(this.messageIsError ? Red : Green, this.message);
        }
    }

    private void Say(string text, bool error)
    {
        this.message = text;
        this.messageIsError = error;
    }

    // ---------------------------------------------------------------- lecture

    private void DrawTransport(Choreography c)
    {
        var player = this.Player;
        if (!player.Playing)
        {
            if (ImGui.Button(player.Position > 0 ? "Reprendre d'ici" : "Lancer", new Vector2(120, 0))) player.Start(c);
            if (player.Position > 0 && ImGui.IsItemHovered()) ImGui.SetTooltip("Repart tout de suite de la tête de lecture, sans décompte.\nLes repères déjà passés ne sont pas rejoués.");
        }
        else if (ImGui.Button(player.Paused ? "Continuer" : "Pause", new Vector2(120, 0)))
        {
            player.TogglePause();
        }

        ImGui.SameLine();
        if (ImGui.Button("Stop")) player.Stop();

        ImGui.SameLine();
        var word = this.Config.TriggerWord.Trim();
        ImGui.BeginDisabled(player.Playing || word.Length == 0);
        if (player.Armed)
        {
            if (ImGui.Button("Annuler l'attente")) player.Stop();
        }
        else if (ImGui.Button("Attendre le signal"))
        {
            player.Arm(c);
        }

        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("La chorégraphie démarre dès que le mot de départ passe dans le chat,\nécrit par toi ou par quelqu'un d'autre. Tout le groupe part ainsi en même temps.\nSi la tête de lecture est placée plus loin, tout le monde repart de cet endroit.");

        ImGui.SameLine();
        ImGui.SetNextItemWidth(80);
        ImGui.InputTextWithHint("Mot de départ", "~go", ref this.Config.TriggerWord, 30);

        ImGui.SameLine();
        ImGui.SetNextItemWidth(80);
        if (ImGui.InputInt("Décompte (s)", ref this.Config.Countdown)) this.Config.Countdown = Math.Clamp(this.Config.Countdown, 0, 30);

        ImGui.TextColored(player.Playing && !player.Paused ? Green : Soft, $"{FormatTime(player.Position)} / {FormatTime(c.Duration)}");
        ImGui.SameLine();
        if (player.Armed) ImGui.TextColored(Gold, $"En attente de « {word} »…");
        else if (player.Playing && player.CountdownLeft > 0) ImGui.TextColored(Gold, $"Décompte : {Math.Ceiling(player.CountdownLeft):0}");
        else ImGui.TextUnformatted(" ");

        ImGui.SameLine(260);
        ImGui.Checkbox("Répétition", ref this.Config.Rehearsal);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Coché : rien n'est envoyé. Les textes et les emotes s'affichent chez toi seulement,\npour vérifier le minutage. Décoché : tout part réellement dans le jeu.");
        ImGui.SameLine();
        if (this.Config.Rehearsal) ImGui.TextColored(Soft, "rien n'est envoyé aux autres");
        else ImGui.TextColored(Red, "EN DIRECT : textes et emotes partent dans le jeu");

        ImGui.SameLine(ImGui.GetWindowWidth() - 190);
        ImGui.SetNextItemWidth(120);
        ImGui.SliderFloat("Zoom", ref this.Config.Zoom, 2, 60, "%.0f px/s");

        // Aller à un temps précis : pour reprendre en cours de route, seul ou à plusieurs.
        ImGui.TextUnformatted("Aller à");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(90);
        if (ImGui.InputInt("min##gmin", ref this.gotoMinutes)) this.gotoMinutes = Math.Clamp(this.gotoMinutes, 0, 60);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(90);
        if (ImGui.InputInt("s##gsec", ref this.gotoSeconds)) this.gotoSeconds = Math.Clamp(this.gotoSeconds, 0, 59);
        ImGui.SameLine();
        if (ImGui.Button("Placer la tête de lecture"))
        {
            player.Seek(Math.Min((this.gotoMinutes * 60) + this.gotoSeconds, c.Duration));
            player.CommitSeek();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Place la tête de lecture à ce temps. Ensuite : « Reprendre d'ici » pour repartir seul,\nou « Attendre le signal » pour que tout le groupe reparte de là.");
    }

    // ---------------------------------------------------------------- frise

    private void DrawTimeline(Choreography c)
    {
        var rows = Math.Max(1, c.Tracks.Count);
        var height = RulerHeight + (rows * RowHeight) + ImGui.GetStyle().ScrollbarSize + 4;
        var pps = this.Config.Zoom;

        // Colonne de gauche : nom des lignes.
        var start = ImGui.GetCursorPos();
        for (var i = 0; i < c.Tracks.Count; i++)
        {
            var t = c.Tracks[i];
            ImGui.SetCursorPos(start + new Vector2(0, RulerHeight + (i * RowHeight) + 2));
            ImGui.PushStyleColor(ImGuiCol.Text, KindColors[(int)t.Kind]);
            var label = t.Name.Length > 0 ? t.Name : KindNames[(int)t.Kind];
            if (ImGui.Selectable($"{label}##tr{i}", i == this.selTrack, ImGuiSelectableFlags.None, new Vector2(HeaderWidth, RowHeight - 4)))
            {
                this.selTrack = i;
                this.selCue = null;
            }

            ImGui.PopStyleColor();
        }

        ImGui.SetCursorPos(start + new Vector2(HeaderWidth + 8, 0));
        if (!ImGui.BeginChild("##frise", new Vector2(0, height), false, ImGuiWindowFlags.HorizontalScrollbar))
        {
            ImGui.EndChild();
            return;
        }

        var origin = ImGui.GetCursorScreenPos();
        var size = new Vector2((c.Duration * pps) + 60, RulerHeight + (rows * RowHeight));
        ImGui.InvisibleButton("##canvas", size);
        var hovered = ImGui.IsItemHovered();
        var dl = ImGui.GetWindowDrawList();
        var mouse = ImGui.GetMousePos();
        var endX = origin.X + (c.Duration * pps);

        // Fond des lignes.
        for (var i = 0; i < rows; i++)
        {
            var y = origin.Y + RulerHeight + (i * RowHeight);
            var bg = i == this.selTrack ? new Vector4(1, 1, 1, 0.09f) : new Vector4(1, 1, 1, i % 2 == 0 ? 0.035f : 0.015f);
            dl.AddRectFilled(new Vector2(origin.X, y), new Vector2(endX, y + RowHeight - 2), ImGui.GetColorU32(bg));
        }

        // Règle graduée.
        var step = TickSteps.FirstOrDefault(s => s * pps >= 70, 600f);
        var minor = step / (step is 1 or 2 or 10 or 60 or 120 or 600 ? 2 : 5);
        var bottom = origin.Y + size.Y;
        for (var s = 0f; s <= c.Duration + 0.001f; s += minor)
        {
            var x = origin.X + (s * pps);
            var major = Math.Abs((s / step) - MathF.Round(s / step)) < 0.001f;
            dl.AddLine(new Vector2(x, origin.Y + (major ? 4 : 16)), new Vector2(x, origin.Y + RulerHeight), Col(Soft, major ? 0.9f : 0.4f));
            if (!major) continue;
            dl.AddLine(new Vector2(x, origin.Y + RulerHeight), new Vector2(x, bottom), Col(Soft, 0.12f));
            var m = (int)(s / 60);
            dl.AddText(new Vector2(x + 4, origin.Y + 2), Col(Soft), $"{m}:{(int)(s - (m * 60)):00}");
        }

        dl.AddLine(new Vector2(endX, origin.Y), new Vector2(endX, bottom), Col(Red, 0.8f), 2);

        // Repères.
        Cue? hoverCue = null;
        var hoverRow = hovered && mouse.Y >= origin.Y + RulerHeight ? (int)((mouse.Y - origin.Y - RulerHeight) / RowHeight) : -1;
        for (var i = 0; i < c.Tracks.Count; i++)
        {
            var t = c.Tracks[i];
            var color = KindColors[(int)t.Kind];
            var y = origin.Y + RulerHeight + (i * RowHeight);
            var sorted = t.Cues.OrderBy(q => q.Time).ToList();
            for (var k = 0; k < sorted.Count; k++)
            {
                var cue = sorted[k];
                var x = origin.X + (cue.Time * pps);
                var w = Math.Max(cue.Length * pps, 8);
                var selected = cue == this.selCue;
                if (t.Kind == TrackKind.Echo && cue.Lead > 0)
                {
                    var lx = origin.X + (Math.Max(0, cue.Time - cue.Lead) * pps);
                    dl.AddRectFilled(new Vector2(lx, y + 12), new Vector2(x, y + RowHeight - 14), Col(color, 0.30f));
                    dl.AddLine(new Vector2(lx, y + 6), new Vector2(lx, y + RowHeight - 8), Col(color, 0.7f));
                }

                dl.AddRectFilled(new Vector2(x, y + 4), new Vector2(x + w, y + RowHeight - 6), Col(color, cue.Length > 0 ? 0.55f : 1f), 3);
                dl.AddRectFilled(new Vector2(x, y + 4), new Vector2(x + 3, y + RowHeight - 6), Col(color));
                if (selected) dl.AddRect(new Vector2(x - 1, y + 3), new Vector2(x + w + 1, y + RowHeight - 5), 0xFFFFFFFF, 3);
                else if (Player.TooLong(t, cue)) dl.AddRect(new Vector2(x - 1, y + 3), new Vector2(x + w + 1, y + RowHeight - 5), Col(Red), 3, ImDrawFlags.None, 2);

                var nextX = k + 1 < sorted.Count ? origin.X + ((sorted[k + 1].Time - (t.Kind == TrackKind.Echo ? sorted[k + 1].Lead : 0)) * pps) : endX + 60;
                var inside = cue.Length > 0 && w > 30;
                var textX = inside ? x + 7 : x + w + 5;
                if (nextX - textX > 12)
                {
                    dl.PushClipRect(new Vector2(textX, y), new Vector2(Math.Max(nextX - 4, inside ? x + w : 0), y + RowHeight), true);
                    dl.AddText(new Vector2(textX, y + 7), inside ? 0xFFFFFFFF : Col(color), CueLabel(t, cue));
                    dl.PopClipRect();
                }

                if (i == hoverRow && mouse.X >= x - 4 && mouse.X <= x + w + 4) hoverCue = cue;
            }
        }

        // Tête de lecture.
        var pos = this.Player.Position;
        if (this.Player.Playing || pos > 0)
        {
            var px = origin.X + ((float)pos * pps);
            dl.AddLine(new Vector2(px, origin.Y), new Vector2(px, bottom), 0xFFFFFFFF, 2);
            dl.AddTriangleFilled(new Vector2(px - 6, origin.Y), new Vector2(px + 6, origin.Y), new Vector2(px, origin.Y + 9), 0xFFFFFFFF);
            if (this.Player.Playing && !this.Player.Paused && !this.seeking)
            {
                var local = (float)pos * pps;
                var view = ImGui.GetWindowWidth();
                if (local > ImGui.GetScrollX() + view - 80 || local < ImGui.GetScrollX()) ImGui.SetScrollX(Math.Max(0, local - 80));
            }
        }

        // Souris.
        var snap = ImGui.GetIO().KeyShift ? 0.1f : 0.5f;
        var time = Math.Clamp((mouse.X - origin.X) / pps, 0, c.Duration);
        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            if (mouse.Y < origin.Y + RulerHeight)
            {
                this.seeking = true;
            }
            else if (hoverCue != null)
            {
                this.selCue = hoverCue;
                this.selTrack = hoverRow;
                this.dragCue = hoverCue;
                this.dragOffset = time - hoverCue.Time;
            }
            else if (hoverRow >= 0 && hoverRow < c.Tracks.Count)
            {
                this.selTrack = hoverRow;
                this.selCue = null;
            }
        }

        if (hovered && hoverCue == null && hoverRow >= 0 && hoverRow < c.Tracks.Count && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
        {
            var cue = new Cue { Time = MathF.Round(time / snap) * snap };
            c.Tracks[hoverRow].Cues.Add(cue);
            this.selTrack = hoverRow;
            this.selCue = cue;
        }

        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            if (this.seeking) this.Player.CommitSeek();
            this.dragCue = null;
            this.seeking = false;
        }

        if (this.seeking) this.Player.Seek(time);
        if (this.dragCue != null && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            this.dragCue.Time = Math.Clamp(MathF.Round((time - this.dragOffset) / snap) * snap, 0, c.Duration);

        if (hoverCue != null && this.dragCue == null)
        {
            var kind = c.Tracks[hoverRow].Kind;
            var lead = kind == TrackKind.Echo && hoverCue.Lead > 0 ? $"\nPréavis {hoverCue.Lead:0.#} s avant" : "";
            var tooLong = Player.TooLong(c.Tracks[hoverRow], hoverCue) ? "\nTrop long pour le jeu : ne sera pas envoyé." : "";
            ImGui.SetTooltip($"{FormatTime(hoverCue.Time)}  {CueLabel(c.Tracks[hoverRow], hoverCue)}{lead}{tooLong}");
        }

        ImGui.EndChild();
        ImGui.TextColored(Soft, "Double-clic sur une ligne : nouveau repère · glisser : déplacer (Maj : pas de 0,1 s) · clic sur la règle : placer la tête de lecture");
    }

    /// <summary>Texte affiché sur la frise pour un repère.</summary>
    private static string CueLabel(Track t, Cue cue)
    {
        if (cue.Text.Length == 0) return "(vide)";
        if (t.Kind != TrackKind.Macro || !Macros.TryNumber(cue.Text, out var number)) return cue.Text;
        var name = Player.MacroName(Macros.SetOf(t), number);
        return name.Length > 0 ? $"n° {number} · {name}" : $"n° {number}";
    }

    // ---------------------------------------------------------------- lignes

    private void DrawTrackTools(Choreography c)
    {
        ImGui.TextUnformatted("Ajouter une ligne :");
        for (var k = 0; k < KindNames.Length; k++)
        {
            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Text, KindColors[k]);
            if (ImGui.Button($"+ {KindNames[k]}"))
            {
                c.Tracks.Add(new Track { Name = KindNames[k], Kind = (TrackKind)k });
                this.selTrack = c.Tracks.Count - 1;
                this.selCue = null;
            }

            ImGui.PopStyleColor();
        }

        if (c.Tracks.Count == 0) return;
        var i = this.selTrack;
        var t = c.Tracks[i];

        ImGui.TextColored(KindColors[(int)t.Kind], "Ligne");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(160);
        ImGui.InputTextWithHint("##tname", "Nom de la ligne", ref t.Name, 40);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(120);
        if (ImGui.BeginCombo("##tkind", KindNames[(int)t.Kind]))
        {
            for (var k = 0; k < KindNames.Length; k++)
                if (ImGui.Selectable(KindNames[k], k == (int)t.Kind)) t.Kind = (TrackKind)k;
            ImGui.EndCombo();
        }

        if (t.Kind == TrackKind.Text)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(170);
            if (ImGui.BeginCombo("##tchan", Channels.All[t.Channel].Label))
            {
                for (var k = 0; k < Channels.All.Length; k++)
                    if (ImGui.Selectable(Channels.All[k].Label, k == t.Channel)) t.Channel = k;
                ImGui.EndCombo();
            }
        }
        else if (t.Kind == TrackKind.Macro)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(170);
            var set = Macros.SetOf(t);
            if (ImGui.BeginCombo("##tset", Macros.Sets[set]))
            {
                for (var k = 0; k < Macros.Sets.Length; k++)
                    if (ImGui.Selectable(Macros.Sets[k], k == set)) t.Channel = k;
                ImGui.EndCombo();
            }

            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Les deux onglets de la fenêtre « Macros » du jeu.");
        }
        else if (t.Kind == TrackKind.Emote)
        {
            ImGui.SameLine();
            ImGui.Checkbox("Sans phrase dans le journal", ref t.Silent);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Joue l'animation sans écrire « X danse. » dans le chat (ajoute « motion » à la commande).");
        }

        ImGui.SameLine();
        ImGui.BeginDisabled(i == 0);
        if (ImGui.Button("Monter"))
        {
            (c.Tracks[i - 1], c.Tracks[i]) = (c.Tracks[i], c.Tracks[i - 1]);
            this.selTrack = i - 1;
        }

        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(i >= c.Tracks.Count - 1);
        if (ImGui.Button("Descendre"))
        {
            (c.Tracks[i + 1], c.Tracks[i]) = (c.Tracks[i], c.Tracks[i + 1]);
            this.selTrack = i + 1;
        }

        ImGui.EndDisabled();
        ImGui.SameLine();
        var ctrl = ImGui.GetIO().KeyCtrl;
        ImGui.BeginDisabled(!ctrl && t.Cues.Count > 0);
        if (ImGui.Button("Supprimer la ligne"))
        {
            c.Tracks.RemoveAt(i);
            this.selCue = null;
        }

        ImGui.EndDisabled();
        if (t.Cues.Count > 0 && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Cette ligne contient des repères : maintiens Ctrl pour la supprimer.");
    }

    // ---------------------------------------------------------------- repère

    private void DrawCueEditor(Choreography c)
    {
        var cue = this.selCue;
        var t = cue == null ? null : c.Tracks.FirstOrDefault(x => x.Cues.Contains(cue));
        if (cue == null || t == null)
        {
            ImGui.TextColored(Soft, "Aucun repère sélectionné. Double-clique sur une ligne de la frise pour en poser un.");
            return;
        }

        var color = KindColors[(int)t.Kind];
        ImGui.TextColored(color, $"Repère · {KindNames[(int)t.Kind]} · {t.Name}");

        ImGui.SetNextItemWidth(130);
        if (ImGui.InputFloat("Moment (s)", ref cue.Time, 0.5f, 5f, "%.1f")) cue.Time = Math.Clamp(cue.Time, 0, c.Duration);
        ImGui.SameLine();
        ImGui.TextColored(Soft, FormatTime(cue.Time));
        ImGui.SameLine();
        ImGui.SetNextItemWidth(130);
        if (ImGui.InputFloat("Durée affichée (s)", ref cue.Length, 1f, 5f, "%.1f")) cue.Length = Math.Clamp(cue.Length, 0, c.Duration);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Largeur du bloc sur la frise, pour voir combien de temps dure le mouvement.\nN'a aucun effet en jeu.");

        switch (t.Kind)
        {
            case TrackKind.Text:
                ImGui.SetNextItemWidth(-1);
                var hint = Channels.All[t.Channel].Prefix.Length == 0 ? "Commande complète, par exemple : /gpose" : $"Texte envoyé en {Channels.All[t.Channel].Label}";
                ImGui.InputTextWithHint("##ctext", hint, ref cue.Text, ChatLimits.MaxBytes);
                break;

            case TrackKind.Macro:
                this.DrawMacroPicker(t, cue);
                break;

            case TrackKind.Emote:
                this.DrawEmotePicker(cue);
                break;

            default:
                ImGui.SetNextItemWidth(-1);
                ImGui.InputTextWithHint("##cecho", "Rappel visible par toi seul : « Déplace-toi vers la droite »", ref cue.Text, 300);
                ImGui.SetNextItemWidth(130);
                if (ImGui.InputFloat("Préavis (s)", ref cue.Lead, 1f, 5f, "%.0f")) cue.Lead = Math.Clamp(cue.Lead, 0, 600);
                ImGui.SameLine();
                if (cue.Lead > 0 && cue.Time - cue.Lead < 0) ImGui.TextColored(Red, "Le préavis tomberait avant le début : il ne sera pas affiché.");
                else if (cue.Lead > 0) ImGui.TextColored(Soft, $"À {FormatTime(cue.Time - cue.Lead)} : « Dans {cue.Lead:0.#} s : {cue.Text} », puis le rappel à {FormatTime(cue.Time)}.");
                else ImGui.TextColored(Soft, "0 : le rappel s'affiche seulement au moment voulu.");
                break;
        }

        var line = Player.LineFor(t, cue);
        if (ImGui.Button("Essayer maintenant")) this.Player.Test(t, cue);
        ImGui.SameLine();
        if (ImGui.Button("Dupliquer le repère"))
        {
            var copy = new Cue { Time = Math.Min(c.Duration, cue.Time + Math.Max(cue.Length, 2)), Text = cue.Text, Lead = cue.Lead, Length = cue.Length };
            t.Cues.Add(copy);
            this.selCue = copy;
        }

        ImGui.SameLine();
        if (ImGui.Button("Supprimer le repère"))
        {
            t.Cues.Remove(cue);
            this.selCue = null;
        }

        ImGui.SameLine();
        if (line.Length == 0) ImGui.TextColored(Red, t.Kind == TrackKind.Text && cue.Text.Trim().Length > 0 ? "Une commande libre doit commencer par /" : "Repère vide : il sera ignoré.");
        else if (t.Kind == TrackKind.Echo) ImGui.TextColored(Soft, "Visible par toi seul.");
        else if (t.Kind == TrackKind.Macro) ImGui.TextColored(Soft, $"Lancera : {line}");
        else ImGui.TextColored(Soft, $"Enverra : {line}");

        // Limite du jeu : un message, commande du canal comprise, tient en 500 octets.
        if (t.Kind == TrackKind.Text && line.Length > 0)
        {
            var bytes = ChatLimits.Bytes(line);
            var over = bytes > ChatLimits.MaxBytes;
            ImGui.TextColored(over ? Red : bytes > ChatLimits.MaxBytes * 0.9f ? Gold : Soft,
                over ? $"{bytes} / {ChatLimits.MaxBytes} : trop long de {bytes - ChatLimits.MaxBytes}. Le jeu refuserait ce message, il ne sera pas envoyé."
                     : $"{bytes} / {ChatLimits.MaxBytes} caractères (limite du jeu)");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Le jeu accepte 500 octets par message, commande du canal comprise (« /s » et l'espace).\nUne lettre accentuée compte pour 2, la plupart des symboles spéciaux pour 3.");
        }
    }

    private void DrawMacroPicker(Track t, Cue cue)
    {
        var set = Macros.SetOf(t);
        var valid = Macros.TryNumber(cue.Text, out var number);
        var name = valid ? Player.MacroName(set, number) : "";
        var preview = !valid ? "Choisir une macro…" : name.Length > 0 ? $"n° {number} · {name}" : $"n° {number}";
        ImGui.SetNextItemWidth(260);
        if (ImGui.BeginCombo("##macro", preview, ImGuiComboFlags.HeightLarge))
        {
            var any = false;
            for (var k = 0; k < Macros.Count; k++)
            {
                var n = Player.MacroName(set, k);
                if (n.Length == 0) continue;
                any = true;
                if (ImGui.Selectable($"n° {k} · {n}", valid && k == number)) cue.Text = k.ToString();
            }

            if (!any) ImGui.TextColored(Soft, "Aucune macro dans cet onglet.");
            ImGui.EndCombo();
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(110);
        var value = valid ? number : 0;
        if (ImGui.InputInt("Numéro (0 à 99)", ref value)) cue.Text = Math.Clamp(value, 0, Macros.Count - 1).ToString();
        if (valid && name.Length == 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(Red, "Cette macro est vide.");
        }

        ImGui.TextColored(Soft, "Le jeu ne joue qu'une macro à la fois : en lancer une interrompt celle qui tourne encore.");
    }

    private void DrawEmotePicker(Cue cue)
    {
        var emotes = this.plugin.Emotes;
        var current = emotes.FirstOrDefault(e => string.Equals(e.Command, cue.Text.Trim(), StringComparison.OrdinalIgnoreCase));
        var preview = current.Name ?? (cue.Text.Length > 0 ? cue.Text : "Choisir une emote…");
        ImGui.SetNextItemWidth(260);
        if (ImGui.BeginCombo("##emote", preview, ImGuiComboFlags.HeightLarge))
        {
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##efilter", "Chercher…", ref this.emoteFilter, 40);
            var filter = this.emoteFilter.Trim();
            foreach (var e in emotes)
            {
                if (filter.Length > 0
                    && !e.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
                    && !e.Command.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
                if (ImGui.Selectable($"{e.Name}   {e.Command}", e.Command == current.Command)) cue.Text = e.Command;
            }

            ImGui.EndCombo();
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(200);
        ImGui.InputTextWithHint("Commande", "/dance", ref cue.Text, 60);
    }
}

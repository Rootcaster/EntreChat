using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace EntreChat;

public sealed class MainWindow : Window
{
    private const float HeaderWidth = 170;
    private const float RulerHeight = 40;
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
    private Cue? targetOpen;
    private readonly History history = new();
    private readonly HashSet<Cue> selection = [];
    private readonly List<(int Track, Cue Cue)> clipboard = [];
    private readonly List<DateTime> taps = [];
    private int selTrack;
    private Cue? selCue;
    private Cue? dragCue;
    private float dragOffset;
    private bool seeking;
    private Vector2? boxStart;
    private string emoteFilter = "";
    private string newSection = "";
    private string message = "";
    private bool messageIsError;
    private int gotoMinutes;
    private int gotoSeconds;
    private float shiftStep = 1f;
    private DateTime lastSave = DateTime.UtcNow;
    private DateTime lastObserve = DateTime.MinValue;

    public MainWindow(Plugin plugin)
        : base("EntreChat###EntreChatMain")
    {
        this.plugin = plugin;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(680, 460),
            MaximumSize = new Vector2(3000, 2000),
        };
        this.Size = new Vector2(980, 700);
        this.SizeCondition = ImGuiCond.FirstUseEver;
    }

    private Configuration Config => this.plugin.Config;

    private Player Player => this.plugin.Player;

    public static Vector4 KindColor(TrackKind kind) => KindColors[Math.Clamp((int)kind, 0, KindColors.Length - 1)];

    public override void OnClose() => this.Config.Save();

    public override void Draw()
    {
        var c = this.Config.ActiveChoreography;
        this.selTrack = Math.Clamp(this.selTrack, 0, Math.Max(0, c.Tracks.Count - 1));
        this.selection.RemoveWhere(q => !c.Tracks.Any(t => t.Cues.Contains(q)));
        if (this.selCue != null && !this.selection.Contains(this.selCue)) this.selCue = this.selection.FirstOrDefault();

        this.DrawInterrupted();
        if (this.DrawChoreographyBar(c)) return;
        ImGui.Separator();
        this.DrawTransport(c);
        this.DrawSections(c);
        ImGui.Spacing();
        this.DrawTimeline(c);
        ImGui.Spacing();
        this.DrawTrackTools(c);
        ImGui.Separator();
        if (this.selection.Count > 1) this.DrawSelectionTools(c);
        else this.DrawCueEditor(c);
        if (this.HandleKeys(c)) return;

        // Annuler / rétablir : on note l'état quand plus rien n'est en cours de saisie ou de glisser.
        if (!ImGui.IsAnyItemActive() && !ImGui.IsMouseDown(ImGuiMouseButton.Left) && (DateTime.UtcNow - this.lastObserve).TotalSeconds > 0.25)
        {
            this.lastObserve = DateTime.UtcNow;
            this.history.Observe(c);
        }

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

    private void Say(string text, bool error)
    {
        this.message = text;
        this.messageIsError = error;
    }

    private void ClearSelection()
    {
        this.selection.Clear();
        this.selCue = null;
    }

    private void SelectOnly(Cue cue)
    {
        this.selection.Clear();
        this.selection.Add(cue);
        this.selCue = cue;
    }

    /// <summary>Aimante un temps : sur les demi-temps du métronome s'il est réglé, sinon par pas de 0,5 s. Maj : pas de 0,1 s.</summary>
    private float Snap(Choreography c, float time)
    {
        var shift = ImGui.GetIO().KeyShift;
        if (c.Beat > 0 && this.Config.SnapBeat && !shift)
        {
            var half = c.Beat / 2;
            return MathF.Max(0, c.BeatOffset + (MathF.Round((time - c.BeatOffset) / half) * half));
        }

        var step = shift ? 0.1f : 0.5f;
        return MathF.Round(time / step) * step;
    }

    // ---------------------------------------------------------------- annuler, clavier

    private bool Undo(Choreography c, bool redo)
    {
        var restored = redo ? this.history.Redo(c) : this.history.Undo(c);
        if (restored == null) return false;
        this.Config.Choreographies[this.Config.Active] = restored;
        this.ClearSelection();
        this.Say(redo ? "Rétabli." : "Annulé.", false);
        return true;
    }

    /// <summary>Raccourcis de la frise. Renvoie vrai si la chorégraphie a été remplacée (annuler).</summary>
    private bool HandleKeys(Choreography c)
    {
        var io = ImGui.GetIO();
        if (!ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows) || io.WantTextInput) return false;
        if (io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.Z)) return this.Undo(c, io.KeyShift);
        if (io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.Y)) return this.Undo(c, true);
        if (io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.A)) this.SelectWhere(c, _ => true);
        if (io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.C)) this.CopySelection(c);
        if (io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.V)) this.Paste(c);
        if (ImGui.IsKeyPressed(ImGuiKey.Delete)) this.DeleteSelection(c);
        var step = io.KeyShift ? 0.1f : 0.5f;
        if (ImGui.IsKeyPressed(ImGuiKey.LeftArrow)) this.ShiftSelection(c, -step);
        if (ImGui.IsKeyPressed(ImGuiKey.RightArrow)) this.ShiftSelection(c, step);
        return false;
    }

    private void SelectWhere(Choreography c, Func<Cue, bool> keep)
    {
        this.selection.Clear();
        foreach (var q in c.Tracks.SelectMany(t => t.Cues).Where(keep)) this.selection.Add(q);
        this.selCue = this.selection.OrderBy(q => q.Time).FirstOrDefault();
    }

    /// <summary>Décale tous les repères sélectionnés du même écart, sans en faire sortir un de la chorégraphie.</summary>
    private void ShiftSelection(Choreography c, float delta)
    {
        if (this.selection.Count == 0) return;
        delta = Math.Clamp(delta, -this.selection.Min(q => q.Time), Math.Max(0, c.Duration - this.selection.Max(q => q.Time)));
        foreach (var q in this.selection) q.Time = MathF.Round((q.Time + delta) * 1000) / 1000;
    }

    private void DeleteSelection(Choreography c)
    {
        foreach (var t in c.Tracks) t.Cues.RemoveAll(this.selection.Contains);
        this.ClearSelection();
    }

    private void CopySelection(Choreography c)
    {
        if (this.selection.Count == 0) return;
        this.clipboard.Clear();
        for (var i = 0; i < c.Tracks.Count; i++)
            foreach (var q in c.Tracks[i].Cues.Where(this.selection.Contains)) this.clipboard.Add((i, q.Clone()));
        this.Say($"{this.clipboard.Count} repère(s) copié(s). Ctrl+V les colle à la tête de lecture.", false);
    }

    /// <summary>Colle les repères copiés : le premier se pose à la tête de lecture, les autres gardent leurs écarts.</summary>
    private void Paste(Choreography c)
    {
        if (this.clipboard.Count == 0) return;
        var offset = (float)this.Player.Position - this.clipboard.Min(x => x.Cue.Time);
        this.selection.Clear();
        foreach (var (track, cue) in this.clipboard)
        {
            if (track >= c.Tracks.Count) continue;
            var copy = cue.Clone();
            copy.Time = Math.Clamp(copy.Time + offset, 0, c.Duration);
            c.Tracks[track].Cues.Add(copy);
            this.selection.Add(copy);
        }

        this.selCue = this.selection.OrderBy(q => q.Time).FirstOrDefault();
    }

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
            this.ClearSelection();
            this.Player.StartAt(c, pos);
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Reprend à l'endroit où la chorégraphie en serait sans la coupure :\ntu restes calé sur le reste du groupe. Les repères déjà passés ne sont pas rejoués.");
        ImGui.SameLine();
        if (ImGui.Button("Ignorer")) this.Player.Stop();
        ImGui.Separator();
    }

    // ---------------------------------------------------------------- chorégraphie

    /// <summary>Renvoie vrai si la chorégraphie active a changé : le reste de la fenêtre attend la frame suivante.</summary>
    private bool DrawChoreographyBar(Choreography c)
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
                    this.ClearSelection();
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
            this.ClearSelection();
            return true;
        }

        ImGui.SameLine();
        if (ImGui.Button("Dupliquer"))
        {
            var copy = c.Clone();
            copy.Name += " (copie)";
            list.Add(copy);
            this.Config.Active = list.Count - 1;
            this.ClearSelection();
            return true;
        }

        ImGui.SameLine();
        ImGui.BeginDisabled(!this.history.CanUndo);
        var undo = ImGui.Button("Annuler");
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Ctrl+Z");
        ImGui.SameLine();
        ImGui.BeginDisabled(!this.history.CanRedo);
        var redo = ImGui.Button("Rétablir");
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Ctrl+Y");
        if ((undo || redo) && this.Undo(c, redo)) return true;

        ImGui.SameLine();
        if (ImGui.Button("Partager…")) ImGui.OpenPopup("partage");
        if (this.DrawSharePopup(c)) return true;

        ImGui.SameLine();
        var ctrl = ImGui.GetIO().KeyCtrl;
        ImGui.BeginDisabled(!ctrl);
        var delete = ImGui.Button("Supprimer");
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Maintiens Ctrl pour supprimer cette chorégraphie.");
        if (delete)
        {
            this.Player.Stop();
            list.Remove(c);
            this.ClearSelection();
            return true;
        }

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
            foreach (var m in c.Markers) m.Time = Math.Min(m.Time, c.Duration);
        }

        if (this.message.Length > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(this.messageIsError ? Red : Green, this.message);
        }

        this.DrawRoles(c);
        return false;
    }

    private bool DrawSharePopup(Choreography c)
    {
        if (!ImGui.BeginPopup("partage")) return false;
        var list = this.Config.Choreographies;
        var changed = false;
        ImGui.TextColored(Soft, "Donner");
        if (ImGui.Selectable("Copier le code"))
        {
            ImGui.SetClipboardText(ShareCode.Encode(c));
            this.Say("Code copié : colle-le à tes partenaires, ou dans l'atelier web.", false);
        }

        if (ImGui.Selectable("Copier le lien de l'atelier web"))
        {
            ImGui.SetClipboardText(ShareCode.EncodeLink(c));
            this.Say("Lien copié : il ouvre l'atelier web avec cette chorégraphie déjà chargée.", false);
        }

        if (ImGui.Selectable("Exporter dans un fichier…"))
        {
            var name = string.Concat(c.Name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) || ch is '[' or ']' ? '_' : ch)).Trim();
            this.plugin.FileDialogs.SaveFileDialog("Exporter la chorégraphie", "Chorégraphie EntreChat{.chor}", name.Length > 0 ? name : "choregraphie", ".chor",
                (ok, path) => this.WriteFile(ok, path, [c]));
        }

        if (ImGui.Selectable("Exporter toutes les chorégraphies…"))
        {
            this.plugin.FileDialogs.SaveFileDialog("Exporter toutes les chorégraphies", "Chorégraphies EntreChat{.chor}", "mes-choregraphies", ".chor",
                (ok, path) => this.WriteFile(ok, path, list.ToArray()));
        }

        ImGui.Separator();
        ImGui.TextColored(Soft, "Recevoir");
        if (ImGui.Selectable("Importer le code ou le lien copié"))
        {
            if (ShareCode.TryDecode(ImGui.GetClipboardText(), out var imported, out var error))
            {
                this.Player.Stop();
                list.Add(imported);
                this.Config.Active = list.Count - 1;
                this.ClearSelection();
                this.Say($"« {imported.Name} » importée.", false);
                changed = true;
            }
            else
            {
                this.Say(error, true);
            }
        }

        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Lit le code CHOR1:… ou le lien de l'atelier qui se trouve dans le presse-papiers.");
        if (ImGui.Selectable("Importer un fichier…"))
            this.plugin.FileDialogs.OpenFileDialog("Importer un fichier de chorégraphies", "Chorégraphie EntreChat{.chor,.txt}", this.ReadFile);

        ImGui.EndPopup();
        return changed;
    }

    private void WriteFile(bool ok, string path, Choreography[] items)
    {
        if (!ok || string.IsNullOrWhiteSpace(path)) return;
        try
        {
            File.WriteAllText(path, ShareCode.EncodeFile(items));
            this.Say($"{items.Length} chorégraphie(s) enregistrée(s) dans {Path.GetFileName(path)}.", false);
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Export impossible.");
            this.Say("Impossible d'écrire ce fichier.", true);
        }
    }

    private void ReadFile(bool ok, string path)
    {
        if (!ok || string.IsNullOrWhiteSpace(path)) return;
        try
        {
            if (new FileInfo(path).Length > 5_000_000)
            {
                this.Say("Fichier trop gros.", true);
                return;
            }

            var found = ShareCode.DecodeFile(File.ReadAllText(path), out var errors);
            if (found.Count == 0)
            {
                this.Say("Ce fichier ne contient aucune chorégraphie lisible.", true);
                return;
            }

            this.Player.Stop();
            this.Config.Choreographies.AddRange(found);
            this.Config.Active = this.Config.Choreographies.Count - 1;
            this.ClearSelection();
            this.Say($"{found.Count} chorégraphie(s) importée(s){(errors > 0 ? $", {errors} ligne(s) illisible(s)" : "")}.", errors > 0);
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Import impossible.");
            this.Say("Impossible de lire ce fichier.", true);
        }
    }

    // ---------------------------------------------------------------- rôles

    private void DrawRoles(Choreography c)
    {
        if (ImGui.Button("Rôles…")) ImGui.OpenPopup("roles");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Le metteur en scène crée les rôles et range chaque ligne dans le sien.\nIl partage ensuite un seul code : chaque danseur choisit son rôle et ne joue que ses lignes.");
        if (ImGui.BeginPopup("roles"))
        {
            ImGui.TextColored(Soft, "Un rôle par danseur. Le nom du personnage est facultatif : il sert à proposer des cibles.");
            for (var i = 0; i < c.Roles.Count; i++)
            {
                var r = c.Roles[i];
                ImGui.SetNextItemWidth(170);
                ImGui.InputTextWithHint($"##rn{i}", $"Rôle {i + 1}", ref r.Name, 40);
                ImGui.SameLine();
                ImGui.SetNextItemWidth(200);
                ImGui.InputTextWithHint($"##rc{i}", "Personnage (facultatif)", ref r.Character, 40);
                ImGui.SameLine();
                var used = c.Tracks.Count(t => t.Role == i + 1);
                ImGui.BeginDisabled(used > 0 && !ImGui.GetIO().KeyCtrl);
                var remove = ImGui.Button($"Retirer##rd{i}");
                ImGui.EndDisabled();
                if (used > 0 && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGui.SetTooltip($"{used} ligne(s) lui sont confiées : maintiens Ctrl pour le retirer. Elles reviendront à tout le monde.");
                if (!remove) continue;
                c.RemoveRole(i);
                break;
            }

            ImGui.BeginDisabled(c.Roles.Count >= Choreography.MaxRoles);
            if (ImGui.Button("+ Ajouter un rôle"))
            {
                c.Roles.Add(new Role { Name = $"Danseur {c.Roles.Count + 1}" });
                if (c.Roles.Count == 1) c.MyRole = 0;
            }

            ImGui.EndDisabled();
            ImGui.EndPopup();
        }

        if (c.Roles.Count == 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(Soft, "Aucun rôle : tu joues toutes les lignes.");
            return;
        }

        ImGui.SameLine();
        ImGui.TextUnformatted("Je joue");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(220);
        var preview = c.MyRole < 0 ? "Choisir mon rôle…" : c.MyRole == 0 ? "Tous les rôles" : c.RoleName(c.MyRole);
        if (ImGui.BeginCombo("##myrole", preview))
        {
            for (var k = 1; k <= c.Roles.Count; k++)
                if (ImGui.Selectable($"{c.RoleName(k)}##mr{k}", c.MyRole == k)) c.MyRole = k;
            ImGui.Separator();
            if (ImGui.Selectable("Tous les rôles", c.MyRole == 0)) c.MyRole = 0;
            ImGui.EndCombo();
        }

        ImGui.SameLine();
        if (c.MyRole < 0) ImGui.TextColored(Red, "Choisis ton rôle avant de lancer.");
        else if (c.MyRole == 0) ImGui.TextColored(Gold, "Tu joues les lignes de tout le monde : à garder pour la mise en scène.");
        else ImGui.TextColored(Soft, "Tu joues tes lignes et celles de tout le monde. Les autres sont grisées.");
    }

    // ---------------------------------------------------------------- lecture

    private void DrawTransport(Choreography c)
    {
        var player = this.Player;
        ImGui.BeginDisabled(c.NeedsRole);
        if (!player.Playing)
        {
            if (ImGui.Button(player.Position > 0 ? "Reprendre d'ici" : "Lancer", new Vector2(120, 0))) player.Start(c);
            if (player.Position > 0 && ImGui.IsItemHovered()) ImGui.SetTooltip("Repart tout de suite de la tête de lecture, sans décompte.\nLes repères déjà passés ne sont pas rejoués.");
        }
        else if (ImGui.Button(player.Paused ? "Continuer" : "Pause", new Vector2(120, 0)))
        {
            player.TogglePause();
        }

        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button("Stop")) player.Stop();

        ImGui.SameLine();
        var word = this.Config.TriggerWord.Trim();
        ImGui.BeginDisabled(player.Playing || word.Length == 0 || c.NeedsRole);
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

        ImGui.SameLine();
        if (ImGui.Button("Réglages…")) ImGui.OpenPopup("reglages");
        this.DrawSettingsPopup();

        ImGui.SameLine();
        if (ImGui.Button(this.plugin.StageOpen ? "Fermer la scène" : "Fenêtre de scène")) this.plugin.ToggleStage();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Une petite fenêtre pour le spectacle : le temps, la section en cours et les prochains repères.\nElle sert aussi de prompteur. Commande : /entrechat scene");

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
    }

    private void DrawSettingsPopup()
    {
        if (!ImGui.BeginPopup("reglages")) return;
        ImGui.TextColored(Soft, "Mots lus dans le chat, pour tout le groupe à la fois");
        ImGui.SetNextItemWidth(100);
        ImGui.InputTextWithHint("Mot de pause", "~pause", ref this.Config.PauseWord, 30);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Met la lecture en pause chez tous ceux qui le lisent. Le mot de départ la relance.\nLaisse vide pour ne pas l'utiliser.");
        ImGui.SetNextItemWidth(100);
        ImGui.InputTextWithHint("Mot d'arrêt", "~stop", ref this.Config.StopWord, 30);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Arrête la lecture chez tous ceux qui le lisent. Laisse vide pour ne pas l'utiliser.");

        ImGui.Separator();
        ImGui.TextColored(Soft, "Rappels privés");
        ImGui.Checkbox("Les afficher aussi en grand à l'écran", ref this.Config.BigEcho);
        ImGui.SetNextItemWidth(100);
        if (ImGui.BeginCombo("Son", this.Config.EchoSound == 0 ? "Aucun" : $"<se.{this.Config.EchoSound}>"))
        {
            for (var k = 0; k <= 16; k++)
            {
                if (!ImGui.Selectable(k == 0 ? "Aucun" : $"<se.{k}>", k == this.Config.EchoSound)) continue;
                this.Config.EchoSound = k;
                Player.PlaySound(k);
            }

            ImGui.EndCombo();
        }

        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Les sons de chat du jeu. Toi seul l'entends.");

        ImGui.EndPopup();
    }

    // ---------------------------------------------------------------- sections, tempo

    private void DrawSections(Choreography c)
    {
        var player = this.Player;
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

        // Tempo : une grille de temps sur la frise, sur laquelle les repères s'aimantent.
        ImGui.SameLine(0, 24);
        ImGui.SetNextItemWidth(70);
        ImGui.InputFloat("BPM", ref c.Bpm, 0, 0, "%.1f");

        // On ne corrige la valeur qu'une fois la saisie finie : sinon « 1 » serait effacé avant qu'on tape « 120 ».
        if (ImGui.IsItemDeactivatedAfterEdit()) c.Bpm = c.Bpm < 20 ? 0 : Math.Min(c.Bpm, 400);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Tempo de la musique, en battements par minute. 0 : pas de métronome.");
        ImGui.SameLine();
        if (ImGui.Button("Battre le tempo"))
        {
            var now = DateTime.UtcNow;
            if (this.taps.Count > 0 && (now - this.taps[^1]).TotalSeconds > 2.5) this.taps.Clear();
            this.taps.Add(now);
            if (this.taps.Count > 8) this.taps.RemoveAt(0);
            if (this.taps.Count >= 3)
                c.Bpm = Math.Clamp(MathF.Round((float)(60 * (this.taps.Count - 1) / (this.taps[^1] - this.taps[0]).TotalSeconds * 10)) / 10, 20, 400);
        }

        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Clique en rythme avec la musique, au moins trois fois : le tempo se règle tout seul.");
        if (c.Bpm > 0)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(70);
            if (ImGui.InputFloat("1er temps (s)", ref c.BeatOffset, 0, 0, "%.2f")) c.BeatOffset = Math.Clamp(c.BeatOffset, 0, c.Duration);
            ImGui.SameLine();
            ImGui.Checkbox("Aimanter", ref this.Config.SnapBeat);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Les repères glissés ou créés se posent sur les temps et les demi-temps. Maj : placement libre, par pas de 0,1 s.");
        }

        // Sections : des marqueurs nommés sur la règle, pour s'y rendre d'un clic.
        ImGui.TextUnformatted("Sections");
        for (var i = 0; i < c.Markers.Count; i++)
        {
            var m = c.Markers[i];
            ImGui.SameLine();
            if (ImGui.SmallButton($"{(m.Name.Length > 0 ? m.Name : "Section")}##sec{i}"))
            {
                player.Seek(m.Time);
                player.CommitSeek();
            }

            if (ImGui.IsItemHovered()) ImGui.SetTooltip($"Place la tête de lecture à {FormatTime(m.Time)}.");
        }

        ImGui.SameLine();
        if (ImGui.SmallButton("+ Section")) ImGui.OpenPopup("section");
        if (ImGui.BeginPopup("section"))
        {
            ImGui.TextColored(Soft, $"Nouvelle section à {FormatTime(player.Position)}, là où se trouve la tête de lecture.");
            foreach (var name in Sections.Suggested)
            {
                if (ImGui.Selectable(name)) this.AddMarker(c, name);
            }

            ImGui.Separator();
            ImGui.SetNextItemWidth(180);
            var enter = ImGui.InputTextWithHint("##secname", "Nom personnalisé", ref this.newSection, 30, ImGuiInputTextFlags.EnterReturnsTrue);
            ImGui.SameLine();
            if ((ImGui.Button("Ajouter") || enter) && this.newSection.Trim().Length > 0)
            {
                this.AddMarker(c, this.newSection.Trim());
                this.newSection = "";
                ImGui.CloseCurrentPopup();
            }

            ImGui.EndPopup();
        }

        if (c.Markers.Count == 0) return;
        ImGui.SameLine();
        if (ImGui.SmallButton("Modifier…")) ImGui.OpenPopup("sections");
        if (!ImGui.BeginPopup("sections")) return;
        for (var i = 0; i < c.Markers.Count; i++)
        {
            var m = c.Markers[i];
            ImGui.SetNextItemWidth(170);
            ImGui.InputTextWithHint($"##mn{i}", "Nom", ref m.Name, 30);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(110);
            if (ImGui.InputFloat($"s##mt{i}", ref m.Time, 0.5f, 5f, "%.1f")) m.Time = Math.Clamp(m.Time, 0, c.Duration);
            ImGui.SameLine();
            if (!ImGui.Button($"Retirer##md{i}")) continue;
            c.Markers.RemoveAt(i);
            break;
        }

        if (!ImGui.IsAnyItemActive()) c.Markers.Sort((a, b) => a.Time.CompareTo(b.Time));
        ImGui.EndPopup();
    }

    private void AddMarker(Choreography c, string name)
    {
        c.Markers.Add(new Marker { Name = name, Time = (float)Math.Clamp(Math.Round(this.Player.Position * 10) / 10, 0, c.Duration) });
        c.Markers.Sort((a, b) => a.Time.CompareTo(b.Time));
    }

    // ---------------------------------------------------------------- frise

    private void DrawTimeline(Choreography c)
    {
        var rows = Math.Max(1, c.Tracks.Count);
        var height = RulerHeight + (rows * RowHeight) + ImGui.GetStyle().ScrollbarSize + 4;
        var pps = this.Config.Zoom;
        var io = ImGui.GetIO();

        // Colonne de gauche : nom des lignes, et le rôle qui les joue.
        var start = ImGui.GetCursorPos();
        for (var i = 0; i < c.Tracks.Count; i++)
        {
            var t = c.Tracks[i];
            ImGui.SetCursorPos(start + new Vector2(0, RulerHeight + (i * RowHeight) + 2));
            var color = KindColors[(int)t.Kind];
            if (!c.IsMine(t)) color.W = 0.4f;
            ImGui.PushStyleColor(ImGuiCol.Text, color);
            var label = t.Name.Length > 0 ? t.Name : KindNames[(int)t.Kind];
            if (c.Roles.Count > 0 && t.Role > 0) label += $" · {c.RoleName(t.Role)}";
            if (ImGui.Selectable($"{label}##tr{i}", i == this.selTrack, ImGuiSelectableFlags.None, new Vector2(HeaderWidth, RowHeight - 4)))
            {
                this.selTrack = i;
                this.ClearSelection();
            }

            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered() && !c.IsMine(t)) ImGui.SetTooltip($"Ligne de « {c.RoleName(t.Role)} » : tu ne la joues pas.");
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
        var bottom = origin.Y + size.Y;

        // Fond des lignes.
        for (var i = 0; i < rows; i++)
        {
            var y = origin.Y + RulerHeight + (i * RowHeight);
            var bg = i == this.selTrack ? new Vector4(1, 1, 1, 0.09f) : new Vector4(1, 1, 1, i % 2 == 0 ? 0.035f : 0.015f);
            dl.AddRectFilled(new Vector2(origin.X, y), new Vector2(endX, y + RowHeight - 2), ImGui.GetColorU32(bg));
        }

        // Temps du métronome.
        if (c.Beat > 0 && c.Beat * pps >= 5)
        {
            var n = 0;
            for (var s = c.BeatOffset; s <= c.Duration + 0.001f; s += c.Beat, n++)
            {
                var x = origin.X + (s * pps);
                dl.AddLine(new Vector2(x, origin.Y + RulerHeight), new Vector2(x, bottom), Col(Gold, n % 4 == 0 ? 0.30f : 0.12f));
            }
        }

        // Règle graduée.
        var step = TickSteps.FirstOrDefault(s => s * pps >= 70, 600f);
        var minor = step / (step is 1 or 2 or 10 or 60 or 120 or 600 ? 2 : 5);
        for (var s = 0f; s <= c.Duration + 0.001f; s += minor)
        {
            var x = origin.X + (s * pps);
            var major = Math.Abs((s / step) - MathF.Round(s / step)) < 0.001f;
            dl.AddLine(new Vector2(x, origin.Y + (major ? 20 : 32)), new Vector2(x, origin.Y + RulerHeight), Col(Soft, major ? 0.9f : 0.4f));
            if (!major) continue;
            if (c.Beat <= 0) dl.AddLine(new Vector2(x, origin.Y + RulerHeight), new Vector2(x, bottom), Col(Soft, 0.12f));
            var m = (int)(s / 60);
            dl.AddText(new Vector2(x + 4, origin.Y + 18), Col(Soft), $"{m}:{(int)(s - (m * 60)):00}");
        }

        dl.AddLine(new Vector2(endX, origin.Y), new Vector2(endX, bottom), Col(Red, 0.8f), 2);

        // Sections.
        Marker? hoverMarker = null;
        foreach (var m in c.Markers)
        {
            var x = origin.X + (m.Time * pps);
            var name = m.Name.Length > 0 ? m.Name : "Section";
            dl.AddLine(new Vector2(x, origin.Y), new Vector2(x, bottom), Col(Gold, 0.45f));
            dl.AddTriangleFilled(new Vector2(x, origin.Y), new Vector2(x + 8, origin.Y + 5), new Vector2(x, origin.Y + 10), Col(Gold));
            dl.AddText(new Vector2(x + 10, origin.Y), Col(Gold), name);
            if (hovered && mouse.Y < origin.Y + 16 && mouse.X >= x - 4 && mouse.X <= x + 10 + ImGui.CalcTextSize(name).X) hoverMarker = m;
        }

        // Repères.
        Cue? hoverCue = null;
        var hoverRow = hovered && mouse.Y >= origin.Y + RulerHeight ? (int)((mouse.Y - origin.Y - RulerHeight) / RowHeight) : -1;
        for (var i = 0; i < c.Tracks.Count; i++)
        {
            var t = c.Tracks[i];
            var color = KindColors[(int)t.Kind];
            var dim = c.IsMine(t) ? 1f : 0.35f;
            var y = origin.Y + RulerHeight + (i * RowHeight);
            var sorted = t.Cues.OrderBy(q => q.Time).ToList();
            for (var k = 0; k < sorted.Count; k++)
            {
                var cue = sorted[k];
                var x = origin.X + (cue.Time * pps);
                var w = Math.Max(cue.Length * pps, 8);
                if (t.Kind == TrackKind.Echo && cue.Lead > 0)
                {
                    var lx = origin.X + (Math.Max(0, cue.Time - cue.Lead) * pps);
                    dl.AddRectFilled(new Vector2(lx, y + 12), new Vector2(x, y + RowHeight - 14), Col(color, 0.30f * dim));
                    dl.AddLine(new Vector2(lx, y + 6), new Vector2(lx, y + RowHeight - 8), Col(color, 0.7f * dim));
                }

                dl.AddRectFilled(new Vector2(x, y + 4), new Vector2(x + w, y + RowHeight - 6), Col(color, (cue.Length > 0 ? 0.55f : 1f) * dim), 3);
                dl.AddRectFilled(new Vector2(x, y + 4), new Vector2(x + 3, y + RowHeight - 6), Col(color, dim));
                if (this.selection.Contains(cue)) dl.AddRect(new Vector2(x - 1, y + 3), new Vector2(x + w + 1, y + RowHeight - 5), 0xFFFFFFFF, 3);
                else if (Player.TooLong(t, cue)) dl.AddRect(new Vector2(x - 1, y + 3), new Vector2(x + w + 1, y + RowHeight - 5), Col(Red), 3, ImDrawFlags.None, 2);

                var nextX = k + 1 < sorted.Count ? origin.X + ((sorted[k + 1].Time - (t.Kind == TrackKind.Echo ? sorted[k + 1].Lead : 0)) * pps) : endX + 60;
                var inside = cue.Length > 0 && w > 30;
                var textX = inside ? x + 7 : x + w + 5;
                if (nextX - textX > 12)
                {
                    dl.PushClipRect(new Vector2(textX, y), new Vector2(Math.Max(nextX - 4, inside ? x + w : 0), y + RowHeight), true);
                    dl.AddText(new Vector2(textX, y + 7), inside ? Col(new Vector4(1, 1, 1, 1), dim) : Col(color, dim), CueLabel(t, cue));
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
            dl.AddTriangleFilled(new Vector2(px - 6, origin.Y + 14), new Vector2(px + 6, origin.Y + 14), new Vector2(px, origin.Y + 23), 0xFFFFFFFF);
            if (this.Player.Playing && !this.Player.Paused && !this.seeking)
            {
                var local = (float)pos * pps;
                var view = ImGui.GetWindowWidth();
                if (local > ImGui.GetScrollX() + view - 80 || local < ImGui.GetScrollX()) ImGui.SetScrollX(Math.Max(0, local - 80));
            }
        }

        // Souris.
        var time = Math.Clamp((mouse.X - origin.X) / pps, 0, c.Duration);
        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            if (hoverMarker != null)
            {
                this.Player.Seek(hoverMarker.Time);
                this.Player.CommitSeek();
            }
            else if (mouse.Y < origin.Y + RulerHeight)
            {
                this.seeking = true;
            }
            else if (hoverCue != null)
            {
                this.selTrack = hoverRow;
                if (io.KeyCtrl)
                {
                    // Ctrl+clic : ajoute le repère à la sélection, ou l'en retire.
                    if (!this.selection.Remove(hoverCue)) this.selection.Add(hoverCue);
                    this.selCue = this.selection.Contains(hoverCue) ? hoverCue : this.selection.FirstOrDefault();
                }
                else
                {
                    if (!this.selection.Contains(hoverCue)) this.SelectOnly(hoverCue);
                    this.selCue = hoverCue;
                    this.dragCue = hoverCue;
                    this.dragOffset = time - hoverCue.Time;
                }
            }
            else if (hoverRow >= 0 && hoverRow < c.Tracks.Count)
            {
                this.selTrack = hoverRow;
                if (!io.KeyCtrl) this.ClearSelection();
                this.boxStart = mouse;
            }
        }

        if (hovered && hoverCue == null && hoverRow >= 0 && hoverRow < c.Tracks.Count && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
        {
            var cue = new Cue { Time = Math.Clamp(this.Snap(c, time), 0, c.Duration) };
            c.Tracks[hoverRow].Cues.Add(cue);
            this.selTrack = hoverRow;
            this.SelectOnly(cue);
            this.boxStart = null;
        }

        // Rectangle de sélection : glisser dans le vide entoure plusieurs repères.
        if (this.boxStart is { } bs)
        {
            var a = Vector2.Min(bs, mouse);
            var b = Vector2.Max(bs, mouse);
            var active = b.X - a.X > 4 || b.Y - a.Y > 4;
            if (active)
            {
                dl.AddRectFilled(a, b, 0x30FFFFFF);
                dl.AddRect(a, b, 0xA0FFFFFF);
            }

            if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                if (active)
                {
                    var t0 = (a.X - origin.X) / pps;
                    var t1 = (b.X - origin.X) / pps;
                    var r0 = (int)Math.Floor((a.Y - origin.Y - RulerHeight) / RowHeight);
                    var r1 = (int)Math.Floor((b.Y - origin.Y - RulerHeight) / RowHeight);
                    for (var i = Math.Max(0, r0); i <= r1 && i < c.Tracks.Count; i++)
                        foreach (var q in c.Tracks[i].Cues.Where(q => q.Time + q.Length >= t0 && q.Time <= t1)) this.selection.Add(q);
                    this.selCue = this.selection.OrderBy(q => q.Time).FirstOrDefault();
                }

                this.boxStart = null;
            }
        }

        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            if (this.seeking) this.Player.CommitSeek();
            this.dragCue = null;
            this.seeking = false;
        }

        if (this.seeking) this.Player.Seek(time);
        if (this.dragCue != null && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
        {
            // Tous les repères sélectionnés suivent celui qu'on tire, en gardant leurs écarts.
            var target = Math.Clamp(this.Snap(c, time - this.dragOffset), 0, c.Duration);
            this.ShiftSelection(c, target - this.dragCue.Time);
        }

        if (hoverCue != null && this.dragCue == null && this.boxStart == null)
        {
            var track = c.Tracks[hoverRow];
            var lead = track.Kind == TrackKind.Echo && hoverCue.Lead > 0 ? $"\nPréavis {hoverCue.Lead:0.#} s avant" : "";
            var target = Player.TargetLabel(track, hoverCue) is { Length: > 0 } tl ? $"\nAvant : {tl}" : "";
            var tooLong = Player.TooLong(track, hoverCue) ? "\nTrop long pour le jeu : ne sera pas envoyé." : "";
            ImGui.SetTooltip($"{FormatTime(hoverCue.Time)}  {CueLabel(track, hoverCue)}{lead}{target}{tooLong}");
        }
        else if (hoverMarker != null)
        {
            ImGui.SetTooltip($"{hoverMarker.Name} · {FormatTime(hoverMarker.Time)}\nClic : placer la tête de lecture ici.");
        }

        ImGui.EndChild();
        ImGui.TextColored(Soft, "Double-clic : nouveau repère · glisser : déplacer · Ctrl+clic ou glisser dans le vide : sélection multiple");
        ImGui.TextColored(Soft, "Ctrl+C / Ctrl+V : copier, coller · Suppr : supprimer · flèches : décaler · Ctrl+Z / Ctrl+Y : annuler, rétablir · Maj : pas fin");
    }

    /// <summary>Texte affiché sur la frise pour un repère.</summary>
    private static string CueLabel(Track t, Cue cue)
    {
        if (cue.Text.Length == 0) return "(vide)";
        if (t.Kind != TrackKind.Macro || !Macros.TryNumber(cue.Text, out var number)) return cue.Text.Replace('\n', ' ');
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
                this.ClearSelection();
            }

            ImGui.PopStyleColor();
        }

        if (c.Tracks.Count == 0) return;
        var i = this.selTrack;
        var t = c.Tracks[i];

        ImGui.TextColored(KindColors[(int)t.Kind], "Ligne");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(150);
        ImGui.InputTextWithHint("##tname", "Nom de la ligne", ref t.Name, 40);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(110);
        if (ImGui.BeginCombo("##tkind", KindNames[(int)t.Kind]))
        {
            for (var k = 0; k < KindNames.Length; k++)
                if (ImGui.Selectable(KindNames[k], k == (int)t.Kind)) t.Kind = (TrackKind)k;
            ImGui.EndCombo();
        }

        if (t.Kind == TrackKind.Text)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(160);
            if (ImGui.BeginCombo("##tchan", Channels.All[t.Channel].Label))
            {
                for (var k = 0; k < Channels.All.Length; k++)
                    if (ImGui.Selectable(Channels.All[k].Label, k == t.Channel)) t.Channel = k;
                ImGui.EndCombo();
            }

            ImGui.SameLine();
            ImGui.Checkbox("Prompteur", ref t.Manual);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Coché : ces textes ne sont pas envoyés. Ils s'affichent dans la fenêtre de scène\nau bon moment, pour que tu les tapes toi-même dans le chat.");
        }
        else if (t.Kind == TrackKind.Macro)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(160);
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

        if (c.Roles.Count > 0)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(150);
            if (ImGui.BeginCombo("##trole", c.RoleName(t.Role)))
            {
                for (var k = 0; k <= c.Roles.Count; k++)
                    if (ImGui.Selectable($"{c.RoleName(k)}##tro{k}", k == t.Role)) t.Role = k;
                ImGui.EndCombo();
            }

            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Qui joue cette ligne : un rôle précis, ou tout le monde.");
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
        var remove = ImGui.Button("Supprimer la ligne");
        ImGui.EndDisabled();
        if (t.Cues.Count > 0 && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Cette ligne contient des repères : maintiens Ctrl pour la supprimer.");
        if (!remove) return;
        c.Tracks.RemoveAt(i);
        this.ClearSelection();
    }

    // ---------------------------------------------------------------- sélection multiple

    private void DrawSelectionTools(Choreography c)
    {
        ImGui.TextColored(Gold, $"{this.selection.Count} repères sélectionnés");
        ImGui.SameLine();
        ImGui.TextColored(Soft, $"de {FormatTime(this.selection.Min(q => q.Time))} à {FormatTime(this.selection.Max(q => q.Time))}");

        ImGui.TextUnformatted("Décaler de");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(90);
        if (ImGui.InputFloat("s##shift", ref this.shiftStep, 0, 0, "%.1f")) this.shiftStep = Math.Clamp(this.shiftStep, 0.1f, 600);
        ImGui.SameLine();
        if (ImGui.Button("< Plus tôt")) this.ShiftSelection(c, -this.shiftStep);
        ImGui.SameLine();
        if (ImGui.Button("Plus tard >")) this.ShiftSelection(c, this.shiftStep);

        if (ImGui.Button("Copier")) this.CopySelection(c);
        ImGui.SameLine();
        ImGui.BeginDisabled(this.clipboard.Count == 0);
        if (ImGui.Button("Coller à la tête de lecture")) this.Paste(c);
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button("Supprimer la sélection")) this.DeleteSelection(c);
        ImGui.SameLine();
        if (ImGui.Button("Désélectionner")) this.ClearSelection();
    }

    // ---------------------------------------------------------------- repère

    private void DrawCueEditor(Choreography c)
    {
        var cue = this.selCue;
        var t = cue == null ? null : c.Tracks.FirstOrDefault(x => x.Cues.Contains(cue));
        if (cue == null || t == null)
        {
            ImGui.TextColored(Soft, "Aucun repère sélectionné. Double-clique sur une ligne de la frise pour en poser un.");
            if (this.clipboard.Count > 0 && ImGui.Button("Coller à la tête de lecture")) this.Paste(c);
            return;
        }

        var color = KindColors[(int)t.Kind];
        ImGui.TextColored(color, $"Repère · {KindNames[(int)t.Kind]} · {t.Name}{(t.Role > 0 && c.Roles.Count > 0 ? " · " + c.RoleName(t.Role) : "")}");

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
                var hint = Channels.All[t.Channel].Prefix.Length == 0 ? "Commande complète, par exemple : /gpose" : $"Texte {(t.Manual ? "à taper" : "envoyé")} en {Channels.All[t.Channel].Label}";
                this.DrawTextField("##ctext", hint, ref cue.Text, ChatLimits.MaxBytes);
                if (!t.Manual) this.DrawTargetField(c, cue, "avant d'envoyer le texte. Dans le texte, <t> s'écrit alors comme son nom.");
                break;

            case TrackKind.Macro:
                this.DrawMacroPicker(t, cue);
                break;

            case TrackKind.Emote:
                this.DrawEmotePicker(c, cue);
                break;

            default:
                this.DrawTextField("##cecho", "Rappel visible par toi seul : « Déplace-toi vers la droite »", ref cue.Text, 300);
                ImGui.SetNextItemWidth(130);
                if (ImGui.InputFloat("Préavis (s)", ref cue.Lead, 1f, 5f, "%.0f")) cue.Lead = Math.Clamp(cue.Lead, 0, 600);
                ImGui.SameLine();
                if (cue.Lead > 0 && cue.Time - cue.Lead < 0) ImGui.TextColored(Red, "Le préavis tomberait avant le début : il ne sera pas affiché.");
                else if (cue.Lead > 0) ImGui.TextColored(Soft, $"À {FormatTime(cue.Time - cue.Lead)} : « Dans {cue.Lead:0.#} s : … », puis le rappel à {FormatTime(cue.Time)}.");
                else ImGui.TextColored(Soft, "0 : le rappel s'affiche seulement au moment voulu.");
                break;
        }

        var line = Player.LineFor(t, cue);
        if (ImGui.Button("Essayer maintenant")) this.Player.Test(t, cue);
        ImGui.SameLine();
        if (ImGui.Button("Dupliquer le repère"))
        {
            var copy = cue.Clone();
            copy.Time = Math.Min(c.Duration, cue.Time + Math.Max(cue.Length, 2));
            t.Cues.Add(copy);
            this.SelectOnly(copy);
        }

        ImGui.SameLine();
        if (ImGui.Button("Supprimer le repère"))
        {
            t.Cues.Remove(cue);
            this.ClearSelection();
        }

        ImGui.SameLine();
        if (ImGui.Button("Sélectionner la suite")) this.SelectWhere(c, q => q.Time >= cue.Time);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Sélectionne ce repère et tous ceux qui viennent après, sur toutes les lignes :\npratique pour tout décaler après un changement.");

        ImGui.SameLine();
        if (line.Length == 0) ImGui.TextColored(Red, t.Kind == TrackKind.Text && cue.Text.Trim().Length > 0 ? "Une commande libre doit commencer par /" : "Repère vide : il sera ignoré.");
        else if (t.Kind == TrackKind.Echo) ImGui.TextColored(Soft, "Visible par toi seul.");
        else if (t.Kind == TrackKind.Macro) ImGui.TextColored(Soft, $"Lancera : {line}");
        else if (t.Kind == TrackKind.Text && t.Manual) ImGui.TextColored(Gold, "Prompteur : à taper toi-même, rien n'est envoyé.");
        else ImGui.TextColored(Soft, $"Enverra : {(Player.TargetLabel(t, cue) is { Length: > 0 } tl ? $"({tl}) " : "")}{line}");

        // Limite du jeu : un message, commande du canal comprise, tient en 500 octets.
        if (t.Kind == TrackKind.Text && line.Length > 0)
        {
            var bytes = ChatLimits.Bytes(line);
            var over = bytes > ChatLimits.MaxBytes;
            ImGui.TextColored(over ? Red : bytes > ChatLimits.MaxBytes * 0.9f ? Gold : Soft,
                over ? $"{bytes} / {ChatLimits.MaxBytes} : trop long de {bytes - ChatLimits.MaxBytes}. Le jeu refuserait ce message{(t.Manual ? "." : ", il ne sera pas envoyé.")}"
                     : $"{bytes} / {ChatLimits.MaxBytes} caractères (limite du jeu)");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Le jeu accepte 500 octets par message, commande du canal comprise (« /s » et l'espace).\nUne lettre accentuée compte pour 2, la plupart des symboles spéciaux pour 3.");
        }
    }

    /// <summary>Zone de saisie d'un texte : un rectangle de quelques lignes. Entrée passe à la ligne ; à l'envoi, le jeu reçoit un seul message.</summary>
    private void DrawTextField(string id, string hint, ref string text, int max)
    {
        if (text.Length == 0) ImGui.TextColored(Soft, hint);
        ImGui.InputTextMultiline(id, ref text, max, new Vector2(-1, ImGui.GetTextLineHeight() * 4.5f));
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

    private void DrawEmotePicker(Choreography c, Cue cue)
    {
        var emotes = this.plugin.Emotes;
        var current = this.plugin.FindEmote(cue.Text);
        var preview = current?.Name ?? (cue.Text.Length > 0 ? cue.Text : "Choisir une emote…");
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
                    && !e.Command.Contains(filter, StringComparison.OrdinalIgnoreCase)
                    && !e.Alias.Contains(filter, StringComparison.CurrentCultureIgnoreCase)) continue;
                if (!ImGui.Selectable($"{e.Name}   {e.Command}", e == current)) continue;
                cue.Text = e.Command;

                // La durée de l'animation est lue dans les données du jeu : le bloc prend sa largeur tout seul.
                var found = this.plugin.EmoteDuration(e);
                if (found > 0) cue.Length = Math.Min(found, c.Duration);
            }

            ImGui.EndCombo();
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(180);
        ImGui.InputTextWithHint("Commande", "/dance", ref cue.Text, 60);

        if (current != null)
        {
            var d = this.plugin.EmoteDuration(current);
            if (d > 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(Soft, current.Loop ? $"En boucle, un cycle : {d:0.#} s" : $"Animation : {d:0.#} s");
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(current.Loop
                        ? "Cette emote tourne en boucle jusqu'à ce que tu bouges ou en lances une autre.\nLa durée est celle d'un cycle, lue dans les données du jeu."
                        : "Durée de l'animation lue dans les données du jeu. Elle peut varier un peu d'une race à l'autre.");
                if (Math.Abs(cue.Length - d) > 0.05f)
                {
                    ImGui.SameLine();
                    if (ImGui.SmallButton("Appliquer")) cue.Length = Math.Min(d, c.Duration);
                }
            }
        }

        this.DrawTargetField(c, cue, "avant de lancer l'emote, pour qu'elle lui soit adressée.");
    }

    /// <summary>Choix de la cible d'un repère : ne pas y toucher, n'avoir aucune cible, ou viser un personnage.</summary>
    private void DrawTargetField(Choreography c, Cue cue, string why)
    {
        var mode = cue.Target == Targets.None ? 1 : cue.Target.Length > 0 || this.targetOpen == cue ? 2 : 0;
        string[] modes = ["Ne pas changer", "Aucune cible", "Un personnage"];
        ImGui.SetNextItemWidth(170);
        if (ImGui.BeginCombo("Cible", modes[mode]))
        {
            if (ImGui.Selectable(modes[0], mode == 0))
            {
                cue.Target = "";
                this.targetOpen = null;
            }

            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Le plugin ne touche pas à ta cible : le repère se joue avec celle que tu as à ce moment-là, s'il y en a une.");
            if (ImGui.Selectable(modes[1], mode == 1))
            {
                cue.Target = Targets.None;
                this.targetOpen = null;
            }

            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Le plugin retire ta cible juste avant : le repère ne s'adresse à personne.");
            if (ImGui.Selectable(modes[2], mode == 2))
            {
                if (cue.Target == Targets.None) cue.Target = "";
                this.targetOpen = cue;
            }

            var named = c.Roles.Where(r => r.Character.Trim().Length > 0).ToList();
            if (named.Count > 0) ImGui.Separator();
            foreach (var r in named)
            {
                if (ImGui.Selectable($"{(r.Name.Length > 0 ? r.Name : "Rôle")} · {r.Character.Trim()}")) cue.Target = r.Character.Trim();
            }

            ImGui.EndCombo();
        }

        if (mode != 2)
        {
            if (mode == 1)
            {
                ImGui.SameLine();
                ImGui.TextColored(Soft, "Ta cible est retirée juste avant.");
            }

            return;
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(280);
        ImGui.InputTextWithHint("##cible", "Prénom Nom@Serveur", ref cue.Target, 60);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Nom complet du personnage, tel qu'il s'affiche en jeu : « Prénom Nom@Serveur ».\n"
                             + "Le serveur est celui d'origine du personnage. Tu peux l'omettre : « Prénom Nom » suffit,\n"
                             + "sauf si deux personnages portent le même nom.\n"
                             + "Le personnage doit être affiché près de toi au moment du repère. Il est ciblé " + why + "\n"
                             + "Tu peux aussi écrire une désignation du jeu : <f> (focalisation), <2> (2e du groupe), <tt>…");
    }
}

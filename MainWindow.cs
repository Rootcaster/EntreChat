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
        new(0.72f, 0.62f, 0.95f, 1f),
        new(0.95f, 0.55f, 0.35f, 1f),
    ];

    private static readonly string[] RedrawNames = ["Mon personnage", "Ma mascotte seule", "Mon personnage et ma mascotte", "Rien"];
    private static readonly string[] KindNames = ["Texte", "Emote", "Écho privé", "Macro", "Placement", "Mod"];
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
    private string emoteQuery = "";
    private List<EmoteInfo>? emoteHits;
    private List<(string, string, string)>? emoteKeys;
    private int emoteIndex;
    private bool emoteOpen;
    private string modFilter = "";
    private bool emoteFuzzy;
    private Cue? emoteCue;
    private string newSection = "";
    private string message = "";
    private string pickerSearch = "";
    private bool messageIsError;
    private int gotoMinutes;
    private int gotoSeconds;
    private float shiftStep = 1f;
    private DateTime lastSave = DateTime.UtcNow;
    private DateTime lastObserve = DateTime.MinValue;

    public MainWindow(Plugin plugin)
        : base($"EntreChat {Plugin.VersionLabel}###EntreChatMain")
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
        if (this.DrawHeader(c)) return;
        this.DrawTransport(c);
        if (this.DrawTabs(c)) return;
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

    internal void Say(string text, bool error)
    {
        this.message = text;
        this.messageIsError = error;
    }

    private void ClearSelection()
    {
        this.selection.Clear();
        this.selCue = null;
    }

    /// <summary>Choisit ce repère, comme un clic sur la frise. Sert au plan de scène.</summary>
    public void SelectCue(Cue cue) => this.SelectOnly(cue);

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
    /// <summary>
    /// En-tête, toujours visible : l'assistant, la bibliothèque, la chorégraphie ouverte et la case « Mode simple ».
    /// </summary>
    private bool DrawHeader(Choreography c)
    {
        // L'assistant est le point d'entrée de ceux qui découvrent : un bouton plein, en premier.
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.62f, 0.45f, 0.12f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.74f, 0.55f, 0.16f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.82f, 0.62f, 0.20f, 1f));
        if (ImGui.Button("Assistant de création")) this.plugin.OpenWizard(c.Folder);
        ImGui.PopStyleColor(3);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Pour découvrir le plugin : quelques questions simples, une explication à chaque étape,\net une chorégraphie prête à remplir à la fin.");
        ImGui.SameLine();
        if (ImGui.Button("Guide")) this.plugin.ToggleGuide();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Le lexique du plugin : chaque mot de cette fenêtre, expliqué en une phrase.");
        ImGui.SameLine();
        if (ImGui.Button(this.plugin.LibraryOpen ? "Fermer la bibliothèque" : "Bibliothèque")) this.plugin.ToggleLibrary();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Toutes tes chorégraphies, rangées par dossiers : un album, un spectacle, une soirée…\nOn y cherche, on y range et on y change l'ordre.");
        ImGui.SameLine();
        if (this.DrawQuickPicker(c)) return true;

        // Calée à droite d'après la largeur réelle du texte : la taille de police change d'un joueur à l'autre.
        var simpleWidth = ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X + ImGui.CalcTextSize("Mode simple").X;
        ImGui.SameLine();
        ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX() + 12, ImGui.GetContentRegionMax().X - simpleWidth));
        ImGui.Checkbox("Mode simple", ref this.Config.SimpleMode);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Coché : la fenêtre ne montre que l'essentiel pour créer et essayer une chorégraphie.\n"
                             + "Les onglets Rôles, Tempo et sections, et Concert n'apparaissent que si la chorégraphie s'en sert.\n"
                             + "Décoché : tous les outils sont affichés.");

        if (this.message.Length > 0) ImGui.TextColored(this.messageIsError ? Red : Green, this.message);
        else if (this.Config.SimpleMode && c.Tracks.All(t => t.Cues.Count == 0))
            ImGui.TextColored(Gold, "Frise vide : double-clique sur une ligne pour poser un repère, ou laisse-toi guider par l'assistant de création.");
        return false;
    }

    /// <summary>Les réglages, rangés par onglets. En mode simple, seuls ceux dont la chorégraphie se sert sont montrés.</summary>
    private bool DrawTabs(Choreography c)
    {
        var simple = this.Config.SimpleMode;
        var changed = false;
        if (!ImGui.BeginTabBar("onglets")) return false;
        if (ImGui.BeginTabItem("Chorégraphie"))
        {
            changed = this.DrawFileTab(c);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Lecture"))
        {
            this.DrawPlayTab(c);
            ImGui.EndTabItem();
        }

        if ((!simple || c.Roles.Count > 0) && ImGui.BeginTabItem("Rôles"))
        {
            this.DrawRoles(c);
            ImGui.EndTabItem();
        }

        if ((!simple || c.Markers.Count > 0 || c.Bpm > 0) && ImGui.BeginTabItem("Tempo et sections"))
        {
            this.DrawSections(c);
            ImGui.EndTabItem();
        }

        if ((!simple || c.Stage.Set || c.Tracks.Any(t => t.Kind == TrackKind.Place)) && ImGui.BeginTabItem("Scène"))
        {
            this.DrawStageTab(c);
            ImGui.EndTabItem();
        }

        if ((!simple || c.Folder.Length > 0 || this.Player.Armed) && ImGui.BeginTabItem("Concert"))
        {
            this.DrawConcert(c);
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
        return changed;
    }

    /// <summary>Repère en cours d'édition, pour mettre sa marque en valeur au sol.</summary>
    public Cue? SelectedCue => this.selection.Count == 1 ? this.selection.First() : null;

    /// <summary>Onglet « Scène » : le point d'où sont mesurés les placements, et l'affichage des marques au sol.</summary>
    private void DrawStageTab(Choreography c)
    {
        var me = GroundOverlay.Me();
        ImGui.BeginDisabled(me == null);
        if (ImGui.Button(c.Stage.Set ? "Reposer la scène ici" : "Poser la scène ici") && me != null)
        {
            c.Stage.Set = true;
            c.Stage.Territory = Plugin.ClientState.TerritoryType;
            c.Stage.X = me.Value.Position.X;
            c.Stage.Y = me.Value.Position.Y;
            c.Stage.Z = me.Value.Position.Z;
            c.Stage.Rotation = me.Value.Rotation;
            this.Say("Scène posée à tes pieds, tournée comme ton personnage.", false);
        }

        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Place-toi au centre de la scène, face au public, puis clique.\nTous les placements sont mesurés à partir de ce point :\nreposer la scène ailleurs déplace toutes les marques d'un coup.");
        ImGui.SameLine();
        if (ImGui.Button(this.plugin.PlanOpen ? "Fermer le plan" : "Plan de scène")) this.plugin.TogglePlan();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("La scène vue du dessus : les marques, ton personnage et les membres du groupe.\nOn y déplace une marque en la glissant. Commande : /entrechat plan");
        ImGui.SameLine();
        ImGui.Checkbox("Dessiner les marques en jeu", ref this.Config.ShowMarks);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Coché : les marques sont dessinées sur le sol du jeu.\nDécoché : rien n'est dessiné en jeu, elles ne se voient que sur le plan de scène.");
        if (c.Stage.Set)
        {
            ImGui.SameLine();
            var ctrl = ImGui.GetIO().KeyCtrl;
            ImGui.BeginDisabled(!ctrl);
            if (ImGui.Button("Retirer la scène")) c.Stage.Set = false;
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Maintiens Ctrl. Les placements gardent leurs mesures : ils reviendront dès qu'une scène sera reposée.");
        }

        if (!this.Config.ShowMarks && c.Stage.Set && !this.plugin.PlanOpen)
        {
            ImGui.SameLine();
            ImGui.TextColored(Gold, "Rien en jeu : ouvre le plan de scène pour voir les marques.");
        }

        if (!c.Stage.Set) ImGui.TextColored(Soft, "Pas de scène : les marques de placement ne s'affichent pas encore.");
        else if (!GroundOverlay.StageHere(c)) ImGui.TextColored(Gold, "La scène a été posée dans une autre zone : les marques ne s'affichent pas ici. « Reposer la scène ici » les amène.");
        else if (me != null) ImGui.TextColored(Green, $"Scène posée, à {Vector3.Distance(me.Value.Position, c.Stage.ToWorld(0, 0, 0)):0.#} m de toi. Ajoute une ligne « Placement » pour y poser des marques.");
    }

    /// <summary>Éditeur d'un repère de mod : le mod, un de ses groupes d'options, et les choix voulus.</summary>
    private void DrawModEditor(Cue cue)
    {
        var penumbra = Plugin.Penumbra;
        if (!penumbra.Available)
        {
            ImGui.TextColored(Gold, "Penumbra ne répond pas : il doit être installé et activé pour régler ce repère.");
            if (cue.Text.Length > 0) ImGui.TextColored(Soft, Player.LineFor(new Track { Kind = TrackKind.Mod }, cue));
            return;
        }

        // Le mod : une liste de ses mods Penumbra, avec une recherche.
        var mods = penumbra.Mods();
        var shown = cue.Text.Length == 0 ? "Choisir un mod…" : cue.ModName.Length > 0 ? cue.ModName : cue.Text;
        ImGui.SetNextItemWidth(320);
        if (ImGui.BeginCombo("Mod", shown, ImGuiComboFlags.HeightLarge))
        {
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##modfilter", "Chercher…", ref this.modFilter, 60);
            foreach (var (directory, name) in mods)
            {
                if (this.modFilter.Length > 0 && !name.Contains(this.modFilter, StringComparison.CurrentCultureIgnoreCase)) continue;
                if (!ImGui.Selectable($"{name}##{directory}", directory == cue.Text)) continue;
                cue.Text = directory;
                cue.ModName = name;
                cue.Group = "";
                cue.Options.Clear();
            }

            ImGui.EndCombo();
        }

        ImGui.SameLine();
        if (ImGui.SmallButton("Relire")) penumbra.Mods(true);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Relit la liste des mods et leurs options dans Penumbra, après une installation ou une modification.");
        if (cue.Text.Length == 0) return;

        var groups = penumbra.Groups(cue.Text, cue.ModName);
        if (groups == null)
        {
            ImGui.TextColored(Red, "Ce mod n'est pas installé dans ton Penumbra : le repère sera ignoré chez toi.");
            if (cue.Group.Length > 0) ImGui.TextColored(Soft, $"Réglé pour : {cue.Group} : {(cue.Options.Count == 0 ? "rien de coché" : string.Join(", ", cue.Options))}");
            return;
        }

        if (groups.Count == 0)
        {
            ImGui.TextColored(Gold, "Ce mod n'a aucune option à régler.");
            return;
        }

        // Le groupe d'options : celui qui porte la case ou le menu à changer.
        ImGui.SetNextItemWidth(320);
        if (ImGui.BeginCombo("Groupe d'options", cue.Group.Length > 0 ? cue.Group : "Choisir…"))
        {
            foreach (var (name, (options, type)) in groups)
            {
                if (!ImGui.Selectable($"{name}   ({(type == Penumbra.Api.Enums.GroupType.Single ? "un choix" : "cases")})", name == cue.Group)) continue;
                cue.Group = name;
                cue.Options.Clear();
                if (type == Penumbra.Api.Enums.GroupType.Single && options.Length > 0) cue.Options.Add(options[0]);
            }

            ImGui.EndCombo();
        }

        if (cue.Group.Length == 0) return;
        if (!groups.TryGetValue(cue.Group, out var chosen))
        {
            ImGui.TextColored(Red, $"Le groupe « {cue.Group} » n'existe pas dans ta version de ce mod.");
            return;
        }

        if (chosen.Type == Penumbra.Api.Enums.GroupType.Single)
        {
            // Menu déroulant : un seul choix.
            ImGui.SetNextItemWidth(320);
            if (ImGui.BeginCombo("Choix", cue.Options.Count > 0 ? cue.Options[0] : "Choisir…"))
            {
                foreach (var option in chosen.Options)
                {
                    if (!ImGui.Selectable(option, cue.Options.Count > 0 && cue.Options[0] == option)) continue;
                    cue.Options.Clear();
                    cue.Options.Add(option);
                }

                ImGui.EndCombo();
            }
        }
        else
        {
            // Cases à cocher : l'état voulu de chaque case du groupe à ce moment.
            ImGui.TextColored(Soft, "Coche ce qui doit être actif à ce moment :");
            for (var i = 0; i < chosen.Options.Length; i++)
            {
                var option = chosen.Options[i];
                var on = cue.Options.Contains(option);
                if (i % 3 != 0) ImGui.SameLine();
                if (!ImGui.Checkbox($"{option}##mo{i}", ref on)) continue;
                if (on) cue.Options.Add(option);
                else cue.Options.Remove(option);
            }
        }

        // Ce que le mod touche : le personnage, ou seulement la mascotte, pour ne pas tout redessiner.
        ImGui.SetNextItemWidth(320);
        ImGui.Combo("Redessiner", ref cue.Redraw, RedrawNames, RedrawNames.Length);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Pour que le changement se voie, ce que le mod touche doit être redessiné.\nMa mascotte seule : ton personnage ne clignote pas et garde son emote.\nRien : le changement se verra au prochain redessin.");
        if (cue.Redraw is 1 or 2 && PenumbraLink.MinionIndex() < 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(Gold, "Aucune mascotte sortie pour l'instant.");
        }

        ImGui.Checkbox("Garder cet état à la fin", ref this.Config.KeepMods);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Décoché : à la fin de la chorégraphie, tes mods reviennent comme avant.\nCoché : ils restent dans l'état donné par le dernier repère.\n« Stop » les remet toujours comme avant. Ta configuration Penumbra n'est jamais modifiée.");
        if (penumbra.HasChanges)
        {
            ImGui.SameLine();
            if (ImGui.Button("Remettre mes mods comme avant")) penumbra.Restore();
        }
    }

    /// <summary>Éditeur d'un placement : son nom, sa position mesurée depuis la scène, et son préavis.</summary>
    private void DrawPlaceEditor(Choreography c, Cue cue)
    {
        ImGui.SetNextItemWidth(260);
        ImGui.InputTextWithHint("Nom (facultatif)", "Centre, côté jardin, ligne du fond…", ref cue.Text, 40);
        var me = GroundOverlay.Me();
        var here = GroundOverlay.StageHere(c);
        ImGui.SameLine();
        ImGui.BeginDisabled(!here || me == null);
        if (ImGui.Button("Prendre ma position") && me != null)
        {
            (cue.X, cue.Y, cue.Z) = c.Stage.ToStage(me.Value.Position);
        }

        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(here ? "Va te placer là où tu dois être à ce moment, puis clique : la marque se pose à tes pieds." : "Pose d'abord la scène, dans l'onglet « Scène ».");

        ImGui.SetNextItemWidth(110);
        ImGui.InputFloat("À droite (m)", ref cue.X, 0.5f, 2f, "%.1f");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Mesuré depuis le centre de la scène, en regardant le public. Négatif : à gauche.");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(110);
        ImGui.InputFloat("Vers l'avant (m)", ref cue.Z, 0.5f, 2f, "%.1f");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Vers le public. Négatif : vers le fond de scène.");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(110);
        ImGui.InputFloat("Hauteur (m)", ref cue.Y, 0.1f, 1f, "%.1f");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Pour une estrade ou des marches. 0 : au niveau de la scène.");
        ImGui.SetNextItemWidth(110);
        if (ImGui.InputFloat("Préavis (s)", ref cue.Lead, 1f, 5f, "%.0f")) cue.Lead = Math.Clamp(cue.Lead, 0, 600);
        ImGui.SameLine();
        ImGui.TextColored(Soft, $"La marque apparaît {(cue.Lead > 0 ? cue.Lead : GroundOverlay.DefaultLead):0.#} s avant, reliée à la précédente, et se remplit jusqu'au moment voulu.");
        if (!c.Stage.Set) ImGui.TextColored(Gold, "Aucune scène posée : onglet « Scène », puis « Poser la scène ici ».");
    }

    /// <summary>Onglet « Chorégraphie » : son nom, sa durée, et ce qu'on fait d'elle (nouvelle, copie, partage, suppression).</summary>
    private bool DrawFileTab(Choreography c)
    {
        var list = this.Config.Choreographies;
        if (ImGui.Button("Nouvelle"))
        {
            this.NewChoreography(c.Folder);
            return true;
        }

        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Crée tout de suite une chorégraphie vide, avec trois lignes.");
        ImGui.SameLine();
        if (ImGui.Button("Dupliquer"))
        {
            this.Duplicate(c);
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
            this.Remove(c);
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

        return false;
    }

    /// <summary>Liste rapide : les chorégraphies groupées par dossier, avec une recherche, et les flèches précédente / suivante du dossier.</summary>
    private bool DrawQuickPicker(Choreography c)
    {
        var config = this.Config;
        var list = config.Choreographies;
        Choreography? pick = null;
        var previous = Library.Neighbour(config, c, -1);
        var next = Library.Neighbour(config, c, 1);
        ImGui.BeginDisabled(previous == null);
        if (ImGui.ArrowButton("##precedente", ImGuiDir.Left)) pick = previous;
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(previous == null ? "Première du dossier." : $"Précédente du dossier : {previous.Name}");
        ImGui.SameLine(0, 2);
        ImGui.SetNextItemWidth(230);
        var preview = c.Folder.Length > 0 ? $"{c.Folder} / {c.Name}" : c.Name;
        if (ImGui.BeginCombo("##choreo", preview, ImGuiComboFlags.HeightLarge))
        {
            if (ImGui.IsWindowAppearing())
            {
                this.pickerSearch = "";
                ImGui.SetKeyboardFocusHere();
            }

            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##chercher", "Rechercher…", ref this.pickerSearch, 60);
            var filter = this.pickerSearch.Trim();
            var folders = new List<string> { "" };
            folders.AddRange(config.Folders);
            foreach (var folder in folders)
            {
                var items = list.Where(x => x.Folder == folder && (filter.Length == 0 || x.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase))).ToList();
                if (items.Count == 0) continue;
                if (config.Folders.Count > 0) ImGui.TextColored(Gold, Library.Label(folder));
                foreach (var x in items)
                {
                    var label = folder.Length > 0 ? $"{items.IndexOf(x) + 1}. " : "";
                    if (filter.Length > 0 && folder.Length > 0) label = $"{Library.NumberOf(config, x)}. ";
                    if (ImGui.Selectable($"  {label}{(x.Name.Length > 0 ? x.Name : "(sans nom)")}##c{list.IndexOf(x)}", ReferenceEquals(x, c))) pick = x;
                }
            }

            ImGui.EndCombo();
        }

        ImGui.SameLine(0, 2);
        ImGui.BeginDisabled(next == null);
        if (ImGui.ArrowButton("##suivante", ImGuiDir.Right)) pick = next;
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(next == null ? "Dernière du dossier." : $"Suivante du dossier : {next.Name}");
        if (pick == null || ReferenceEquals(pick, c)) return false;
        this.Activate(pick);
        return true;
    }

    // ---------------------------------------------------------------- actions partagées avec la bibliothèque

    /// <summary>Ouvre une chorégraphie dans la frise.</summary>
    internal void Activate(Choreography c)
    {
        var i = this.Config.Choreographies.IndexOf(c);
        if (i < 0 || i == this.Config.Active) return;
        this.Player.Stop();
        this.Config.Active = i;
        this.ClearSelection();
        this.Say("", false);
    }

    /// <summary>Crée une chorégraphie vide dans un dossier, à la suite des autres, et l'ouvre.</summary>
    internal void NewChoreography(string folder)
    {
        var created = new Choreography
        {
            Tracks =
            [
                new Track { Name = "Paroles", Kind = TrackKind.Text },
                new Track { Name = "Emotes", Kind = TrackKind.Emote },
                new Track { Name = "Rappels", Kind = TrackKind.Echo },
            ],
        };
        this.Config.Choreographies.Add(created);
        Library.MoveTo(this.Config, created, folder);
        this.Activate(created);
    }

    /// <summary>Ajoute une chorégraphie toute faite (celle de l'assistant) dans un dossier, et l'ouvre.</summary>
    internal void Add(Choreography created, string folder)
    {
        this.Config.Choreographies.Add(created);
        Library.MoveTo(this.Config, created, folder);
        this.Activate(created);
        this.Say("Chorégraphie créée. Double-clique sur une ligne pour poser un repère, puis « Lancer » pour l'essayer.", false);
    }

    /// <summary>Copie une chorégraphie juste après l'original, dans le même dossier, et ouvre la copie.</summary>
    internal void Duplicate(Choreography c)
    {
        var list = this.Config.Choreographies;
        var copy = c.Clone();
        copy.Name += " (copie)";
        Library.Keep(this.Config, () => list.Insert(list.IndexOf(c) + 1, copy));
        this.Activate(copy);
    }

    internal void Remove(Choreography c)
    {
        var list = this.Config.Choreographies;
        if (!list.Contains(c)) return;
        if (ReferenceEquals(c, this.Config.ActiveChoreography))
        {
            this.Player.Stop();
            this.ClearSelection();
            var at = list.IndexOf(c);
            list.Remove(c);
            this.Config.Active = Math.Clamp(at - 1, 0, Math.Max(0, list.Count - 1));
        }
        else
        {
            Library.Keep(this.Config, () => list.Remove(c));
        }
    }

    /// <summary>Importe le code ou le lien du presse-papiers. Renvoie vrai si une chorégraphie a été ajoutée.</summary>
    internal bool ImportClipboard()
    {
        // Un code, un lien, ou plusieurs codes à la suite (un par ligne, comme dans un fichier).
        var text = ImGui.GetClipboardText() ?? "";
        var found = ShareCode.DecodeFile(text, out var errors);
        if (found.Count == 0)
        {
            ShareCode.TryDecode(text, out _, out var error);
            this.Say(error, true);
            return false;
        }

        this.Config.Choreographies.AddRange(found);
        Library.Sync(this.Config);
        this.Activate(found[0]);
        var first = found[0];
        if (found.Count > 1) this.Say($"{found.Count} chorégraphies importées{(errors > 0 ? $", {errors} ligne(s) illisible(s)" : "")}.", errors > 0);
        else this.Say(first.Folder.Length > 0 ? $"« {first.Name} » importée dans le dossier « {first.Folder} »." : $"« {first.Name} » importée.", false);
        return true;
    }

    internal void ImportFile() =>
        this.plugin.FileDialogs.OpenFileDialog("Importer un fichier de chorégraphies", "Chorégraphie EntreChat{.chor,.txt}", this.ReadFile);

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

        if (ImGui.Selectable("Exporter au choix…")) this.plugin.AskExport();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Ouvre la bibliothèque pour cocher ce que tu exportes : des dossiers entiers, certains titres, ou tout.");

        ImGui.Separator();
        ImGui.TextColored(Soft, "Recevoir");
        if (ImGui.Selectable("Importer le code ou le lien copié"))
        {
            changed = this.ImportClipboard();
        }

        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Lit le code CHOR1:… ou le lien de l'atelier qui se trouve dans le presse-papiers.");
        if (ImGui.Selectable("Importer un fichier…"))
            this.ImportFile();

        ImGui.EndPopup();
        return changed;
    }

    internal void WriteFile(bool ok, string path, Choreography[] items)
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

            this.Config.Choreographies.AddRange(found);
            Library.Sync(this.Config);
            this.Activate(found[0]);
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
        ImGui.TextColored(player.Playing && !player.Paused ? Green : Soft, $"{FormatTime(player.Position)} / {FormatTime(c.Duration)}");
        ImGui.SameLine();
        if (player.Playing && player.CountdownLeft > 0) ImGui.TextColored(Gold, $"Décompte : {Math.Ceiling(player.CountdownLeft):0}");
        else ImGui.TextUnformatted(" ");

        ImGui.SameLine(390);
        ImGui.Checkbox("Répétition", ref this.Config.Rehearsal);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Coché : rien n'est envoyé. Les textes et les emotes s'affichent chez toi seulement,\npour vérifier le minutage. Décoché : tout part réellement dans le jeu.");
        ImGui.SameLine();
        if (this.Config.Rehearsal) ImGui.TextColored(Soft, "rien n'est envoyé aux autres");
        else ImGui.TextColored(Red, "EN DIRECT : textes et emotes partent dans le jeu");

        ImGui.SameLine();
        ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX() + 12, ImGui.GetContentRegionMax().X - 120 - ImGui.GetStyle().ItemInnerSpacing.X - ImGui.CalcTextSize("Zoom").X));
        ImGui.SetNextItemWidth(120);
        ImGui.SliderFloat("Zoom", ref this.Config.Zoom, 2, 60, "%.0f px/s");
    }

    /// <summary>
    /// Concert : le dossier de la chorégraphie. Le meneur lance une chanson par son numéro, et elle démarre chez tous ceux qui écoutent ce concert.
    /// </summary>
    private void DrawConcert(Choreography c)
    {
        var player = this.Player;
        var concert = c.Folder;
        if (concert.Length == 0)
        {
            ImGui.TextColored(Soft, "Concert : aucun. Range cette chorégraphie dans un dossier de la bibliothèque pour la lancer à plusieurs.");
            if (player.Armed)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton($"Ne plus écouter « {player.Concert} »")) player.Listen("");
            }

            return;
        }

        var number = Library.NumberOf(this.Config, c);
        var listening = player.Concert == concert;
        ImGui.TextColored(Gold, $"Concert « {concert} » · chanson n° {number}");
        ImGui.SameLine();
        if (ImGui.Button(listening ? "Ne plus écouter" : "Écouter le concert")) player.Listen(listening ? "" : concert);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"À l'écoute, tu suis les signaux de ce concert lus dans le canal Groupe :\n« {Signal.Start(concert, number)} » lance la chanson n° {number}, « {Signal.Pause(concert)} », « {Signal.Resume(concert)} » et « {Signal.Stop(concert)} » font le reste.\n"
                             + "Le numéro est la place de la chanson dans le dossier : tout le groupe doit avoir le même dossier, dans le même ordre.\n"
                             + "L'écoute continue d'une chanson à l'autre, jusqu'à ce que tu l'arrêtes."
                             + (player.Armed && !listening ? $"\nTu écoutes en ce moment « {player.Concert} »." : ""));

        ImGui.SameLine();
        var start = Signal.Start(concert, number, player.Playing ? 0 : player.Position);
        ImGui.BeginDisabled(c.NeedsRole);
        if (ImGui.Button("Lancer pour tous")) player.SendSignal(concert, start);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip($"Pour le meneur : écrit « {start} » dans le canal Groupe.\nLa chanson démarre, après le décompte, chez tous ceux qui écoutent ce concert, toi compris."
                             + "\nSi ta tête de lecture est placée plus loin, tout le monde repart de cet endroit.");
        ImGui.SameLine();
        if (player.Playing && player.Paused)
        {
            if (ImGui.Button("Reprise pour tous")) player.SendSignal(concert, Signal.Resume(concert));
        }
        else
        {
            ImGui.BeginDisabled(!player.Playing);
            if (ImGui.Button("Pause pour tous")) player.SendSignal(concert, Signal.Pause(concert));
            ImGui.EndDisabled();
        }

        ImGui.SameLine();
        if (ImGui.Button("Stop pour tous")) player.SendSignal(concert, Signal.Stop(concert));

        // Deuxième ligne : la vérification et le canal, pour ne pas déborder d'une fenêtre étroite.
        if (ImGui.Button("Vérifier le concert")) player.SendSignal(concert, Signal.Check(concert, Library.Fingerprints(this.Config, concert)));
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Pour le meneur, avant de commencer : envoie au groupe l'empreinte de chaque chanson du concert.\n"
                             + "Chaque danseur à l'écoute répond tout seul en Groupe :\n"
                             + $"« {concert} : OK » s'il a les mêmes chansons dans le même ordre, sinon « PAS OK » avec ce qui cloche\n"
                             + "(chanson différente, manquante, en trop, ou rôle pas encore choisi).\n"
                             + "Qui ne répond pas n'écoute pas le concert.");
        ImGui.SameLine();
        ImGui.TextColored(Soft, "Les signaux passent par le canal Groupe.");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Signaux et réponses de vérification partent toujours en Groupe, et seuls ceux lus en Groupe comptent.\nIl faut donc être dans le même groupe. Ce sont de vrais messages, même en mode répétition.");
        if (listening) ImGui.TextColored(Green, $"À l'écoute : « {Signal.Mark}{concert} » suivi du numéro de la chanson la lance chez toi.");
        else if (player.Armed) ImGui.TextColored(Soft, $"Tu écoutes un autre concert : « {player.Concert} ».");
    }

    private void DrawSettingsPopup()
    {
        if (!ImGui.BeginPopup("reglages")) return;
        ImGui.TextColored(Soft, "Signaux de concert");
        ImGui.TextUnformatted("Le signal porte le nom du concert (le dossier) et le numéro de la chanson.");
        ImGui.TextUnformatted("Tout se passe sur la ligne « Concert », sous les boutons de lecture.");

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

    /// <summary>Onglet « Lecture » : le décompte, la reprise à un temps précis, la fenêtre de scène et les réglages.</summary>
    private void DrawPlayTab(Choreography c)
    {
        var player = this.Player;
        ImGui.SetNextItemWidth(80);
        if (ImGui.InputInt("Décompte (s)", ref this.Config.Countdown)) this.Config.Countdown = Math.Clamp(this.Config.Countdown, 0, 30);

        ImGui.SameLine();
        if (ImGui.Button("Réglages…")) ImGui.OpenPopup("reglages");
        this.DrawSettingsPopup();

        ImGui.SameLine();
        if (ImGui.Button(this.plugin.StageOpen ? "Fermer la scène" : "Fenêtre de scène")) this.plugin.ToggleStage();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Une petite fenêtre pour le spectacle : le temps, la section en cours et les prochains repères.\nElle sert aussi de prompteur. Commande : /entrechat scene");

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
            ImGui.SetTooltip("Place la tête de lecture à ce temps. Ensuite : « Reprendre d'ici » pour repartir seul,\nou « Lancer pour tous » (onglet Concert) pour que tout le groupe reparte de là.");
    }

    private void DrawSections(Choreography c)
    {
        var player = this.Player;
        // Tempo : une grille de temps sur la frise, sur laquelle les repères s'aimantent.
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
                if (t.Kind is TrackKind.Echo or TrackKind.Place && cue.Lead > 0)
                {
                    var lx = origin.X + (Math.Max(0, cue.Time - cue.Lead) * pps);
                    dl.AddRectFilled(new Vector2(lx, y + 12), new Vector2(x, y + RowHeight - 14), Col(color, 0.30f * dim));
                    dl.AddLine(new Vector2(lx, y + 6), new Vector2(lx, y + RowHeight - 8), Col(color, 0.7f * dim));
                }

                dl.AddRectFilled(new Vector2(x, y + 4), new Vector2(x + w, y + RowHeight - 6), Col(color, (cue.Length > 0 ? 0.55f : 1f) * dim), 3);
                dl.AddRectFilled(new Vector2(x, y + 4), new Vector2(x + 3, y + RowHeight - 6), Col(color, dim));
                if (this.selection.Contains(cue)) dl.AddRect(new Vector2(x - 1, y + 3), new Vector2(x + w + 1, y + RowHeight - 5), 0xFFFFFFFF, 3);
                else if (Player.TooLong(t, cue)) dl.AddRect(new Vector2(x - 1, y + 3), new Vector2(x + w + 1, y + RowHeight - 5), Col(Red), 3, ImDrawFlags.None, 2);

                var nextX = k + 1 < sorted.Count ? origin.X + ((sorted[k + 1].Time - (t.Kind is TrackKind.Echo or TrackKind.Place ? sorted[k + 1].Lead : 0)) * pps) : endX + 60;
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
            var lead = track.Kind is TrackKind.Echo or TrackKind.Place && hoverCue.Lead > 0 ? $"\nPréavis {hoverCue.Lead:0.#} s avant" : "";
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
        if (t.Kind == TrackKind.Mod)
            return cue.Text.Length == 0 ? "(vide)" : $"{(cue.ModName.Length > 0 ? cue.ModName : cue.Text)} · {(cue.Options.Count == 0 ? cue.Group : string.Join(", ", cue.Options))}";
        if (t.Kind == TrackKind.Place) return cue.Text.Length > 0 ? cue.Text.Replace('\n', ' ') : $"{cue.X:0.#} ; {cue.Z:0.#}";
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

            if (!this.Config.SimpleMode || t.Manual)
            {
                ImGui.SameLine();
                ImGui.Checkbox("Prompteur", ref t.Manual);
            }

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
            if (!this.Config.SimpleMode || t.Silent)
            {
                ImGui.SameLine();
                ImGui.Checkbox("Sans phrase dans le journal", ref t.Silent);
            }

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
                if (!t.Manual && (!this.Config.SimpleMode || cue.Target.Length > 0)) this.DrawTargetField(c, cue, "avant d'envoyer le texte. Dans le texte, <t> s'écrit alors comme son nom.");
                break;

            case TrackKind.Macro:
                this.DrawMacroPicker(t, cue);
                break;

            case TrackKind.Emote:
                this.DrawEmotePicker(c, cue);
                break;

            case TrackKind.Place:
                this.DrawPlaceEditor(c, cue);
                break;

            case TrackKind.Mod:
                this.DrawModEditor(cue);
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
        if (t.Kind != TrackKind.Place)
        {
            if (ImGui.Button("Essayer maintenant")) this.Player.Test(t, cue);
            ImGui.SameLine();
        }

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
        if (!this.Config.SimpleMode && ImGui.Button("Sélectionner la suite")) this.SelectWhere(c, q => q.Time >= cue.Time);
        if (!this.Config.SimpleMode && ImGui.IsItemHovered()) ImGui.SetTooltip("Sélectionne ce repère et tous ceux qui viennent après, sur toutes les lignes :\npratique pour tout décaler après un changement.");

        ImGui.SameLine();
        if (line.Length == 0) ImGui.TextColored(Red, t.Kind == TrackKind.Text && cue.Text.Trim().Length > 0 ? "Une commande libre doit commencer par /" : "Repère vide : il sera ignoré.");
        else if (t.Kind == TrackKind.Mod) ImGui.TextColored(Soft, this.Config.Rehearsal ? "Répétition : le mod ne changera pas, une ligne s'affichera dans le chat." : "Changera ce mod sur ton personnage, le temps de la chorégraphie.");
        else if (t.Kind == TrackKind.Place) ImGui.TextColored(Soft, "Marque au sol, visible par toi seul. Rien n'est envoyé.");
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

    /// <summary>Texte de recherche : minuscules, sans accents, sans la barre du début.</summary>
    private static string Plain(string text)
    {
        var chars = text.Trim().ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD)
            .Where(ch => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark);
        return new string(chars.ToArray()).TrimStart('/').Trim();
    }

    /// <summary>
    /// Les emotes qui répondent à ce qui est tapé : toutes si le champ est vide, une seule si la commande est écrite en entier,
    /// sinon celles qui commencent par le texte, puis celles qui le contiennent. Même règle que l'atelier web.
    /// </summary>
    private List<EmoteInfo> EmoteMatches(string text)
    {
        if (text == this.emoteQuery && this.emoteHits != null) return this.emoteHits;
        this.emoteQuery = text;
        this.emoteFuzzy = false;
        var emotes = this.plugin.Emotes;
        this.emoteKeys ??= emotes.Select(e => (Plain(e.Command), Plain(e.Alias), Plain(e.Name))).ToList();
        var keys = this.emoteKeys;
        var k = Plain(text);
        if (k.EndsWith(" motion", StringComparison.Ordinal)) k = k[..^7].Trim();
        if (k.Length == 0) return this.emoteHits = emotes.ToList();
        var all = Enumerable.Range(0, Math.Min(emotes.Count, keys.Count)).ToList();
        var exact = all.Where(i => keys[i].Item1 == k || (keys[i].Item2.Length > 0 && keys[i].Item2 == k)).ToList();
        if (exact.Count > 0) return this.emoteHits = exact.Select(i => emotes[i]).ToList();
        var starts = all.Where(i => keys[i].Item1.StartsWith(k, StringComparison.Ordinal) || keys[i].Item2.StartsWith(k, StringComparison.Ordinal) || keys[i].Item3.StartsWith(k, StringComparison.Ordinal)).ToList();
        var contains = all.Where(i => !starts.Contains(i) && (keys[i].Item1.Contains(k, StringComparison.Ordinal) || keys[i].Item2.Contains(k, StringComparison.Ordinal) || keys[i].Item3.Contains(k, StringComparison.Ordinal)));
        var found = starts.Concat(contains).Select(i => emotes[i]).ToList();
        this.emoteFuzzy = false;
        if (found.Count > 0 || k.Length < 4) return this.emoteHits = found;
        this.emoteFuzzy = true;

        // Rien ne correspond : sans doute une faute de frappe. On propose les commandes les plus proches.
        var limit = Math.Max(2, k.Length / 3);
        return this.emoteHits = all
            .Select(i => (i, d: Math.Min(Distance(k, keys[i].Item1), keys[i].Item2.Length > 0 ? Distance(k, keys[i].Item2) : int.MaxValue)))
            .Where(x => x.d <= limit).OrderBy(x => x.d).Take(6).Select(x => emotes[x.i]).ToList();
    }

    /// <summary>Nombre de lettres à changer, ajouter ou retirer pour passer d'un mot à l'autre.</summary>
    private static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var previous = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var keep = row[j];
                row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), previous + (a[i - 1] == b[j - 1] ? 0 : 1));
                previous = keep;
            }
        }

        return row[b.Length];
    }

    /// <summary>Met cette emote dans le repère. La durée de l'animation, lue dans le jeu, donne sa largeur au bloc.</summary>
    private void ApplyEmote(Choreography c, Cue cue, EmoteInfo e)
    {
        cue.Text = e.Command;
        var found = this.plugin.EmoteDuration(e);
        if (found > 0) cue.Length = Math.Min(found, c.Duration);
    }

    private void DrawEmotePicker(Choreography c, Cue cue)
    {
        // Un seul champ : on tape la commande ou le nom, et la liste dessous se resserre à chaque lettre.
        ImGui.SetNextItemWidth(260);
        var enter = ImGui.InputTextWithHint("Commande", "/dance", ref cue.Text, 60, ImGuiInputTextFlags.EnterReturnsTrue);
        var active = ImGui.IsItemActive();
        var edited = ImGui.IsItemEdited();
        var below = new Vector2(ImGui.GetItemRectMin().X, ImGui.GetItemRectMax().Y + 2);
        if (ImGui.IsItemHovered() && !active) ImGui.SetTooltip("Tape les premières lettres de la commande ou du nom de l'emote :\nla liste se resserre à chaque lettre. Flèches et Entrée pour choisir.");
        var hits = this.EmoteMatches(cue.Text);
        if (ImGui.IsItemActivated() || edited || this.emoteCue != cue)
        {
            this.emoteIndex = 0;
            this.emoteOpen = ImGui.IsItemActivated() || edited;
            this.emoteCue = cue;
        }

        var moved = false;
        if (active && this.emoteOpen && hits.Count > 0)
        {
            if (ImGui.IsKeyPressed(ImGuiKey.DownArrow)) { this.emoteIndex = (this.emoteIndex + 1) % hits.Count; moved = true; }
            if (ImGui.IsKeyPressed(ImGuiKey.UpArrow)) { this.emoteIndex = (this.emoteIndex + hits.Count - 1) % hits.Count; moved = true; }
        }

        this.emoteIndex = Math.Clamp(this.emoteIndex, 0, Math.Max(0, hits.Count - 1));
        EmoteInfo? picked = enter && this.emoteOpen && hits.Count > 0 ? hits[this.emoteIndex] : null;
        if (enter || ImGui.IsKeyPressed(ImGuiKey.Escape)) this.emoteOpen = false;
        if (picked != null) this.ApplyEmote(c, cue, picked);

        var current = this.plugin.FindEmote(cue.Text);
        if (current != null)
        {
            var d = this.plugin.EmoteDuration(current);
            if (d > 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(Soft, current.Loop ? $"{current.Name} · en boucle, un cycle : {d:0.#} s" : $"{current.Name} · animation : {d:0.#} s");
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

        if (current == null && cue.Text.Trim().Length > 0 && (!active || this.emoteFuzzy))
        {
            ImGui.SameLine();
            ImGui.TextColored(Gold, this.emoteFuzzy && this.emoteOpen && hits.Count > 0 ? "Emote inconnue du jeu : voulais-tu dire une de celles-ci ?" : "Emote inconnue du jeu : choisis-la dans la liste.");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Cette commande ne correspond à aucune emote du jeu : elle ne jouera probablement rien.\nEfface quelques lettres pour rouvrir la liste et choisis l'emote voulue.");
        }

        // La liste est dessinée dans la fenêtre elle-même, sous le champ : une fenêtre à part pouvait passer
        // derrière la frise et devenir impossible à cliquer.
        if (this.emoteOpen && hits.Count > 0)
        {
            var line = ImGui.GetTextLineHeightWithSpacing();
            var height = (Math.Min(hits.Count, 8) * line) + (ImGui.GetStyle().WindowPadding.Y * 2);
            var hoveredList = false;
            if (ImGui.BeginChild("emotes", new Vector2(Math.Min(460, ImGui.GetContentRegionAvail().X), height), true))
            {
                hoveredList = ImGui.IsWindowHovered();

                // Les durées sont lues dans les données du jeu : on ne les charge que pour une liste déjà resserrée.
                var showLength = hits.Count <= 40;
                for (var i = 0; i < hits.Count; i++)
                {
                    var e = hits[i];
                    var length = showLength ? this.plugin.EmoteDuration(e) : Math.Max(0, e.Duration);
                    var label = length > 0 ? $"{e.Command}   {e.Name}   {length:0.#} s{(e.Loop ? " · boucle" : "")}" : $"{e.Command}   {e.Name}";
                    if (ImGui.Selectable($"{label}##e{i}", i == this.emoteIndex))
                    {
                        this.ApplyEmote(c, cue, e);
                        this.emoteOpen = false;
                    }

                    if (i == this.emoteIndex && moved) ImGui.SetScrollHereY();
                }
            }

            ImGui.EndChild();

            // Un clic ailleurs referme la liste.
            if (!active && !hoveredList && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) this.emoteOpen = false;
        }

        if (!this.Config.SimpleMode || cue.Target.Length > 0) this.DrawTargetField(c, cue, "avant de lancer l'emote, pour qu'elle lui soit adressée.");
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

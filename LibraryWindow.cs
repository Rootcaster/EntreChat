using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace EntreChat;

/// <summary>
/// Bibliothèque : toutes les chorégraphies, rangées dans des dossiers (un album, un spectacle, une soirée…).
/// Clic pour ouvrir, clic droit pour ranger, glisser pour changer de dossier ou d'ordre.
/// </summary>
public sealed class LibraryWindow : Window
{
    private const string DragType = "ENTRECHAT_CHOR";

    private static readonly Vector4 Green = new(0.45f, 0.85f, 0.55f, 1f);
    private static readonly Vector4 Gold = new(0.90f, 0.72f, 0.35f, 1f);
    private static readonly Vector4 Soft = new(0.62f, 0.67f, 0.73f, 1f);

    private readonly Plugin plugin;
    private string search = "";
    private string newFolder = "";
    private string folderName = "";
    private string moveFolder = "";
    private Choreography? dragged;

    /// <summary>Ce qui est coché dans la fenêtre « Exporter ».</summary>
    private readonly HashSet<Choreography> picks = [];
    private bool openExport;

    /// <summary>Changement à appliquer une fois la liste dessinée : on ne modifie pas une liste pendant qu'on la parcourt.</summary>
    private Action? todo;

    public LibraryWindow(Plugin plugin)
        : base("EntreChat · bibliothèque###EntreChatLibrary")
    {
        this.plugin = plugin;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(340, 260),
            MaximumSize = new Vector2(1200, 2000),
        };
        this.Size = new Vector2(440, 560);
        this.SizeCondition = ImGuiCond.FirstUseEver;
    }

    private Configuration Config => this.plugin.Config;

    /// <summary>Ouvre le choix de ce qu'on exporte : rien n'est coché au départ.</summary>
    public void AskExport()
    {
        this.picks.Clear();
        this.openExport = true;
        this.IsOpen = true;
        this.Config.LibraryOpen = true;
    }

    public override void OnClose()
    {
        this.Config.LibraryOpen = false;
        this.Config.Save();
    }

    public override void Draw()
    {
        var config = this.Config;
        var list = config.Choreographies;
        Library.Sync(config);
        var active = config.ActiveChoreography;
        this.todo = null;

        ImGui.SetNextItemWidth(170);
        ImGui.InputTextWithHint("##recherche", "Rechercher…", ref this.search, 60);
        ImGui.SameLine();
        if (ImGui.Button("+ Chorégraphie")) this.todo = () => this.plugin.Main.NewChoreography(active.Folder);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip($"Crée une chorégraphie dans « {Library.Label(active.Folder)} », le dossier de celle qui est ouverte.");
        ImGui.SameLine();
        if (ImGui.Button("+ Dossier"))
        {
            this.newFolder = "";
            ImGui.OpenPopup("nouveaudossier");
        }

        ImGui.SameLine();
        if (ImGui.Button("Importer…")) ImGui.OpenPopup("importer");
        ImGui.SameLine();
        if (ImGui.Button("Exporter…")) this.AskExport();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Choisis ce que tu exportes : des dossiers entiers, ou seulement certains titres.");
        this.DrawPopups();
        ImGui.Separator();

        var filter = this.search.Trim();
        var footer = ImGui.GetTextLineHeightWithSpacing() * 2.4f;
        if (ImGui.BeginChild("liste", new Vector2(0, -footer)))
        {
            var folders = new List<string> { "" };
            folders.AddRange(config.Folders);
            var shown = 0;
            for (var f = 0; f < folders.Count; f++)
            {
                var folder = folders[f];
                var all = list.Where(c => c.Folder == folder).ToList();
                var items = filter.Length == 0 ? all : all.Where(c => c.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)).ToList();
                if (filter.Length > 0 && items.Count == 0 && !folder.Contains(filter, StringComparison.CurrentCultureIgnoreCase)) continue;
                if (filter.Length > 0 && items.Count == 0) items = all;

                // « Sans dossier » ne s'affiche vide que s'il n'y a encore aucun dossier.
                if (folder.Length == 0 && all.Count == 0 && config.Folders.Count > 0 && this.dragged == null) continue;
                shown += items.Count;
                if (filter.Length > 0) ImGui.SetNextItemOpen(true);
                var total = all.Sum(c => c.Duration);
                var heard = folder.Length > 0 && config.ListenConcert == folder ? "  · à l'écoute" : "";
                var open = ImGui.CollapsingHeader($"{Library.Label(folder)}   ({all.Count} · {Clock(total)}){heard}###dossier{f}", ImGuiTreeNodeFlags.DefaultOpen);
                this.DropOn(folder, null);
                this.DrawFolderMenu(folder, f, all);
                if (!open) continue;

                ImGui.Indent(10);
                if (items.Count == 0) ImGui.TextColored(Soft, "Vide. Glisse une chorégraphie ici, ou clic droit sur le dossier.");
                foreach (var c in items) this.DrawEntry(c, ReferenceEquals(c, active));
                ImGui.Unindent(10);
                ImGui.Spacing();
            }

            if (filter.Length > 0 && shown == 0) ImGui.TextColored(Soft, $"Rien ne correspond à « {filter} ».");
        }

        ImGui.EndChild();
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left) && this.todo == null) this.dragged = null;

        ImGui.TextColored(Soft, $"{list.Count} chorégraphie(s) · {config.Folders.Count} dossier(s)");
        ImGui.TextColored(Soft, "Clic : ouvrir · clic droit : ranger, renommer, exporter · glisser : déplacer");

        if (this.todo == null) return;
        this.todo();
        this.todo = null;
        Library.Sync(config);
        config.Save();
    }

    private static string Clock(double seconds)
    {
        var total = (int)Math.Round(Math.Max(0, seconds));
        return $"{total / 60}:{total % 60:00}";
    }

    private void DrawEntry(Choreography c, bool active)
    {
        var id = this.Config.Choreographies.IndexOf(c);
        var name = c.Name.Length > 0 ? c.Name : "(sans nom)";
        var info = c.Roles.Count > 0 ? $"{c.Roles.Count} rôles · {Clock(c.Duration)}" : Clock(c.Duration);
        var right = ImGui.GetContentRegionMax().X - ImGui.CalcTextSize(info).X - 4;

        if (active) ImGui.PushStyleColor(ImGuiCol.Text, Green);
        // Dans un dossier, le numéro est celui de la chanson dans le concert : c'est lui que le signal appelle.
        var number = c.Folder.Length > 0 ? $"{Library.NumberOf(this.Config, c)}. " : "";
        var clicked = ImGui.Selectable($"{(active ? "> " : "")}{number}{name}###entree{id}", active);
        if (active) ImGui.PopStyleColor();
        if (clicked && !active) this.todo = () => this.plugin.Main.Activate(c);
        if (ImGui.IsItemHovered() && this.dragged == null)
        {
            var cues = c.Tracks.Sum(t => t.Cues.Count);
            ImGui.SetTooltip($"{name}\n{Clock(c.Duration)} · {c.Tracks.Count} ligne(s) · {cues} repère(s)"
                             + (c.Roles.Count > 0 ? $"\nRôles : {string.Join(", ", Enumerable.Range(1, c.Roles.Count).Select(c.RoleName))}" : "")
                             + (c.Markers.Count > 0 ? $"\nSections : {string.Join(", ", c.Markers.Select(m => m.Name))}" : ""));
        }

        if (ImGui.BeginDragDropSource())
        {
            this.dragged = c;
            ImGui.SetDragDropPayload(DragType, ReadOnlySpan<byte>.Empty);
            ImGui.TextUnformatted(name);
            ImGui.EndDragDropSource();
        }

        // Lâcher sur une chorégraphie : on se range dans son dossier, juste devant elle.
        this.DropOn(c.Folder, c);
        this.DrawEntryMenu(c, id);

        ImGui.SameLine(right);
        ImGui.TextColored(Soft, info);
    }

    private void DropOn(string folder, Choreography? before)
    {
        if (!ImGui.BeginDragDropTarget()) return;
        var payload = ImGui.AcceptDragDropPayload(DragType);
        var moved = this.dragged;
        if (!payload.IsNull && moved != null && !ReferenceEquals(moved, before))
            this.todo = () => Library.MoveTo(this.Config, moved, folder, before);
        ImGui.EndDragDropTarget();
    }

    private void DrawEntryMenu(Choreography c, int id)
    {
        if (!ImGui.BeginPopupContextItem($"menuentree{id}")) return;
        var config = this.Config;
        ImGui.TextColored(Soft, "Nom");
        ImGui.SetNextItemWidth(240);
        ImGui.InputTextWithHint("##nom", "Nom de la chorégraphie", ref c.Name, 80);
        ImGui.Separator();
        if (ImGui.MenuItem("Ouvrir")) this.todo = () => this.plugin.Main.Activate(c);
        if (ImGui.MenuItem("Dupliquer")) this.todo = () => this.plugin.Main.Duplicate(c);
        if (ImGui.BeginMenu("Ranger dans"))
        {
            if (ImGui.MenuItem(Library.Label(""), "", c.Folder.Length == 0)) this.todo = () => Library.MoveTo(config, c, "");
            foreach (var folder in config.Folders)
            {
                if (ImGui.MenuItem(folder, "", c.Folder == folder)) this.todo = () => Library.MoveTo(config, c, folder);
            }

            ImGui.Separator();
            ImGui.SetNextItemWidth(180);
            if (ImGui.InputTextWithHint("##nouveau", "Nouveau dossier, puis Entrée", ref this.moveFolder, Library.MaxName, ImGuiInputTextFlags.EnterReturnsTrue)
                && Library.Clean(this.moveFolder) is { Length: > 0 } created)
            {
                this.todo = () => Library.MoveTo(config, c, created);
                this.moveFolder = "";
                ImGui.CloseCurrentPopup();
            }

            ImGui.EndMenu();
        }

        if (ImGui.MenuItem("Monter")) this.todo = () => Library.Step(config, c, -1);
        if (ImGui.MenuItem("Descendre")) this.todo = () => Library.Step(config, c, 1);
        ImGui.Separator();
        if (ImGui.MenuItem("Copier le code"))
        {
            ImGui.SetClipboardText(ShareCode.Encode(c));
            this.plugin.Main.Say("Code copié : colle-le à tes partenaires, ou dans l'atelier web.", false);
        }

        if (ImGui.MenuItem("Exporter dans un fichier…")) this.Export(c.Name, [c]);
        ImGui.Separator();
        var ctrl = ImGui.GetIO().KeyCtrl;
        if (ImGui.MenuItem("Supprimer", "Ctrl+clic", false, ctrl)) this.todo = () => this.plugin.Main.Remove(c);
        if (!ctrl && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Maintiens Ctrl pour supprimer cette chorégraphie.");
        ImGui.EndPopup();
    }

    private void DrawFolderMenu(string folder, int id, List<Choreography> items)
    {
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) this.folderName = folder;
        if (!ImGui.BeginPopupContextItem($"menudossier{id}")) return;
        var config = this.Config;
        var real = folder.Length > 0;
        if (real)
        {
            ImGui.TextColored(Soft, "Nom du dossier");
            ImGui.SetNextItemWidth(220);
            var enter = ImGui.InputText("##nomdossier", ref this.folderName, Library.MaxName, ImGuiInputTextFlags.EnterReturnsTrue);
            ImGui.SameLine();
            if ((ImGui.SmallButton("Renommer") || enter) && Library.Clean(this.folderName) is { Length: > 0 } renamed && renamed != folder)
            {
                this.todo = () => Library.RenameFolder(config, folder, renamed);
                ImGui.CloseCurrentPopup();
            }

            if (config.Folders.Contains(Library.Clean(this.folderName)) && Library.Clean(this.folderName) != folder)
                ImGui.TextColored(Gold, "Ce dossier existe déjà : les deux seront réunis.");
            ImGui.Separator();
        }

        if (real)
        {
            var listening = config.ListenConcert == folder;
            if (ImGui.MenuItem(listening ? "Ne plus écouter ce concert" : "Écouter ce concert")) this.plugin.Player.Listen(listening ? "" : folder);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip($"À l'écoute, « {Signal.Start(folder, 1)} » lu dans le chat lance la chanson n° 1 de ce dossier, et ainsi de suite.");
        }

        if (ImGui.MenuItem("Nouvelle chorégraphie ici")) this.todo = () => this.plugin.Main.NewChoreography(folder);
        if (ImGui.MenuItem("Trier par nom", "", false, items.Count > 1)) this.todo = () => Library.SortFolder(config, folder);
        if (ImGui.MenuItem("Exporter ce dossier dans un fichier…", "", false, items.Count > 0)) this.Export(Library.Label(folder), items.ToArray());
        if (real)
        {
            if (ImGui.MenuItem("Monter le dossier")) this.todo = () => Library.StepFolder(config, folder, -1);
            if (ImGui.MenuItem("Descendre le dossier")) this.todo = () => Library.StepFolder(config, folder, 1);
            ImGui.Separator();
            if (ImGui.MenuItem("Supprimer le dossier")) this.todo = () => Library.DeleteFolder(config, folder);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Le dossier disparaît, pas son contenu : ses chorégraphies retournent dans « Sans dossier ».");
        }

        ImGui.EndPopup();
    }

    /// <summary>Export au choix : une case par dossier (tout son contenu) et une case par titre.</summary>
    private void DrawExportPopup()
    {
        if (this.openExport)
        {
            ImGui.OpenPopup("exporter");
            this.openExport = false;
        }

        if (!ImGui.BeginPopup("exporter")) return;
        var config = this.Config;
        var list = config.Choreographies;
        this.picks.RemoveWhere(c => !list.Contains(c));
        ImGui.TextColored(Soft, "Coche ce que tu veux exporter : un dossier entier, ou seulement certains titres.");
        if (ImGui.SmallButton("Tout cocher")) this.picks.UnionWith(list);
        ImGui.SameLine();
        if (ImGui.SmallButton("Tout décocher")) this.picks.Clear();
        ImGui.Separator();
        if (ImGui.BeginChild("choix", new Vector2(400, Math.Min(360, 60 + (list.Count * ImGui.GetFrameHeightWithSpacing())))))
        {
            var folders = new List<string> { "" };
            folders.AddRange(config.Folders);
            for (var f = 0; f < folders.Count; f++)
            {
                var folder = folders[f];
                var items = list.Where(c => c.Folder == folder).ToList();
                if (items.Count == 0) continue;
                var chosen = items.Count(this.picks.Contains);
                var all = chosen == items.Count;
                ImGui.PushStyleColor(ImGuiCol.Text, Gold);
                var toggled = ImGui.Checkbox($"{Library.Label(folder)}   ({chosen} / {items.Count})###exd{f}", ref all);
                ImGui.PopStyleColor();
                if (toggled)
                {
                    if (all) this.picks.UnionWith(items);
                    else this.picks.ExceptWith(items);
                }

                ImGui.Indent(22);
                for (var k = 0; k < items.Count; k++)
                {
                    var c = items[k];
                    var on = this.picks.Contains(c);
                    var number = folder.Length > 0 ? $"{k + 1}. " : "";
                    if (ImGui.Checkbox($"{number}{(c.Name.Length > 0 ? c.Name : "(sans nom)")}###exc{list.IndexOf(c)}", ref on))
                    {
                        if (on) this.picks.Add(c);
                        else this.picks.Remove(c);
                    }
                }

                ImGui.Unindent(22);
            }
        }

        ImGui.EndChild();
        ImGui.Separator();

        // On garde l'ordre de la bibliothèque : à l'import, les chansons se suivent comme ici.
        var chosenItems = list.Where(this.picks.Contains).ToArray();
        ImGui.TextColored(chosenItems.Length > 0 ? Green : Soft, $"{chosenItems.Length} chorégraphie(s) cochée(s)");
        ImGui.BeginDisabled(chosenItems.Length == 0);
        if (ImGui.Button("Enregistrer dans un fichier…"))
        {
            var folders = chosenItems.Select(c => c.Folder).Distinct().ToList();
            var name = chosenItems.Length == 1 ? chosenItems[0].Name : folders.Count == 1 && folders[0].Length > 0 ? folders[0] : "choregraphies";
            this.Export(name, chosenItems);
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (ImGui.Button("Copier les codes"))
        {
            ImGui.SetClipboardText(ShareCode.EncodeFile(chosenItems));
            this.plugin.Main.Say($"{chosenItems.Length} code(s) copié(s), un par ligne. « Importer » → « Le code ou le lien copié » les reprend tous.", false);
            ImGui.CloseCurrentPopup();
        }

        ImGui.EndDisabled();
        if (chosenItems.Any(c => c.Folder.Length > 0) && chosenItems.GroupBy(c => c.Folder).Any(g => g.Key.Length > 0 && g.Count() < list.Count(x => x.Folder == g.Key)))
            ImGui.TextColored(Gold, "Dossier incomplet : à l'import, les numéros de chanson ne seront pas ceux du concert entier.");
        ImGui.EndPopup();
    }

    private void DrawPopups()
    {
        this.DrawExportPopup();
        if (ImGui.BeginPopup("nouveaudossier"))
        {
            ImGui.TextColored(Soft, "Un dossier par album, par spectacle, par soirée…");
            ImGui.SetNextItemWidth(220);
            if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
            var enter = ImGui.InputTextWithHint("##nom", "Nom du dossier", ref this.newFolder, Library.MaxName, ImGuiInputTextFlags.EnterReturnsTrue);
            ImGui.SameLine();
            if ((ImGui.Button("Créer") || enter) && Library.Clean(this.newFolder) is { Length: > 0 } created)
            {
                if (!this.Config.Folders.Contains(created)) this.Config.Folders.Add(created);
                this.Config.Save();
                ImGui.CloseCurrentPopup();
            }

            ImGui.EndPopup();
        }

        if (!ImGui.BeginPopup("importer")) return;
        if (ImGui.Selectable("Le code ou le lien copié")) this.todo = () => this.plugin.Main.ImportClipboard();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Lit le code CHOR1:… ou le lien de l'atelier qui se trouve dans le presse-papiers.");
        if (ImGui.Selectable("Un fichier…")) this.plugin.Main.ImportFile();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Un fichier .chor peut contenir tout un dossier : il est recréé à l'import.");
        ImGui.EndPopup();
    }

    private void Export(string name, Choreography[] items)
    {
        var file = string.Concat(name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) || ch is '[' or ']' ? '_' : ch)).Trim();
        this.plugin.FileDialogs.SaveFileDialog("Exporter", "Chorégraphies EntreChat{.chor}", file.Length > 0 ? file : "choregraphies", ".chor",
            (ok, path) => this.plugin.Main.WriteFile(ok, path, items));
    }
}

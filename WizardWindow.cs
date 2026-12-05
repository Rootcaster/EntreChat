using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace EntreChat;

/// <summary>Ce que le joueur a répondu à l'assistant de création.</summary>
public sealed class WizardAnswers
{
    public string Name = "Ma chorégraphie";
    public int Minutes = 1;
    public int Seconds;
    public string Folder = "";

    /// <summary>Vrai : numéro à plusieurs, avec un rôle par danseur.</summary>
    public bool Group;
    public List<string> Roles = ["Danseur 1", "Danseur 2"];

    public bool Text = true;
    public int Channel;
    public bool Emote = true;
    public bool Echo = true;
    public bool Macro;

    /// <summary>Vrai : avec des rôles, chacun a sa propre ligne d'emotes et de rappels.</summary>
    public bool PerRole = true;
    public bool Sections = true;
    public bool Examples = true;

    public float Duration => Math.Clamp((Math.Max(0, this.Minutes) * 60) + Math.Max(0, this.Seconds), 5, Choreography.MaxDuration);

    /// <summary>Construit la chorégraphie décrite par les réponses.</summary>
    public Choreography Build(float bowLength)
    {
        var d = this.Duration;
        var c = new Choreography { Name = this.Name.Trim().Length > 0 ? this.Name.Trim() : "Ma chorégraphie", Duration = d };
        var roles = this.Group ? this.Roles.Select((r, i) => r.Trim().Length > 0 ? r.Trim() : $"Danseur {i + 1}").ToList() : [];
        c.Roles = roles.Select(r => new Role { Name = r }).ToList();

        // Celui qui crée est le metteur en scène : il voit et joue toutes les lignes pour régler le numéro.
        c.MyRole = 0;
        var split = roles.Count > 0 && this.PerRole;
        if (this.Text) c.Tracks.Add(new Track { Name = "Paroles", Kind = TrackKind.Text, Channel = this.Channel });
        if (this.Emote)
        {
            if (split) c.Tracks.AddRange(roles.Select((r, i) => new Track { Name = "Emotes", Kind = TrackKind.Emote, Role = i + 1 }));
            else c.Tracks.Add(new Track { Name = "Emotes", Kind = TrackKind.Emote });
        }

        if (this.Echo)
        {
            if (split) c.Tracks.AddRange(roles.Select((r, i) => new Track { Name = "Rappels", Kind = TrackKind.Echo, Role = i + 1 }));
            else c.Tracks.Add(new Track { Name = "Rappels", Kind = TrackKind.Echo });
        }

        if (this.Macro) c.Tracks.Add(new Track { Name = "Macros", Kind = TrackKind.Macro });
        if (this.Sections)
        {
            c.Markers.Add(new Marker { Time = 0, Name = "Entrée" });
            if (d >= 30) c.Markers.Add(new Marker { Time = MathF.Round(d / 3), Name = "Refrain" });
            if (d >= 20) c.Markers.Add(new Marker { Time = MathF.Round(d * 2 / 3), Name = "Final" });
        }

        if (this.Examples)
        {
            var middle = MathF.Round(d / 2);
            foreach (var t in c.Tracks)
            {
                switch (t.Kind)
                {
                    case TrackKind.Text:
                        t.Cues.Add(new Cue { Time = Math.Min(2, d), Text = "Bonsoir à tous !" });
                        break;
                    case TrackKind.Emote:
                        t.Cues.Add(new Cue { Time = 0, Text = "/bow", Length = bowLength > 0 ? bowLength : 4 });
                        break;
                    case TrackKind.Echo:
                        t.Cues.Add(new Cue { Time = middle, Text = "Change de place", Lead = Math.Min(5, middle) });
                        break;
                }
            }
        }

        c.Clamp();
        c.MyRole = 0;
        return c;
    }
}

/// <summary>
/// Assistant de création : quelques questions simples, une explication à chaque étape,
/// et une chorégraphie prête à remplir à la fin. Facultatif : « Nouvelle » crée toujours une chorégraphie vide.
/// </summary>
public sealed class WizardWindow : Window
{
    private static readonly Vector4 Green = new(0.45f, 0.85f, 0.55f, 1f);
    private static readonly Vector4 Gold = new(0.90f, 0.72f, 0.35f, 1f);
    private static readonly Vector4 Soft = new(0.62f, 0.67f, 0.73f, 1f);
    private static readonly string[] Titles = ["Le numéro", "Seul ou à plusieurs", "Les lignes", "Pour démarrer", "C'est prêt"];

    private readonly Plugin plugin;
    private WizardAnswers answers = new();
    private int step;

    public WizardWindow(Plugin plugin)
        : base("EntreChat · assistant###EntreChatWizard", ImGuiWindowFlags.NoCollapse)
    {
        this.plugin = plugin;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(480, 380),
            MaximumSize = new Vector2(900, 900),
        };
        this.Size = new Vector2(540, 440);
        this.SizeCondition = ImGuiCond.FirstUseEver;
    }

    /// <summary>Repart de la première étape, dans le dossier de la chorégraphie ouverte.</summary>
    public void Begin(string folder)
    {
        this.answers = new WizardAnswers { Folder = folder };
        this.step = 0;
        this.IsOpen = true;
    }

    public override void Draw()
    {
        var a = this.answers;
        ImGui.TextColored(Soft, $"Étape {this.step + 1} sur {Titles.Length}");
        ImGui.SameLine();
        ImGui.ProgressBar((this.step + 1f) / Titles.Length, new Vector2(-1, 6), string.Empty);
        ImGui.SetWindowFontScale(1.3f);
        ImGui.TextColored(Gold, Titles[this.step]);
        ImGui.SetWindowFontScale(1f);
        ImGui.Spacing();

        var footer = ImGui.GetFrameHeightWithSpacing() + 8;
        if (ImGui.BeginChild("etape", new Vector2(0, -footer)))
        {
            ImGui.PushTextWrapPos(ImGui.GetContentRegionAvail().X);
            switch (this.step)
            {
                case 0: this.DrawBasics(a); break;
                case 1: DrawGroup(a); break;
                case 2: DrawTracks(a); break;
                case 3: DrawStarter(a); break;
                default: DrawSummary(a); break;
            }

            ImGui.PopTextWrapPos();
        }

        ImGui.EndChild();
        ImGui.Separator();
        if (ImGui.Button("Annuler")) this.IsOpen = false;
        ImGui.SameLine();
        ImGui.BeginDisabled(this.step == 0);
        if (ImGui.Button("< Précédent")) this.step--;
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (this.step < Titles.Length - 1)
        {
            var blocked = this.step == 2 && !(a.Text || a.Emote || a.Echo || a.Macro);
            ImGui.BeginDisabled(blocked);
            if (ImGui.Button("Suivant >")) this.step++;
            ImGui.EndDisabled();
            if (blocked)
            {
                ImGui.SameLine();
                ImGui.TextColored(Gold, "Choisis au moins une ligne.");
            }
        }
        else if (ImGui.Button("Créer la chorégraphie"))
        {
            var bow = this.plugin.FindEmote("/bow");
            this.plugin.Main.Add(a.Build(bow == null ? 0 : this.plugin.EmoteDuration(bow)), a.Folder);
            this.plugin.OpenMain();
            this.IsOpen = false;
        }
    }

    private static void Explain(string text)
    {
        ImGui.TextColored(Soft, text);
        ImGui.Spacing();
    }

    private static void DrawGroup(WizardAnswers a)
    {
        Explain("Seul, tu joues toutes les lignes. À plusieurs, une seule personne (le metteur en scène) prépare le numéro de tout le monde : "
                + "elle crée un rôle par danseur, puis partage un seul code. Chaque danseur choisit son rôle et ne joue que ses lignes.");
        if (ImGui.RadioButton("Je danse seul", !a.Group)) a.Group = false;
        if (ImGui.RadioButton("Nous sommes plusieurs", a.Group)) a.Group = true;
        if (!a.Group) return;

        ImGui.Spacing();
        var count = a.Roles.Count;
        ImGui.SetNextItemWidth(110);
        if (ImGui.InputInt("Nombre de danseurs", ref count))
        {
            count = Math.Clamp(count, 2, 8);
            while (a.Roles.Count < count) a.Roles.Add($"Danseur {a.Roles.Count + 1}");
            while (a.Roles.Count > count) a.Roles.RemoveAt(a.Roles.Count - 1);
        }

        for (var i = 0; i < a.Roles.Count; i++)
        {
            var name = a.Roles[i];
            ImGui.SetNextItemWidth(220);
            if (ImGui.InputTextWithHint($"Rôle {i + 1}", $"Danseur {i + 1}", ref name, 40)) a.Roles[i] = name;
        }

        ImGui.TextColored(Soft, "Un nom libre : « Meneuse », « Rang de gauche », un prénom… Tu pourras en ajouter ou en changer ensuite avec le bouton « Rôles… ».");
    }

    private static void DrawTracks(WizardAnswers a)
    {
        Explain("La frise est faite de lignes. Chaque ligne fait une seule sorte de chose, et chaque bloc posé dessus se déclenche quand la tête de lecture l'atteint. Coche celles dont tu as besoin : tu pourras en ajouter d'autres plus tard.");
        ImGui.Checkbox("Paroles", ref a.Text);
        ImGui.SameLine(130);
        ImGui.TextColored(Soft, "des phrases envoyées dans le chat au bon moment");
        if (a.Text)
        {
            ImGui.Indent(28);
            ImGui.SetNextItemWidth(180);
            if (ImGui.BeginCombo("Canal des paroles", Channels.All[a.Channel].Label))
            {
                for (var k = 0; k < Channels.All.Length; k++)
                    if (Channels.All[k].Prefix.Length > 0 && ImGui.Selectable(Channels.All[k].Label, k == a.Channel)) a.Channel = k;
                ImGui.EndCombo();
            }

            ImGui.Unindent(28);
        }

        ImGui.Checkbox("Emotes", ref a.Emote);
        ImGui.SameLine(130);
        ImGui.TextColored(Soft, "les emotes du jeu : /dance, /bow…");
        ImGui.Checkbox("Rappels", ref a.Echo);
        ImGui.SameLine(130);
        ImGui.TextColored(Soft, "des notes que tu es seul à voir : « va à droite »");
        ImGui.Checkbox("Macros", ref a.Macro);
        ImGui.SameLine(130);
        ImGui.TextColored(Soft, "tes macros du jeu, lancées par leur numéro");
        if (!a.Group) return;

        ImGui.Spacing();
        ImGui.Checkbox("Une ligne d'emotes et de rappels par danseur", ref a.PerRole);
        ImGui.TextColored(Soft, a.PerRole
            ? "Chaque rôle a ses propres emotes et ses propres rappels. Les paroles restent communes."
            : "Tout le monde joue les mêmes lignes. Tu pourras confier une ligne à un rôle plus tard.");
    }

    private static void DrawStarter(WizardAnswers a)
    {
        Explain("Deux aides pour ne pas partir d'une frise vide. Tout se modifie ou se supprime ensuite.");
        ImGui.Checkbox("Découper en sections", ref a.Sections);
        ImGui.TextColored(Soft, "Des marqueurs « Entrée », « Refrain » et « Final » sur la règle, pour se repérer et y revenir d'un clic.");
        ImGui.Spacing();
        ImGui.Checkbox("Poser quelques exemples", ref a.Examples);
        ImGui.TextColored(Soft, "Une phrase, une révérence et un rappel avec préavis, déjà placés : tu vois tout de suite à quoi ressemble un repère et comment il se règle.");
    }

    private static void DrawSummary(WizardAnswers a)
    {
        var lines = new List<string>();
        if (a.Text) lines.Add($"Paroles ({Channels.All[a.Channel].Label})");
        if (a.Emote) lines.Add("Emotes");
        if (a.Echo) lines.Add("Rappels");
        if (a.Macro) lines.Add("Macros");
        var d = (int)a.Duration;
        ImGui.TextColored(Green, a.Name.Trim().Length > 0 ? a.Name.Trim() : "Ma chorégraphie");
        ImGui.TextUnformatted($"Durée : {d / 60} min {d % 60:00} s");
        ImGui.TextUnformatted($"Dossier : {Library.Label(a.Folder)}");
        ImGui.TextUnformatted(a.Group ? $"Rôles : {string.Join(", ", a.Roles.Select((r, i) => r.Trim().Length > 0 ? r.Trim() : $"Danseur {i + 1}"))}" : "Seul : pas de rôles");
        ImGui.TextUnformatted($"Lignes : {string.Join(", ", lines)}{(a.Group && a.PerRole ? " (emotes et rappels par danseur)" : "")}");
        ImGui.TextUnformatted($"Sections : {(a.Sections ? "oui" : "non")} · Exemples : {(a.Examples ? "oui" : "non")}");
        ImGui.Separator();
        ImGui.TextColored(Gold, "Et ensuite ?");
        ImGui.TextUnformatted("1. Double-clique sur une ligne de la frise pour poser un repère, puis écris son texte en bas.");
        ImGui.TextUnformatted("2. Glisse un repère pour le déplacer dans le temps.");
        ImGui.TextUnformatted("3. Clique sur « Lancer » : en mode Répétition, rien n'est envoyé aux autres, tout s'affiche chez toi.");
        ImGui.TextUnformatted("4. Quand tout est calé, décoche « Répétition » pour jouer en vrai.");
        if (a.Group)
            ImGui.TextUnformatted("5. Range le numéro dans un dossier, partage-le, puis utilise la ligne « Concert » pour lancer tout le groupe.");
    }

    private void DrawBasics(WizardAnswers a)
    {
        Explain("Une chorégraphie est une frise de temps : tu fixes sa durée, puis tu y poses des repères qui partent tout seuls au moment prévu. Commençons par lui donner un nom et une durée. Tout se change ensuite.");
        ImGui.SetNextItemWidth(280);
        ImGui.InputTextWithHint("Nom", "Ma chorégraphie", ref a.Name, 80);
        ImGui.SetNextItemWidth(90);
        if (ImGui.InputInt("min", ref a.Minutes)) a.Minutes = Math.Clamp(a.Minutes, 0, 60);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(90);
        if (ImGui.InputInt("s   Durée", ref a.Seconds)) a.Seconds = Math.Clamp(a.Seconds, 0, 59);
        ImGui.TextColored(Soft, "La durée de ta musique, par exemple. Entre 5 secondes et une heure.");
        ImGui.Spacing();

        var folders = this.plugin.Config.Folders;
        ImGui.SetNextItemWidth(280);
        if (ImGui.BeginCombo("Dossier", Library.Label(a.Folder)))
        {
            if (ImGui.Selectable(Library.Label(""), a.Folder.Length == 0)) a.Folder = "";
            foreach (var f in folders)
                if (ImGui.Selectable(f, f == a.Folder)) a.Folder = f;
            ImGui.EndCombo();
        }

        ImGui.TextColored(Soft, "Facultatif. Les dossiers rangent tes numéros par album ou par spectacle, et servent de « concert » pour jouer à plusieurs. Ils se créent dans la Bibliothèque.");
    }
}

using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace EntreChat;

/// <summary>Guide : le lexique du plugin, rangé par thèmes, avec une recherche. Le même texte figure dans l'atelier web.</summary>
public sealed class GuideWindow : Window
{
    private static readonly Vector4 Gold = new(0.90f, 0.72f, 0.35f, 1f);
    private static readonly Vector4 Soft = new(0.62f, 0.67f, 0.73f, 1f);

    private static readonly (string Title, (string Term, string Text)[] Entries)[] Chapters =
    [
        ("Les bases",
        [
            ("Chorégraphie", "Un numéro complet : un nom, une durée et des lignes. Elle se règle dans l'onglet « Chorégraphie »."),
            ("Frise", "La bande du milieu : le temps s'écoule de gauche à droite, chaque ligne y occupe une rangée et chaque repère un bloc."),
            ("Ligne", "Une rangée de la frise. Elle porte un seul type d'action (texte, emote, écho privé ou macro) et un nom de ton choix."),
            ("Repère", "Une action placée à un moment précis d'une ligne : une phrase, une emote, un rappel, une macro. Double-clic sur une ligne pour en poser un, glisser pour le déplacer."),
            ("Moment", "Le temps, en secondes depuis le début, auquel le repère se déclenche."),
            ("Durée affichée", "La largeur du bloc sur la frise. Elle aide à voir ce qui se chevauche ; elle n'a aucun effet en jeu."),
            ("Tête de lecture", "Le trait vertical qui montre où en est la lecture. Clique dans la règle des temps pour la placer."),
            ("Zoom", "Le nombre de pixels par seconde sur la frise : plus il est grand, plus le placement est précis."),
        ]),
        ("Les types de ligne",
        [
            ("Texte", "Une phrase envoyée dans un canal du chat (Dire, Crier, Groupe, Emote libre…) ou une commande complète qui commence par « / »."),
            ("Canal", "L'endroit du chat où part le texte de la ligne : Dire, Crier, Hurler, Groupe, Compagnie libre, Emote libre, ou « Commande libre »."),
            ("Emote", "Une emote du jeu, choisie par sa commande (/dance, /bow…). Tape quelques lettres : la liste se resserre. La durée de l'animation est lue dans le jeu."),
            ("Sans phrase dans le journal", "Joue l'animation de l'emote sans écrire « X danse. » dans le chat."),
            ("Écho privé", "Un rappel que tu es seul à voir (« va à droite »). Il peut aussi s'afficher en grand au milieu de l'écran et jouer un son : voir « Réglages… »."),
            ("Préavis", "Pour un écho privé : le nombre de secondes d'avance auquel un premier rappel « Dans 5 s : … » s'affiche, avant le rappel lui-même."),
            ("Macro", "Lance une de tes macros du jeu par son numéro (0 à 99), dans l'onglet Individuelles ou Communes. Le jeu ne joue qu'une macro à la fois."),
            ("Prompteur", "Option d'une ligne de texte : rien n'est envoyé, le texte s'affiche dans la fenêtre de scène au bon moment pour que tu le tapes ou le colles toi-même."),
            ("Cible", "Pour un texte ou une emote : qui cibler juste avant. « Ne pas changer », « Aucune cible », ou un personnage écrit « Prénom Nom@Serveur »."),
        ]),
        ("Lecture",
        [
            ("Lancer / Reprendre d'ici", "Démarre la chorégraphie après le décompte. Si la tête de lecture n'est pas au début, la lecture repart de là, sans décompte et sans rejouer ce qui est passé."),
            ("Répétition", "Case cochée : rien n'est envoyé aux autres, tout s'affiche chez toi seulement, pour vérifier le minutage."),
            ("En direct", "Case « Répétition » décochée : textes, emotes et macros partent réellement dans le jeu."),
            ("Décompte", "Le nombre de secondes d'attente entre le clic sur « Lancer » (ou le signal) et le vrai départ."),
            ("Aller à", "Place la tête de lecture à un temps précis, pour reprendre un passage."),
            ("Fenêtre de scène", "Une petite fenêtre pour le spectacle : le temps, la section en cours, les prochains repères et le prompteur."),
            ("Essayer maintenant", "Joue tout de suite le repère choisi, seul, pour voir ce qu'il donne."),
            ("Lecture interrompue", "Après une déconnexion ou un rechargement, le plugin propose de reprendre là où la chorégraphie en serait sans la coupure, pour rester calé sur le groupe."),
        ]),
        ("À plusieurs",
        [
            ("Rôle", "Une place dans le numéro (« Meneuse », « Danseur 2 »…). Le metteur en scène crée les rôles et attribue chaque ligne à un rôle ou à tout le monde."),
            ("Je joue", "Le rôle que tu tiens. Tu ne joues que tes lignes et celles de tout le monde ; les autres sont grisées."),
            ("Metteur en scène / meneur", "Celui qui prépare la chorégraphie, la partage au groupe et donne les signaux pendant le spectacle."),
            ("Concert", "Un dossier de la bibliothèque joué à plusieurs. Son nom sert de nom de concert, et chaque chorégraphie y est une chanson numérotée."),
            ("Numéro de chanson", "La place de la chorégraphie dans son dossier : 1 pour la première, 2 pour la suivante…"),
            ("Écouter le concert", "Te met à l'écoute des signaux de ce concert dans le canal Groupe. L'écoute dure d'une chanson à l'autre, jusqu'à ce que tu l'arrêtes."),
            ("Signal", "Un court message du meneur dans le canal Groupe : « ~Gala 3 » lance la chanson 3 du concert Gala, « ~Gala pause », « ~Gala go » et « ~Gala stop » commandent le reste."),
            ("Lancer pour tous", "Envoie le signal de départ : la chanson ouverte démarre chez tous ceux qui écoutent le concert, après le décompte."),
            ("Vérifier le concert", "Le meneur demande à chacun si son dossier est identique. Chaque danseur à l'écoute répond tout seul « OK » ou « PAS OK », avec ce qui cloche."),
            ("Canal Groupe", "Les signaux et les réponses passent toujours par le canal Groupe, et ne sont lus que là. Il faut donc être dans le même groupe."),
        ]),
        ("Placements (version de test)",
        [
            ("Scène", "Le point d'où sont mesurés les placements : son centre et la direction du public. On la pose à ses pieds dans l'onglet « Scène » ; la reposer ailleurs déplace toutes les marques."),
            ("Placement", "Un type de ligne : chaque repère est une position à tenir à un moment donné. « Prendre ma position » pose la marque à tes pieds."),
            ("Marque au sol", "Le cercle dessiné sur le sol du jeu, visible par toi seul. Vert : où tu dois être. Doré : la position suivante, avec un compte à rebours."),
            ("Plan de scène", "La scène vue du dessus, public en haut, avec les marques, ton personnage et ton groupe. On y déplace une marque en la glissant."),
            ("Marques en jeu", "Case à décocher pour ne rien dessiner sur le sol du jeu et tout lire sur le plan de scène."),
        ]),
        ("Mods Penumbra (version de test)",
        [
            ("Ligne « Mod »", "Un type de ligne : chaque repère change l'état d'un de tes mods Penumbra à un moment donné, par exemple une veste mise ou retirée."),
            ("Groupe d'options", "Dans Penumbra, un mod range ses réglages par groupes : un menu déroulant (un seul choix) ou des cases à cocher. Le repère règle un groupe à la fois."),
            ("Réglage temporaire", "Le changement ne touche pas à ta configuration Penumbra. Tes mods reviennent comme avant à la fin de la chorégraphie ou au « Stop »."),
            ("Redessin", "Pour que le changement se voie, ton personnage est redessiné : il disparaît un court instant et l'emote en cours s'arrête. Place ces repères entre deux mouvements."),
            ("Qui le voit", "Tu ne changes que ton propre personnage. Les autres ne voient le changement que s'ils voient déjà tes mods, et avec un petit délai."),
        ]),
        ("Tempo et sections",
        [
            ("BPM", "Le tempo de la musique, en battements par minute. Il dessine une grille de temps sur la frise. 0 : pas de grille."),
            ("Battre le tempo", "Clique en rythme avec la musique, au moins trois fois : le BPM se règle tout seul."),
            ("1er temps", "Le moment du premier battement, pour caler la grille sur la musique."),
            ("Aimanter", "Les repères glissés ou créés se posent sur les temps et les demi-temps. Maintiens Maj pour un placement libre."),
            ("Section", "Un marqueur nommé sur la règle (Entrée, Refrain, Final…). Un clic sur son nom y place la tête de lecture."),
        ]),
        ("Ranger et partager",
        [
            ("Bibliothèque", "La fenêtre qui liste toutes tes chorégraphies, avec une recherche. On y range, renomme, duplique, exporte et supprime."),
            ("Dossier", "Un groupe de chorégraphies dans la bibliothèque : un album, un spectacle, une soirée. C'est aussi lui qui sert de concert."),
            ("Code CHOR1", "Une chorégraphie entière sous forme de texte à copier-coller, qui commence par « CHOR1: ». « Partager… » le copie ou l'importe."),
            ("Fichier .chor", "Un fichier qui contient un ou plusieurs codes, un par ligne : pratique pour envoyer tout un dossier."),
            ("Exporter…", "Dans la bibliothèque : coche les dossiers ou les titres voulus, puis enregistre un fichier ou copie les codes."),
            ("Atelier web", "La même fenêtre dans un navigateur, sans le jeu, pour préparer une chorégraphie. Les codes passent de l'un à l'autre."),
        ]),
        ("L'interface",
        [
            ("Assistant de création", "Cinq questions simples pour créer une première chorégraphie prête à remplir, avec une explication à chaque étape."),
            ("Mode simple", "Case en haut à droite. Cochée : seuls l'essentiel et les onglets dont la chorégraphie se sert sont affichés. Décochée : tous les outils."),
            ("Onglets", "Chorégraphie (nom, durée, partage), Lecture (décompte, réglages), Rôles, Tempo et sections, Concert."),
            ("Sélection multiple", "Ctrl+clic ou glisser dans le vide pour choisir plusieurs repères, puis les décaler, copier ou supprimer ensemble."),
            ("Annuler / Rétablir", "Ctrl+Z et Ctrl+Y reviennent sur les dernières modifications de la chorégraphie."),
        ]),
    ];

    private readonly Plugin plugin;
    private string search = "";

    public GuideWindow(Plugin plugin)
        : base("EntreChat · guide###EntreChatGuide", ImGuiWindowFlags.NoCollapse)
    {
        this.plugin = plugin;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(420, 320),
            MaximumSize = new Vector2(1000, 1200),
        };
        this.Size = new Vector2(560, 620);
        this.SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        ImGui.TextColored(Soft, "Les mots du plugin, expliqués. Tape un mot pour le retrouver.");
        ImGui.SetNextItemWidth(260);
        ImGui.InputTextWithHint("##gsearch", "Chercher un mot…", ref this.search, 40);
        ImGui.SameLine();
        if (ImGui.Button("Assistant de création")) this.plugin.OpenWizard(this.plugin.Config.ActiveChoreography.Folder);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Pour apprendre en faisant : cinq questions, et une chorégraphie prête à remplir.");
        ImGui.Separator();

        var filter = this.search.Trim();
        var found = false;
        if (!ImGui.BeginChild("lexique")) { ImGui.EndChild(); return; }
        foreach (var (title, entries) in Chapters)
        {
            var shown = filter.Length == 0 ? entries : entries.Where(e => Has(e.Term, filter) || Has(e.Text, filter)).ToArray();
            if (shown.Length == 0) continue;
            found = true;

            // Pendant une recherche, tout est déplié : on voit les réponses sans cliquer.
            if (filter.Length > 0) ImGui.SetNextItemOpen(true);
            if (!ImGui.CollapsingHeader($"{title}##g", title == Chapters[0].Title ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None)) continue;
            foreach (var (term, text) in shown)
            {
                ImGui.TextColored(Gold, term);
                ImGui.Indent(14);
                ImGui.TextWrapped(text);
                ImGui.Unindent(14);
                ImGui.Spacing();
            }
        }

        if (!found) ImGui.TextColored(Soft, "Aucun mot ne correspond.");
        ImGui.EndChild();
    }

    private static bool Has(string text, string filter) => text.Contains(filter, StringComparison.CurrentCultureIgnoreCase);
}

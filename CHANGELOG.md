# Notes de version

## 0.5.0.5 — version de test

Version de test : elle n'est proposée qu'à ceux qui activent les versions de test du plugin dans
Dalamud. Les placements peuvent encore changer.

- **Ligne « Mod »** (Penumbra) : un sixième type de ligne change l'état d'un mod pendant la
  chorégraphie, par exemple une veste mise ou retirée. Chaque repère choisit un mod dans la liste de
  Penumbra, un de ses groupes d'options, puis le choix du menu déroulant ou les cases à cocher. Le
  changement est un réglage temporaire, sur ton personnage seulement : ta configuration Penumbra n'est
  jamais modifiée, et tes mods reviennent comme avant à la fin ou au « Stop » (sauf si tu coches
  « Garder cet état à la fin »). En répétition, rien ne change : une ligne s'affiche dans le chat.
  Le personnage est redessiné à chaque changement, ce qui coupe l'emote en cours.
- **Redessiner la mascotte seule** : pour un mod qui touche une mascotte, le repère peut ne
  redessiner qu'elle (« Ma mascotte seule »), sans faire clignoter ton personnage ni couper son
  emote. Autres choix : le personnage, les deux, ou rien. `/entrechat mascotte` redessine ta
  mascotte à la demande.
- **Scène** : dans l'onglet « Scène », « Poser la scène ici » fixe le centre de la scène à tes pieds,
  tournée comme ton personnage (face au public). Tous les placements sont mesurés depuis ce point :
  reposer la scène ailleurs déplace toutes les marques d'un coup.
- **Ligne « Placement »** : un cinquième type de ligne. Chaque repère est une position à tenir à un
  moment donné. « Prendre ma position » pose la marque à tes pieds ; on peut aussi la régler en
  mètres (à droite, vers l'avant, hauteur) et lui donner un nom. Une ligne se range dans un rôle.
- **Marques au sol** : hors lecture, toutes les marques sont dessinées sur le sol du jeu,
  numérotées et reliées. En lecture, un cercle vert montre où tu dois être et un cercle doré la
  position suivante, avec un compte à rebours ; il apparaît quelques secondes avant (le préavis).
- **Plan de scène** : une fenêtre montre la scène vue du dessus, public en haut, avec les marques,
  ton personnage et les membres du groupe. On y déplace une marque en la glissant. `/entrechat plan`.
- **Au choix** : la case « Marques en jeu » coupe le dessin sur le sol, pour ne garder que le plan.
- **Plus aucune fenêtre ne s'ouvre toute seule** : ni la frise après une lecture interrompue, ni la
  fenêtre de scène ou la bibliothèque restées ouvertes la fois d'avant, ni rien à l'écran-titre.
  Une lecture interrompue est signalée par une ligne dans le chat ; `/entrechat` ouvre la frise pour
  la reprendre.
- **Faute de frappe dans une emote** : quand la commande tapée n'existe pas, le plugin propose les
  emotes les plus proches (« /exprimerplan » propose « /expliquerplan »).
- **Correction** : la liste des emotes pouvait s'ouvrir derrière la fenêtre et devenir impossible à
  cliquer. Elle s'affiche maintenant dans la fenêtre, sous le champ.
- Une commande qui ne correspond à aucune emote du jeu est signalée à côté du champ.
- Le numéro de version s'affiche dans le titre de la fenêtre, avec la mention « version de test ».
- Les marques ne sont que des repères visuels, visibles par toi seul : rien n'est envoyé et le
  personnage ne bouge jamais tout seul.

Limites de cette version de test : l'atelier web ne connaît pas encore les placements, et une
chorégraphie qui en contient ne s'importe correctement que dans une version 0.5.

## 0.4.0.0 — 5 décembre 2026

### Nouveautés

- **Fenêtre allégée** : les réglages sont rangés dans des onglets (Chorégraphie, Lecture, Rôles,
  Tempo et sections, Concert). En haut restent l'assistant, le guide, la bibliothèque, la liste des
  chorégraphies et les boutons de lecture ; la frise et le repère choisi sont toujours visibles.
- **Mode simple** : une case à cocher, en haut à droite, cochée au départ. Elle ne montre que
  l'essentiel : les onglets Rôles, Tempo et sections, et Concert n'apparaissent que si la
  chorégraphie s'en sert, et les options avancées (cible, prompteur, « Sélectionner la suite »…)
  sont masquées tant qu'elles ne servent pas. Décochée, tout est affiché.
- **Assistant de création** : le bouton « Assistant de création », en premier dans la fenêtre (ou
  `/entrechat assistant`), crée une chorégraphie en cinq étapes, avec une explication à chacune :
  nom et durée, seul ou à plusieurs, choix des lignes, sections et exemples de repères.
  Facultatif : « Nouvelle » crée toujours une chorégraphie vide.
- **Guide** : le bouton « Guide » (ou `/entrechat guide`) ouvre un lexique : chaque mot du plugin
  expliqué en une phrase, rangé par thèmes, avec une recherche.
- **Bibliothèque** : une fenêtre à part liste toutes les chorégraphies, avec une recherche, la durée
  et le nombre de rôles de chacune. Un clic ouvre, un clic droit range, renomme, duplique, exporte
  ou supprime. `/entrechat biblio` l'ouvre.
- **Dossiers** : les chorégraphies se rangent dans des dossiers aux noms de ton choix (un album, un
  spectacle, une soirée…). On glisse une chorégraphie d'un dossier à l'autre, ou sur une autre pour
  changer l'ordre. Un dossier se renomme, se trie par nom, se déplace et s'exporte d'un bloc.
- **Concerts** : un dossier sert de concert, et chaque chorégraphie y porte un numéro, celui de sa
  place dans le dossier. Chaque danseur clique sur « Écouter le concert » ; le meneur clique sur
  « Lancer pour tous », et la chanson choisie démarre chez tout le monde, après le décompte.
  L'écoute continue d'une chanson à l'autre : le meneur enchaîne tout le concert.
- **Vérifier le concert** : avant de commencer, le meneur clique sur « Vérifier le concert ». Chaque
  danseur à l'écoute répond tout seul dans le chat : « OK » s'il a les mêmes chansons dans le même
  ordre, sinon « PAS OK » avec ce qui cloche (chanson différente, manquante, en trop, ou rôle pas
  encore choisi). Qui ne répond pas n'écoute pas le concert.
- **Export au choix** : « Exporter… » ouvre une liste à cocher, avec une case par dossier (tout son
  contenu) et une case par titre. Le résultat s'enregistre dans un fichier `.chor` ou se copie en
  codes, un par ligne. « Importer le code copié » reprend plusieurs codes d'un coup.
- **Albums partagés** : le dossier voyage avec le code et avec le fichier `.chor`. Exporter un
  dossier puis l'importer ailleurs recrée l'album, dans le même ordre.
- **Top de départ** : à la fin du décompte, « TOP MUSIQUE » s'affiche en très grand au milieu de
  l'écran, avec un son : c'est l'instant où lancer la musique pour qu'elle colle à la chorégraphie.
- **Liste rapide** : le menu de la fenêtre principale groupe les chorégraphies par dossier et se
  filtre en tapant. Deux flèches passent à la précédente et à la suivante du dossier.
- L'atelier web a les mêmes nouveautés : onglets, mode simple, assistant, guide, bibliothèque,
  concerts et export au choix.

### Ce qui change

- **Signal de départ** : il porte maintenant le nom du concert et le numéro de la chanson, par
  exemple `~Gala 3`. `~Gala pause`, `~Gala go` et `~Gala stop` commandent la pause, la reprise et
  l'arrêt ; `~Gala 3 1:25` fait repartir tout le monde à 1:25.
- **Canal des signaux** : toujours le canal Groupe, à l'envoi comme à la lecture, sans réglage. Il
  faut donc être dans le même groupe ; on peut aussi écrire le signal à la main.
- **Jouer à plusieurs** : une chorégraphie doit être rangée dans un dossier pour se lancer sur
  signal. Tout le groupe doit avoir le même dossier, dans le même ordre : le plus simple est de
  l'exporter et de le faire importer.
- **Choix d'une emote** : un seul champ. On tape les premières lettres de la commande ou du nom, et
  la liste dessous se resserre à chaque lettre, jusqu'à ne garder que l'emote écrite en entier.
- **Message de départ** : « C'est parti ! » devient « TOP MUSIQUE ! Lance la musique maintenant. »
- « Nouvelle » crée la chorégraphie dans le dossier ouvert ; « Dupliquer » place la copie juste
  après l'original.
- La reprise après une coupure retrouve la chorégraphie même si l'ordre de la liste a changé.

### Ce qui disparaît

- Le **mot de départ libre** par chorégraphie (`~go`) et les mots `~pause` et `~stop`, remplacés par
  le signal du concert.
- Le bouton **« Attendre le signal »**, remplacé par « Écouter le concert ».
- La lecture des signaux dans les **autres canaux** (Dire, Crier, Compagnie libre…) : seul le canal
  Groupe est écouté.
- Le menu déroulant des emotes avec son champ « Chercher… », remplacé par le champ unique.

## 0.3.0.0 — 5 décembre 2026

- **Rôles** : un seul metteur en scène prépare tout le numéro. Il crée des rôles aux noms de son
  choix, range chaque ligne dans un rôle (ou la laisse à tout le monde) et partage un seul code.
  Chaque danseur choisit son rôle dans « Je joue » et ne joue que ses lignes ; les autres sont grisées.
- **Sections** : des marqueurs nommés sur la règle (Entrée, Introduction, Couplet, Refrain, Pont,
  Solo, Final, Salut, ou un nom personnalisé). Un clic dessus y place la tête de lecture.
- **Annuler et rétablir** : Ctrl+Z et Ctrl+Y, ou les boutons, sur 100 étapes.
- **Sélection multiple** : Ctrl+clic ou rectangle tracé dans le vide, puis glisser, décaler, copier,
  coller ou supprimer tout le groupe. « Sélectionner la suite » prend tout ce qui vient après un repère.
- **Durée réelle des emotes** : le plugin lit la durée de l'animation dans les données du jeu et
  donne cette largeur au bloc. Les emotes en boucle sont signalées.
- **Métronome** : un tempo en BPM (ou battu à la souris) dessine les temps sur la frise et aimante
  les repères dessus.
- **Mots de pause et d'arrêt** : `~pause` et `~stop` par défaut, lus dans le chat comme le mot de
  départ. Le mot de départ relance une pause.
- **Cible** : un repère d'emote ou de texte peut viser un personnage, ciblé juste avant, ou au
  contraire retirer la cible (« Aucune cible »). Par défaut, le plugin ne touche pas à la cible.
  Le nom s'écrit en entier, « Prénom Nom@Serveur » ; le serveur peut être omis.
- **Fenêtre de scène** : une petite fenêtre avec le temps en grand, la section en cours et les
  prochains repères. `/entrechat scene` l'ouvre.
- **Rappels plus visibles** : les échos privés peuvent s'afficher en grand à l'écran et jouer un son.
- **Prompteur** : une ligne Texte peut n'envoyer rien et afficher ses textes « à taper » dans la
  fenêtre de scène, avec un bouton pour copier la ligne.
- **Fichiers** : export et import en fichier `.chor`, pour une chorégraphie ou pour toutes. Le code
  `CHOR1:` reste là.
- **Lien vers l'atelier** : « Copier le lien de l'atelier » donne une adresse qui ouvre l'atelier web
  avec la chorégraphie déjà chargée.
- **Zone de saisie** : les textes s'écrivent dans un rectangle de plusieurs lignes, plus confortable
  pour se relire. Entrée passe à la ligne ; le jeu reçoit un seul message.
- L'atelier web reprend toutes ces nouveautés, avec la liste des emotes du jeu et leur durée.

Une chorégraphie qui utilise des rôles doit être importée dans une version 0.3.0.0 ou plus récente :
les versions précédentes joueraient toutes les lignes.

## 0.2.0.0 — 4 décembre 2026

- **Ligne Macro** : une quatrième sorte de ligne lance tes macros du jeu, individuelles ou
  partagées, par leur numéro (0 à 99). En jeu, la liste affiche leur nom. En répétition, la macro
  n'est pas lancée : seul son nom s'affiche.
- **Limite du chat** : un compteur montre la taille de chaque texte face aux 500 caractères acceptés
  par le jeu, commande du canal comprise (une lettre accentuée compte pour 2). Un repère trop long
  est entouré de rouge sur la frise et n'est pas envoyé.
- **Reprise après une coupure** : si le jeu ou le plugin plante pendant une lecture, la fenêtre se
  rouvre au retour et propose de « Reprendre en rythme », à l'endroit où la chorégraphie en serait
  sans la coupure. On reste ainsi calé sur le reste du groupe.
- **Aller à un temps précis** : « Aller à » place la tête de lecture à la minute et à la seconde
  voulues, pour reprendre en cours de route.
- **Départ sur signal en cours de route** : « Attendre le signal » repart de la tête de lecture,
  après le décompte. Tout le groupe peut reprendre ensemble au milieu du numéro.
- La tête de lecture ne recule plus pendant le décompte, qui s'affiche à part.
- L'atelier web suit les mêmes nouveautés ; les macros y sont simulées.

Une chorégraphie qui contient une ligne Macro doit être importée dans une version 0.2.0.0 ou plus
récente : les versions précédentes ne connaissent pas ce type de ligne.

## 0.1.0.1 — 3 décembre 2026

- Fiche du plugin : mention de Claude et de la licence MIT.

## 0.1.0.0 — 3 décembre 2026

- Première version : frise de temps, lignes Texte, Emote et Écho privé, mode répétition, départ sur
  un mot du chat, code de partage `CHOR1:`.

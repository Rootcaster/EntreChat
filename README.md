# EntreChat — plugin Dalamud

<img src="images/icon.png" width="96" alt="Icône d'EntreChat : une frise de trois lignes traversée par une tête de lecture à oreilles de chat">

Une frise de temps pour régler une chorégraphie dans FINAL FANTASY XIV : les textes, les emotes,
les macros et les rappels privés partent tout seuls, au moment prévu. Création de fan gratuite et non
officielle, par RootCaster.

## Installer

1. En jeu, tape `/xlsettings` et ouvre l'onglet **Expérimental**.
2. Dans « Dépôts de plugins personnalisés », colle ce lien, clique sur **+** puis enregistre :

   ```
   https://raw.githubusercontent.com/Rootcaster/DalamudPlugins/main/repo.json
   ```

3. Tape `/xlplugins`, cherche « EntreChat » et installe-le.
4. Ouvre-le avec `/entrechat` (ou `/echat`).

Ce lien est le dépôt commun à tous les plugins de RootCaster. Les mises à jour arrivent ensuite
toutes seules.

## Ce qu'il fait

Tu fixes la durée de la chorégraphie, puis tu poses des repères sur des lignes de temps. Chaque
ligne a un rôle :

- **Texte** : une phrase envoyée dans un canal (Dire, Crier, Hurler, Groupe, Alliance, Compagnie
  libre, `/em`) ou une commande libre.
- **Emote** : une emote du jeu, choisie dans la liste complète avec une recherche. Une case permet
  de jouer l'animation sans phrase dans le journal.
- **Écho privé** : un rappel que tu es seul à voir, avec un préavis réglable. Un repère à 0:25 avec
  15 s de préavis affiche « Dans 15 s : Déplace-toi vers la droite » à 0:10, puis le rappel à 0:25.
- **Macro** : une de tes macros du jeu, individuelle ou partagée, lancée par son numéro. Le jeu ne
  joue qu'une macro à la fois.

Le jeu n'accepte que 500 caractères par message, commande du canal comprise. Un compteur l'affiche
sous chaque texte ; un repère trop long est entouré de rouge et n'est pas envoyé.

Sur la frise : double-clic pour poser un repère, glisser pour le déplacer, clic sur la règle pour
placer la tête de lecture. Ctrl+clic ou un rectangle tracé dans le vide sélectionne plusieurs
repères, qui se déplacent, se copient et se suppriment ensemble. Ctrl+Z annule, Ctrl+Y rétablit.

Pour préparer le numéro :

- **Mode simple et onglets** : la fenêtre ne montre que l'essentiel tant que la case « Mode simple »
  est cochée ; les réglages sont rangés par onglets.
- **Guide** : un bouton ouvre le lexique du plugin, chaque mot expliqué en une phrase (`/entrechat guide`).
- **Assistant** : pour découvrir le plugin, un bouton crée une chorégraphie en cinq étapes, avec une
  explication à chacune (durée, rôles, lignes, sections, exemples de repères).
- **Bibliothèque** (`/entrechat biblio`) : toutes tes chorégraphies dans une fenêtre, avec une
  recherche, rangées dans des dossiers aux noms de ton choix (un album, un spectacle, une soirée…).
  On glisse pour déplacer ou changer l'ordre ; un dossier s'exporte d'un bloc et se recrée à l'import.
- **Rôles** : un seul metteur en scène crée des rôles aux noms de son choix et range chaque ligne
  dans un rôle. Il partage un seul code ; chaque danseur choisit son rôle et ne joue que ses lignes.
- **Sections** : des marqueurs nommés sur la règle (Entrée, Refrain, Final… ou un nom personnalisé).
- **Métronome** : un tempo en BPM dessine les temps sur la frise et aimante les repères dessus.
- **Durée des emotes** : le bloc d'une emote prend la durée réelle de son animation, lue dans les
  données du jeu.
- **Cible** : une emote ou un texte peut viser un personnage (« Prénom Nom@Serveur »), ciblé juste
  avant, ou retirer la cible. Par défaut, la cible n'est pas modifiée.
- **Zone de saisie** de plusieurs lignes pour écrire et relire les textes à son aise.

Autour de la lecture :

- **Mode répétition**, coché par défaut : rien n'est envoyé aux autres, tout s'affiche chez toi
  pour vérifier le minutage. Décoche-le pour jouer en vrai.
- **Concert** : un dossier de la bibliothèque sert de concert. Chaque danseur clique sur « Écouter
  le concert » ; le meneur clique sur « Lancer pour tous » et la chanson démarre chez tout le
  groupe. Le signal porte le nom du concert et le numéro de la chanson (`~Gala 3`) ; `~Gala pause`,
  `~Gala go` et `~Gala stop` font le reste. « Vérifier le concert » fait répondre chaque danseur :
  « OK » s'il a les mêmes chansons dans le même ordre, sinon « PAS OK » avec ce qui cloche.
- **Fenêtre de scène** (`/entrechat scene`) : le temps en grand, la section en cours et les
  prochains repères, dans une petite fenêtre à garder pendant le spectacle.
- **Prompteur** : une ligne Texte peut ne rien envoyer et afficher ses textes « à taper » dans la
  fenêtre de scène.
- **Rappels en grand** : les échos privés peuvent s'afficher au milieu de l'écran, avec un son.
- **Décompte** avant le départ.
- **Reprise en cours de route** : « Aller à » place la tête de lecture à un temps précis, pour
  repartir seul (« Reprendre d'ici ») ou tous ensemble (« Lancer pour tous » repart de cet endroit).
- **Reprise après un plantage** : si le jeu ou le plugin s'arrête en plein numéro, la fenêtre
  propose au retour de « Reprendre en rythme », à l'endroit où en est le reste du groupe.
- **Partage** : un code `CHOR1:…` à coller, un fichier `.chor`, ou un lien qui ouvre l'atelier web
  avec la chorégraphie déjà chargée.

## Site, tutoriel et atelier web

Le site d'EntreChat est à l'adresse <https://rootcaster.github.io/EntreChat/>. On y trouve :

- un [tutoriel](https://rootcaster.github.io/EntreChat/tuto.html) pas à pas, de la première
  chorégraphie au départ synchronisé à plusieurs ;
- l'[atelier web](https://rootcaster.github.io/EntreChat/atelier.html), qui reproduit la fenêtre
  du plugin et simule le chat du jeu. Tu peux y préparer une chorégraphie sans lancer le jeu, puis
  l'importer dans le plugin avec son code `CHOR1:…`, et inversement.

Le site est le dossier [`docs/`](docs/), servi par GitHub Pages. L'atelier est le fichier
`docs/atelier.html` : il fonctionne aussi ouvert directement depuis le disque.

## Tout en local

Aucun compte, aucun serveur : le plugin ne se connecte à rien. Tes chorégraphies restent dans le
dossier de configuration de Dalamud, sur ton ordinateur. La seule chose qui quitte ton ordinateur,
ce sont les textes et les emotes que la chorégraphie envoie dans le jeu quand tu la lances hors
du mode répétition.

## Compiler

Il faut le SDK .NET 10 et une installation de Dalamud (XIVLauncher).

```bash
dotnet build -c Release
```

L'archive à distribuer est `bin/Release/EntreChat/latest.zip`.

## Publier une version

```bash
./nouvelle-version.sh 0.4.0.0
```

Avant de lancer le script, ajoute les nouveautés en tête de [`CHANGELOG.md`](CHANGELOG.md), sous
un titre `## 0.4.0.0 — date`, et recopie-les dans le champ `Changelog` de `EntreChat.json` : c'est
ce que Dalamud affiche aux joueurs. L'action GitHub reprend cette section pour la Release.

Le script met le numéro dans le projet et compile. Il reste à pousser le commit et l'étiquette
`v0.4.0.0` : l'action GitHub crée alors la Release avec `latest.zip`, et le dépôt commun
[DalamudPlugins](https://github.com/Rootcaster/DalamudPlugins) reprend la nouvelle version tout seul.

Les nouveautés de chaque version sont dans [`CHANGELOG.md`](CHANGELOG.md).

## Conçu avec Claude

Par souci de transparence : le code de ce plugin, sa page d'aperçu et son icône ont été écrits par
[Claude](https://claude.com/claude-code), l'assistant d'Anthropic, avec Claude Code. RootCaster a
imaginé le plugin, décidé de ce qu'il devait faire, orienté le travail et fait les essais en jeu.

Claude apparaît pour cette raison parmi les contributeurs du dépôt.

## Licence

Copyright © 2026 RootCaster. Le code est distribué sous [licence MIT](LICENSE) : tu peux le
réutiliser et le modifier librement, à condition de conserver l'avis de copyright.

## Mentions

Ce plugin n'a aucun lien avec Square Enix et n'est ni approuvé ni soutenu par elle.
FINAL FANTASY XIV © SQUARE ENIX.

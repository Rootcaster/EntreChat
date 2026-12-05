# Notes de version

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

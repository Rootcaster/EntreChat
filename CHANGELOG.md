# Notes de version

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

# MUS : musique

- **MUS-01** (N° 24, Cx 3) **Bibliothèque** : copie synchronisée d'AzuraCast, catégories, étiquettes, langue, tempo, énergie, ISRC, label, compositeur. Édition en masse, doublons signalés.
  - ✅ Un titre retiré d'AzuraCast est marqué retiré, son historique reste.
  - Vérifié sur la 0.24.3 : titre, artiste, album, genre et ISRC sont écrits dans AzuraCast ; le reste est conservé dans le portail (ADR-55, `INTEGRATIONS.md`).
- **MUS-02** (N° 25, Cx 3) **Playlists et poids de rotation** : pilotage des playlists d'AzuraCast depuis le portail. C'est le mode simple, suffisant sans horloge.
  - ✅ Une playlist créée à la main dans AzuraCast n'est jamais modifiée sans rattachement explicite.
  - Une catégorie peut dicter le contenu d'une playlist (ADR-56).
- **MUS-03** (N° 26, Cx 3) **Règles d'écart** : titre, artiste, album, plus tranches interdites par titre. S'appliquent aux horloges ; en mode simple, les réglages d'AzuraCast restent la référence.
  - ✅ Les passages en direct comptent dans les écarts (journal unique).
- **MUS-04** (N° 27, Cx 5) **Horloges** : heure type (« hit, gold, jingle, nouveauté »), affectée à des tranches de la grille. Génération sur 48 h, corrigeable, avec explication de chaque choix.
  - ✅ Règle impossible à tenir : assouplie dans un ordre défini et signalée, jamais de blanc.
  - ✅ Plan vide ou plugin muet : l'AutoDJ d'AzuraCast prend le relais.
  - Les règles d'AntennaLive (modèles d'émission, génération automatique) servent de base : réutiliser les cas de test.
- **MUS-05** (N° 28, Cx 3) **Part francophone** : prévision sur le plan, réalité sur le journal, par tranche et par période. Seuils réglables, titres sans langue signalés.
  - ⚠️ Obligations et tranches applicables à la station : à confirmer avec l'Arcom, ne rien coder en dur.
- **MUS-06** (ajouté le 26/12/2026) **Points de repère** : saisie depuis le portail, sur la forme d'onde, de l'entrée, de la sortie, des fondus et du point d'enchaînement (natifs d'AzuraCast, `extra_metadata`), et de l'intro et de l'outro (conservés dans le portail).
  - ✅ Un point saisi au clavier ou à la souris est appliqué à l'antenne, ou l'écran dit qu'il ne l'est pas.
  - ⚠️ À vérifier : lecture du son d'un titre par l'API d'AzuraCast, effet réel des points à l'antenne, cumul avec AutoCue.
  - Transmettre l'intro et l'outro à AntennaLive modifie un autre dépôt : hors de cette étape.

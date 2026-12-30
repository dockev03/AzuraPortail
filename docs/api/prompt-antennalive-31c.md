# Prompt : envoyer une émission enregistrée au portail depuis AntennaLive (étape 31c)

À coller dans une session sur le dépôt AntennaLive, avec deux fichiers joints : `docs/api/studio-v1.openapi.json` et `docs/api/studio-v1.md`. Le portail sert ces routes depuis l'étape 18c.

---
Tu travailles sur AntennaLive, étape 31c (ENR-04, ENR-05). Lis `AGENTS.md` et applique sa méthode : plan court d'abord, puis attends mon accord. L'animateur enregistre une émission hors antenne, en une ou plusieurs parties. AntennaLive doit l'envoyer au portail pour un créneau « enregistré », puis montrer ce qu'elle devient, jusqu'à la preuve de diffusion.

**Contrat.** Les fichiers joints remplacent la copie de `docs/api/`. L'OpenAPI fait foi. Nouveauté : les routes `/recordings`, section « Émissions enregistrées ». La version reste 1. Signale toute incohérence au lieu de l'interpréter. L'ancienne proposition `docs/api/studio-v1-enregistrements.md` est remplacée : supprime-la et ne code rien dessus.

**Ce qui change par rapport à la proposition**
- Le créneau se choisit dans `GET /recordings` et se désigne par `date` et `blockKey`. Il n'y a plus de `rundownId` : un conducteur n'existe que s'il a été ouvert dans le portail.
- `status` ne dit que l'état des fichiers. L'antenne est dans `air` (`aired`, `partial`, `missed` et les états d'avant).
- État, problèmes et preuve existent aussi par partie. Un son muet est un avertissement, pas un refus.
- `afterPosition` peut valoir -1 : écran avant la première partie. Les écrans vont à la coupure la plus proche de leur heure, pas dans l'ordre. Une liste vide plus de 48 h avant ne veut pas dire « aucun écran ».
- Ouvrir un envoi se fait sans corps et ne rend pas d'identifiant : les routes désignent la partie.
- `upload_mismatch` : le fichier reçu n'est pas celui déclaré, il faut tout renvoyer.

**Attendu**
- **Choix du créneau** : liste des créneaux, heure de la station, heure limite (`frozenAt`) bien visible. Créneau figé ou parti de la grille : pas de choix possible.
- **Créneau déjà pris** (409 `slot_taken`) : dire par quoi, d'après `GET /recordings`, et demander confirmation avant de renvoyer avec `replaces`. Jamais de remplacement automatique.
- **File d'envoi sur disque** : `recordingId`, `partId`, `sha256` et corps déclaré sont écrits avant le premier appel. Elle reprend après un redémarrage, une coupure ou une nouvelle association, sans créer de nouveaux identifiants. Toujours repartir du `received` rendu par `POST …/upload`.
- **Portail d'adresse différente** : demander confirmation avant d'envoyer, comme pour les passages.
- **Priorité à l'antenne** : pendant un direct, l'envoi se met en pause ou se limite, selon ce que tu proposes. Il ne gêne jamais le plan, les passages ni la lecture. Calcul des empreintes et lecture du fichier hors du thread audio et de l'interface.
- **Titres** : liste relevée pendant l'enregistrement, avec `offsetMs` depuis le début du fichier envoyé, durée entendue et ISRC s'il est connu. Une coupe au montage décale les titres suivants. Aucun son publicitaire dans une partie.
- **Coupures** : l'animateur marque les parties suivies d'une coupure pub (`adBreakAfter`).
- **Changement après envoi** : un corps différent remplace aussi ce que l'équipe a modifié dans le portail. Le dire avant d'envoyer. Seuls les fichiers changés repartent.
- **404 sur une émission déjà déclarée** : elle a été supprimée dans le portail. Arrêter l'envoi, le dire, ne pas la recréer sans demander.
- **Erreurs définitives** (400, 409 `recording_frozen`, `recording_slot_gone`, `show_inactive`) : arrêter, garder les fichiers, l'expliquer simplement. Tout le reste (401, 429, 5xx, 507, coupure) est réessayé avec une attente croissante.
- **Suivi** : avancement de l'envoi, analyse, problèmes, heure prévue de chaque partie, écrans placés ou non, puis diffusé, en partie ou manqué. « Diffusé » vient du portail, jamais de l'heure. Une valeur inconnue s'affiche de façon générique.
- **Rythme** : `GET /recordings/{id}` toutes les 10 s pendant l'envoi et l'analyse, 60 s sinon, avec `If-None-Match`. Plus rien une fois `aired`, `partial` ou `missed`.
- **Fichiers locaux** : gardés au moins jusqu'à `aired`, `partial` ou `missed`, et tant qu'une partie est `rejected`, puis selon le réglage du studio.

**Tests attendus**
- Coupure au milieu d'un morceau, redémarrage, nouvelle association : reprise au bon endroit, un seul envoi.
- Réponse perdue sur la déclaration et sur la fin d'envoi : le renvoi est sans effet.
- `slot_taken` refusé puis accepté par l'animateur, gel pendant l'envoi, `upload_mismatch`, 404 après suppression.
- Fichier local modifié ou disparu entre la déclaration et l'envoi.
- Affichage de chaque valeur de `status` et de `air`, d'un écran à -1 et d'un écran non placé.
- Changement d'heure : heures affichées justes pour un créneau de la nuit concernée.

**Hors périmètre** : le portail, le plugin AzuraCast, l'enregistrement lui-même s'il est déjà livré. À la fin, essaie contre un portail de test et dis ce qui a été vérifié pour de vrai et ce qui ne l'a pas été.

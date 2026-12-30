# Contrat : plugin AzuraCast `azuraportail`

Version 1. Le portail appelle le plugin, jamais l'inverse. Préfixe : `/api/station/{station_id}/portail`. Authentification `X-API-Key` d'AzuraCast, permission ajoutée par le plugin : `manage portail playout`.

| Route | Rôle |
|---|---|
| `GET /health` | Version du plugin et d'AzuraCast, révision du plan, capacités |
| `PUT /plan` | Remplace le plan de la fenêtre indiquée |
| `PUT /plan/items/{id}` | Ajoute ou remplace un élément (urgence) |
| `DELETE /plan/items/{id}` | Annule un élément non commencé |
| `GET /plays?after={cursor}&limit=500` | Passages réels, y compris non visibles |
| `GET /queue` | File de l'AutoDJ, en lecture seule (plugin 0.4.0) |
| `POST /audience` | Audience de périodes passées, totaux sans IP (plugin 0.8.0) |

## Réponses et erreurs
- Bornes des corps : plan et élément 5 Mo (413 `plan_too_large`), 5000 éléments par plan, 500 médias par élément, identifiant de média de 64 caractères (400 `invalid_plan`) ; audience 256 Ko (400 `invalid_windows`).
- `GET /health` : `{ "pluginVersion": "0.12.0", "azuracastVersion": "0.24.3", "planRevision": 1842, "capabilities": ["plan", "plays", "strict", "items", "queue", "audience", "voice_track", "voice_chain", "show", "recorded_show"], "autoCue": false, "audience": { "level": "all", "keepDays": 60 }, "shows": [ { "itemId": "0194f3c2-7b1e-7c4a-9d57-1f0f6f1b2a10", "state": "open" } ] }`. `autoCue` (plugin 0.7.0) dit si AutoCue est actif sur la station : le droit `Media` ne permet pas de le lire. `audience` (plugin 0.8.0) donne les réglages `analytics` et `history_keep_days` d'AzuraCast, que le compte du portail ne peut pas lire. Les capacités `voice_track` et `voice_chain` (plugin 0.9.0) sont annoncées pour une station AutoDJ sur une version AzuraCast vérifiée. `show` et `shows` (plugin 0.11.0) : voir [Émission voice-trackée](#émission-voice-trackée-vt-08-plugin-0110). `recorded_show` (plugin 0.12.0) : voir [Émission enregistrée](#émission-enregistrée-pad-04-plugin-0120).
- `PUT` et `DELETE` réussis : statut 2xx, corps ignoré.
- Refus : `{ "code": "unknown_media", "message": "...", "media": ["..."] }`. `code` est un texte stable, `media` ne sert qu'à `unknown_media`.
- Corps mal formé : 400 `invalid_plan`.

## `GET /queue`
Les titres pas encore à l'antenne, dans l'ordre de passage, 10 au plus. Le titre en cours n'y est pas. La route ne modifie rien : elle évite de donner au compte du portail le droit `Broadcasting` d'AzuraCast, qui permet aussi de vider la file (ADR-35).

```json
{ "items": [ { "title": "Titre", "artist": "Artiste", "expectedAt": "2027-01-11T06:20:00Z", "durationSeconds": 215, "planItemId": null } ] }
```

- `expectedAt` est l'estimation d'AzuraCast, jamais une preuve. `planItemId` désigne l'élément du plan dont vient le son, sinon `null`.
- Vérifié sur la 0.24.3 le 24/12/2026 : avec la longueur de file d'origine (3), 4 titres sont annoncés, dont ceux déjà remis à Liquidsoap. Un élément inséré porte bien son identifiant.
- **Ne pas allonger la file** (`autodj_queue_length`) pour en voir davantage : les éléments du plan seraient choisis d'autant plus tôt.

## `POST /audience`
Totaux calculés dans AzuraCast sur les périodes demandées (PIL-06, ADR-63). `POST` pour la taille du corps : la route ne modifie rien. **Aucune IP, aucun agent brut, aucune empreinte dans la réponse.**

```json
{ "windows": [ { "from": "2026-11-04T06:00:00Z", "to": "2026-11-04T07:00:00Z" } ] }
```
```json
{
  "keepDays": 60,
  "since": "2026-10-28T03:12:09Z",
  "totals": { "listeners": 5, "connections": 8, "seconds": 3600 },
  "bots": { "listeners": 1, "connections": 1, "seconds": 3600 },
  "breakdown": [
    { "dimension": "city", "country": "FR", "region": "Normandy", "value": "Caen", "listeners": 4, "connections": 7, "seconds": 3000 }
  ]
}
```
- `windows` : 1 à 2000 périodes triées, sans chevauchement, fin exclue, 32 jours au plus en tout, avec décalage horaire. Sinon 400 `invalid_windows`.
- Un auditeur présent sur plusieurs périodes compte **une fois** ; ses écoutes sont coupées aux bornes. Un auditeur est un couple adresse et agent, tous montages confondus.
- `totals` et `breakdown` excluent les robots, sauf la dimension `bot`. L'enregistreur de l'archive est un robot.
- `dimension` : `country`, `region` (avec `country`), `city` (avec `country` et `region`), `device` (`mobile`, `desktop`, `player`), `os`, `client` (sans version), `bot`. `value` vide : inconnu.
- `since` : plus ancienne écoute encore gardée, `null` s'il n'y en a aucune. À comparer aux périodes demandées avant de croire un zéro.
- `analytics` autre que `all` : 409 `audience_disabled`, jamais un zéro.

## `PUT /plan/items/{id}` et `DELETE`
Le corps du `PUT` est un élément de `items`, avec le même `id` que l'adresse. Ces deux routes ne changent pas la révision du plan. Annuler un élément inconnu : 404 `not_found`.
- **Urgence** : `PUT` d'un élément `strict` dont `dueAt` est maintenant. Il passe à la minute suivante, sauf direct ou autre élément strict en cours.
- **Annulation** : possible tant qu'aucun son n'est remis à Liquidsoap, sinon 409 `item_started`. L'antenne n'est jamais coupée pour annuler.
- Le portail reporte l'élément dans le plan suivant : absent d'un `PUT /plan` dont la fenêtre le couvre, il est retiré s'il n'a pas commencé.

## `PUT /plan`
```json
{
  "version": 1,
  "revision": 1842,
  "from": "2027-01-11T05:00:00Z",
  "to": "2027-01-13T05:00:00Z",
  "items": [
    {
      "id": "0194f3c2-7b1e-7c4a-9d57-1f0f6f1b2a10",
      "kind": "ad_break",
      "dueAt": "2027-01-11T06:20:00Z",
      "windowEnd": "2027-01-11T06:35:00Z",
      "mode": "soft",
      "priority": 80,
      "media": ["a1b2c3d4e5f6a7b8c9d0e1f2", "b2c3d4e5f6a7b8c9d0e1f2a3"]
    }
  ]
}
```
- `kind` : `ad_break`, `segment`, `fallback`, `clock`, `voice_track`, `show`. `mode` : `soft`, `strict`.
- `media` : identifiants uniques AzuraCast (`unique_id`), dans l'ordre.
- Une révision plus ancienne ou égale avec un contenu différent : 409 `stale_revision`.
- Même révision et même contenu : succès sans effet.
- Média inconnu : 422 `unknown_media` avec la liste. **Le plan entier est refusé**, l'ancien reste actif. Exception : les sons d'une émission (`show`) ne sont pas contrôlés, un son absent est sauté.
- Un élément déjà commencé n'est jamais modifié : 409 `item_started`. « Commencé » : un de ses sons est remis à Liquidsoap, jusqu'à trois titres avant de passer. Absent du nouveau plan, il est conservé.
- Un élément inchangé garde sa place dans la file. Un élément modifié ou absent, dans la fenêtre et non commencé, est retiré de la file.
- La révision est propre à chaque station.

## `GET /plays`
```json
{
  "cursor": "918233",
  "plays": [
    {
      "historyId": 918233,
      "planItemId": "0194f3c2-7b1e-7c4a-9d57-1f0f6f1b2a10",
      "mediaPosition": 1,
      "mediaId": "b2c3d4e5f6a7b8c9d0e1f2a3",
      "startedAt": "2027-01-11T06:21:14Z",
      "endedAt": "2027-01-11T06:21:44Z",
      "listeners": 37,
      "live": false
    }
  ]
}
```
`planItemId` et `mediaPosition` sont nuls pour un titre choisi par l'AutoDJ. `mediaPosition` commence à 0. `cursor` est celui à renvoyer dans `after` ; sans nouveau passage, il ne change pas. Un passage en cours a `endedAt` nul : il n'est livré qu'une fois terminé.

`mediaId` est nul pour un titre du direct ou un fichier supprimé, `listeners` si AzuraCast ne le connaît pas.

**Passage coupé par un direct** : `endedAt` est l'heure de connexion de l'animateur, environ 5 s avant la bascule réelle. On sous-compte un peu, on ne déclare jamais trop. Un passage commencé entre la connexion et la bascule a `endedAt` égal à `startedAt` et `live` vrai.

## Fonctionnement attendu
1. Écouteur `BuildQueue` de priorité supérieure à celui d'AzuraCast.
2. File normale : si l'heure de passage attendue atteint `dueAt` d'un élément souple non consommé, dans sa fenêtre, rendre tous ses médias en une fois.
3. Élément strict : une tâche du plugin l'envoie chaque minute dans la file d'interruption, dans sa fenêtre, jamais pendant un direct ni pendant un autre élément strict (ADR-26). Il attend sinon la minute suivante. Un son présenté à Liquidsoap est tenu pour envoyé même si la réponse se perd : manqué plutôt que doublé.
4. Aucun élément dû : ne rien faire, AzuraCast continue normalement.
5. **Toute exception est interceptée et journalisée.** Le plugin ne peut pas empêcher l'AutoDJ de choisir un titre.
6. Tables propres au plugin, préfixe `portail_`, migrations par `BuildMigrationConfigurationArray`. Aucune table d'AzuraCast modifiée.

## Constats sur une vraie instance (0.24.3, étape 02a-1)
- Un plugin est un dossier de `plugins/` avec un `events.php` ; l'espace de noms `Plugin\` n'est pas chargé par AzuraCast, le plugin porte son chargeur.
- **Les routes sont mises en cache** (`app_routes.cache.php`, en production) : un gestionnaire de route doit être une **classe**, jamais une fonction anonyme, et la fonction de groupe ne doit pas être `static`. Vider ce cache et redémarrer `php-fpm` à l'installation et à la mise à jour du plugin.
- Il faut ajouter à la main `InjectSession`, `ApiAuth`, `Module\Api`, `GetStation`, `RequireStation` et `Permissions` sur le groupe de routes.
- Clé absente ou fausse : **403**, comme l'API native.
- Les migrations du plugin passent avec celles d'AzuraCast (`azuracast:setup:migrate`), dans la table `app_migrations`.

### Constats sur `plays` (0.24.3, étape 02a-2)
- Source : table `song_history`. Dates en UTC avec microsecondes (le contrat n'expose que les secondes). Média : `media_id` vers `station_media.unique_id` ; nul si le fichier a été supprimé.
- Les titres de playlist en mode jingle sont dans l'historique avec `is_visible = 0` : ils sont livrés.
- Un passage se referme quand le suivant commence : `endedAt` n'est pas `startedAt` plus la durée du son.
- **Ligne jamais refermée** : après un redémarrage de la station, une ligne est restée sans fin alors que d'autres ont suivi. Seule la dernière ligne de la station peut être « en cours » ; une ligne plus ancienne sans fin est écartée (jamais livrée, jamais devinée) et ne bloque pas le curseur.
- `listeners` : `unique_listeners`, à défaut `listeners_start`, à défaut nul. `live` : `streamer_id` non nul.
- Constat du 26/12/2026 (points de repère, ADR-58) : un titre de 40 s avec entrée 5, sortie 35 et enchaînement 30 reste 25 s dans l'historique (d'une ligne à la suivante) ; sans enchaînement (entrée 5, sortie 30), 23 s, le fondu en retirant 2 ; sans repère, 36 à 37 s. La durée réelle se lit donc sur les lignes, jamais dans le champ `duration`.
- Constat du 26/12/2026 : `unique_listeners` ne compte que les connexions **terminées** pendant le titre (un auditeur resté connecté n'y est pas). Le portail n'affiche donc plus `listeners` et s'appuie sur ses relevés (ADR-59). `listeners.current` de « now playing » compte les connexions, enregistreur compris pour 1.
- `limit` : 500 par défaut et au plus ; `after` illisible : 400 `invalid_cursor`.
- Direct vérifié à l'étape 03a : voir ci-dessous.

### Constats sur le plan (0.24.3, étape 03a)
- **Rattachement** : `station_queue.timestamp_played` précède `song_history.timestamp_start` de moins de 10 ms, car la ligne de file (`sq_id`) fait l'aller-retour par Liquidsoap. Le plugin garde la ligne de file de chaque son dans `portail_plan_queue`, puis fige le numéro d'historique (même son, 2 s au plus, le plus proche). Deux passages proches du même son sont distingués.
- **Direct** : AzuraCast ne referme la ligne en cours qu'au retour de l'AutoDJ. Un spot coupé après 6 s y dure tout le direct, et sans `streamer_id` s'il a commencé avant la connexion. D'où la correction de `endedAt` par `station_streamer_broadcasts`.
- **Reste d'un élément coupé** : il n'est pas perdu, il passe après le direct. Le plugin retire chaque minute les sons dont la fenêtre est passée, sauf ceux déjà remis à Liquidsoap (trois constatés).
- **Doublon** : AzuraCast compare **titre et artiste**, pas le fichier. Le second de deux passages consécutifs n'est pas dans l'historique. Le plugin repousse d'un tour un élément qui commence par le titre précédent ; à l'intérieur d'un élément, c'est au portail de l'éviter et de donner un titre propre à chaque son.
- **Fondu** : trois secondes de recouvrement par défaut entre deux sons. Les sons du plan sont annotés sans fondu et joués en entier, points de repère d'AzuraCast ignorés, sauf ceux de type `clock` depuis le plugin 0.5.0 (voir plus bas). La musique qui précède garde le sien.
- **Délai** : le choix se fait environ quatre titres à l'avance avec une file de 3. Avec des titres de 3 min 30, compter 10 à 15 min (extrapolé) : un élément envoyé plus tard passe en retard, ou jamais si sa fenêtre est trop courte.

### Constats sur l'heure stricte (0.24.3, étape 03b)
- **Précision** : la tâche passe à la seconde 0, le son strict est à l'antenne 1,5 s après la minute environ.
- **Reprise** : la musique coupée **reprend où elle en était** après le strict. Elle a alors deux lignes d'historique pour une seule ligne de file, dont `timestamp_played` est réécrit. Un spot souple coupé puis repris donne donc deux passages, dont un seul au plus porte `planItemId`.
- **Perte de sons souples** : quand un son strict commence, AzuraCast marque « joués » (`is_played`, `sent_to_autodj`) tous les sons dont `timestamp_cued` est antérieur, y compris ceux **jamais remis à Liquidsoap**. Deux spots d'un écran souple ont été perdus ainsi. Parade du plugin, vérifiée : antidater `timestamp_cued` des seules lignes strictes, après l'annotation d'AzuraCast.
- **`is_played` ne prouve rien** : AzuraCast le met à 1 dès l'envoi d'un son strict. Seul l'historique prouve.
- **Direct** : un son strict n'interrompt pas l'animateur, il attend et passe **après** le direct, en retard. Le plugin n'envoie donc rien pendant un direct. Limite connue : si le direct commence au milieu d'un élément strict, ses sons restants passent après le direct.
- **Strict sur strict** : le second attend la fin du premier. Tant que la file stricte n'est pas vide, la tâche d'AzuraCast n'envoie rien et repasse à la minute suivante.

### Constats sur les sons déjà remis à Liquidsoap (0.24.3)
- **File normale** : deux sons en plus de celui à l'antenne. Aucun retrait à l'unité. Seule commande : `next_song.flush_and_skip`, qui vide la file **et coupe le titre en cours**.
- **File stricte** : `interrupting_requests.remove <rid>` vide **toute** la file en attente, pas seulement le son visé (trois essais sur trois). Le son à l'antenne continue. `interrupting_requests.flush_and_skip` coupe aussi le son à l'antenne, puis la musique reprend.

### Constats sur les écrans publicitaires (0.24.3, étape 07d)
- Écran souple de quatre sons (4, 12, 15 et 4 s) prévu à 00:18:00 : à l'antenne à 00:18:07, à la fin du titre en cours, d'un seul bloc et sans trou. Chaque spot est prouvé à sa durée exacte.
- Campagne mise en pause 8 s avant l'heure : l'écran était déjà remis à Liquidsoap (409 `item_started`). Il est passé entier et le portail le dit.
- Écran strict prévu à 00:22:00 : premier son à 00:22:01. Un spot de 12 s y est lu 11 s, à cause de l'arrondi à la seconde : d'où la marge de l'ADR-44.

### Constats sur les écrans pendant un direct (0.24.3, étape 07e)
- `DELETE /plan/items/{id}` pendant un direct : 204 pour un élément prévu, et pour un élément en file mais pas encore remis à Liquidsoap (ses lignes de file partent aussi). 409 `item_started` s'il est remis à Liquidsoap, même si aucun de ses sons n'a été entendu.
- Cet élément est bien passé après le direct, ses deux sons prouvés : le studio ne doit pas le jouer.

### Constats sur les horloges (0.24.3, étape 10c)
Mesurés avec des titres de 20 s et une file de 3.
- **Un élément par titre, tous dus dès le début de l'heure**, à une seconde d'écart pour fixer l'ordre : ils s'enchaînent sans titre étranger. Dus chacun à leur heure estimée, un titre de l'AutoDJ se glisse entre deux.
- **Écran ou chronique au milieu** : plus prioritaire, il passe à la fin du titre en cours, puis l'horloge reprend où elle en était. Une heure envoyée en un seul élément retardait l'écran jusqu'à la fin du bloc.
- **Changement d'heure** : `windowEnd` passé, les titres restants expirent et l'heure suivante commence à la fin du titre en cours. Rien n'est coupé.
- **Direct** : l'horloge reprend juste après.
- **Plan épuisé, ou plan illisible dans le plugin** : l'AutoDJ prend le titre suivant, sans blanc.
- **Heure envoyée en retard** : elle commence après les titres déjà en file, quatre environ.
- **Fondus** : avec le plugin 0.4.0, les titres `clock` étaient joués sans fondu (20 s entre deux débuts, contre 17 s pour l'AutoDJ). Depuis la 0.5.0, ils gardent les fondus et les points de repère d'AzuraCast ; les autres types restent joués en entier.
- **Volume** : un plan de 9 719 éléments (48 h de titres de 20 s) est accepté en un `PUT`. Une station ordinaire en compte environ 900.

### Essai préalable sur les interventions H24 (0.24.3, Liquidsoap 2.4.7, étape 13a)

Station de test isolée avec deux sons H24 de 24 s et une intervention de 7 s. Pendant un titre H24, placer l'intervention dans la file `requests` de Liquidsoap, puis connecter un animateur. Relever l'identifiant de la requête avant et pendant le direct, puis vérifier le titre courant et l'historique AzuraCast au retour en H24.

| Action pendant le direct | Observation |
|---|---|
| Aucune | L'intervention est visible dans la file pendant le direct et apparaît dans l'historique après le retour en H24. |
| `requests.remove <rid>` | La requête a déjà disparu de la file. La commande répond `Done.` et l'intervention apparaît dans l'historique au retour. |
| `requests.flush_and_skip` | La file est déjà vide. La commande répond `Done.` et l'intervention devient le titre courant au retour. |

Une file vide ou une réponse `Done.` ne suffit donc pas à établir qu'une intervention prête à jouer a été annulée.

### Interventions H24 (VT-01, VT-02)

- Un élément `kind: "voice_track"` contient une voix, ou un titre, une voix et un titre (voir plus bas), en mode `soft`. Le portail transmet ces éléments lorsque le plugin annonce la capacité `voice_track`. Ils sont absents du plan et des alertes du studio.
- La programmation crée les occurrences en heure locale et les prépare dans le plan des 48 heures. Une occurrence se joue à une transition H24, dans les cinq minutes après l'heure prévue et avant la fin de validité.
- Une heure stricte a la priorité sur les interventions. Si elle coupe une intervention en cours, celle-ci reste interrompue. Vérifié sur Liquidsoap 2.4.7 : titre H24, intervention, heure stricte, reprise du H24 sans rejouer la voix.
- Le plugin exclut les occurrences dont l'heure prévue chevauche un direct AzuraCast. Après l'armement, une prise d'antenne invalide définitivement la source associée, même si le son est déjà prêt. Une réponse Liquidsoap incertaine consomme l'occurrence pour éviter un doublon. Le journal de passages reste la preuve.
- Vérifié sur AzuraCast 0.24.3 et Liquidsoap 2.4.7 avec deux titres H24 de test. L'intervention prévue en H24 est passée et son historique est rattaché à l'identifiant du plan. Une intervention armée avant le direct et une intervention prévue pendant le direct sont absentes du flux et des preuves au retour en H24.
- Après installation du plugin 0.6.0, redémarrer les stations concernées pour générer la source dédiée dans leur configuration Liquidsoap.

### Essai de superposition (0.24.3, Liquidsoap 2.4.7, étape 13b)

Station de test isolée, le 27/12/2026. Chaque son est une fréquence pure (titres de 12 s, voix de 5 s) ; le flux Icecast est enregistré puis mesuré par tranches de 0,1 s. Le son sorti fait foi, pas les réponses de Liquidsoap. Le script passe par `WriteLiquidsoapConfiguration`, sans toucher au cœur.

| Essai | Observation |
|---|---|
| Titre, voix, titre à la suite | Ordre exact, aucun titre intercalé, aucun blanc entre les trois. Trois lignes d'historique, aux durées réelles |
| Voix par-dessus la fin et l'intro, musique baissée de 12 dB | **Possible.** Voix 3 s sur la fin du premier titre et 2 s sur le début du second, baisse mesurée sur les deux |
| Historique pendant la superposition | Trois lignes, mais **raccourcies** : AzuraCast ferme une ligne quand la suivante s'ouvre. Premier titre : 8,9 s pour 12 s. Voix : 3 s pour 5 s. Second titre : entier |
| Direct pendant le premier titre, la voix, le second titre, ou la superposition | Le son en cours s'arrête, l'AutoDJ reprend environ 4 s, puis le direct. Rien de l'enchaînement ne revient après |
| Voix introuvable | Réponse `unavailable`, l'AutoDJ continue sans blanc |
| Superposition refusée, puis envoi à la suite dans la foulée | Les trois sons passent à la suite, sans blanc |
| Heure stricte pendant le second titre | Elle le coupe. L'enchaînement ne reprend pas |
| Écran souple dû pendant l'enchaînement | Il attend : l'enchaînement n'est pas coupé |

- **Métadonnées** : `add` ne transmet que celles de sa première source. Celles de la voix doivent être réinsérées (`insert_metadata`), sinon la voix n'a pas de ligne d'historique.
- **Départ** : la marque de début d'un mélange n'arrive pas toujours. Le suivi s'accroche au premier son, pas au mélange.
- **Retour à l'AutoDJ** : le titre suivant garde son fondu d'entrée. Il est sous -50 dB pendant 0,3 s.
- **Pour 13d** : une voix superposée serait jugée « partielle » avec la règle actuelle, sa ligne d'historique étant plus courte qu'elle. Il faudra une règle de preuve propre à la superposition.

### Enchaînement choisi (VT-03, plugin 0.9.0)

- `media` contient trois identifiants : titre, voix, titre. `mix`, facultatif (plugin 0.10.0), demande la superposition : voir plus bas. Un plugin sans `voice_chain` refuserait le plan entier : le portail ne lui envoie pas l'élément, marqué `voice_track_unavailable`.
- Les trois sons sont préparés avant le départ. Un son absent d'AzuraCast ou illisible : rien ne part, et le plugin réessaie chaque minute jusqu'à `windowEnd`. La voix ne passe jamais contre un autre titre.
- L'enchaînement passe par la source dédiée des interventions : mêmes règles pour le direct, l'heure stricte et l'heure prévue. Coupé, il ne reprend pas.
- Les titres gardent leur entrée et leur sortie. Sans `mix`, il n'y a pas de fondu entre les trois sons. La voix est jouée en entier.
- Chaque son a sa ligne dans `/plays`, avec `planItemId` et `mediaPosition` de 0 à 2.
- Vérifié de bout en bout sur la 0.24.3 par `PUT /plan/items/{id}` : trois sons à la suite, trois preuves rattachées. Direct pendant la voix : deux preuves, le second titre n'est jamais passé. Titre supprimé d'AzuraCast 12 s avant la minute de départ : rien n'est passé, pas même la voix, et l'AutoDJ a continué sans blanc.
- **AutoCue activé** (titres de 210 s jamais analysés) : l'analyse prend environ 3 s par titre avant le départ, puis les silences de début sont coupés. Le délai de préparation est celui d'AzuraCast (20 s par son).
- **Volume** : la source des interventions est placée après la correction de volume de l'AutoDJ. Sans traitement, un titre choisi sortait 12 dB trop bas avec AutoCue. Le plugin applique donc `azuracast.apply_amplify` à cette source ; mesuré ensuite au même niveau que l'AutoDJ. Vaut aussi pour une voix seule.
- Pas testé : serveur lent ou titre très long, dont l'analyse dépasserait 20 s. L'élément serait alors manqué et signalé, sans blanc.
- Après installation du plugin 0.9.0, redémarrer les stations pour générer la nouvelle configuration Liquidsoap.

### Enchaînement superposé (VT-05, plugin 0.10.0)

```json
{ "kind": "voice_track", "media": ["titre", "voix", "titre"], "mix": { "voiceLeadMs": 3000, "nextLeadMs": 2000, "musicDuckDb": -12 } }
```
- `voiceLeadMs` : avance de la voix sur la fin du premier titre. `nextLeadMs` : avance du titre suivant sur la fin de la voix. `musicDuckDb` : de -24 à 0, rampes de 0,5 s avant et après la voix, linéaires en décibels.
- Facultatif. Mal formé ou sur un élément sans enchaînement, il est ignoré : le plan n'est jamais refusé pour lui. Un plugin 0.9.0 l'ignore (vérifié).
- Superposition impossible au moment de jouer (durée inconnue, avance plus longue que le titre) : les trois sons à la suite. Station non redémarrée après la mise à jour : même repli, avec un avertissement.
- `/plays` rend trois lignes, chacune fermée au départ de la suivante. Une voix partie en même temps que le titre suivant a une ligne de durée nulle, placée avant lui.

Constats du 27/12/2026 sur la 0.24.3, mesurés sur la sortie de Liquidsoap (titres de 12 s, voix de 5 s en fréquences pures, avance 3 s et 2 s, -12 dB) :

| Essai | Observation |
|---|---|
| Superposition | Voix à 9,00 s, titre suivant à 12,05 s, aucun blanc. Baisse de 12 dB, courbe à 0,4 dB et moins de 0,1 s de `voice-mix.ts`. Lignes de 9 s, 3 s, 12 s |
| Repères saisis (entrée 2, sortie 10) | 8 s jouées, voix 3 s avant la sortie. Lignes de 5 s, 3 s, 12 s |
| AutoCue, silences de 2 et 3 s | 12,8 s jouées sur 17, voix 3 s avant la fin réelle |
| Voix sur toute l'intro (avance 0) | Voix et titre suivant partent ensemble. Ligne de la voix de durée nulle |
| Avance plus longue que le titre | À la suite, sans blanc |
| Direct, puis heure stricte, pendant le mélange | Tout s'arrête, rien ne revient |

- **`sequence` dans un mélange** : une séquence des deux titres, additionnée à la voix, écartait le premier titre, pas encore prêt au premier instant. Chaque son est donc décalé par son propre silence.
- **Mesure** : le flux Icecast capté par `ffmpeg` était troué dans ce conteneur. La mesure porte sur un `output.file` ajouté à la station d'essai.

## Essai préalable sur l'émission voice-trackée (0.24.3, Liquidsoap 2.4.7, étape 17a)

Station de test isolée, le 28/12/2026. Fréquences pures (titres de 20 s, voix de 5 s, écran de 8 s), sortie mesurée par tranches de 0,1 s sur un `output.file`, preuves relues par `/plays`. Dans la copie d'essai seulement, le plugin acceptait une intervention de plus de 3 sons. Prototypes : [essai-17a.liq](essai-17a.liq).

| Essai | Observation |
|---|---|
| **A, une seule suite** (commande `chain` actuelle) de 12 sons | Ordre exact, aucun blanc, 12 preuves sur 12 |
| Suite de 60 puis de 200 sons, sans AutoCue | Commande acceptée, départ 7 s après l'heure prévue |
| Suite de 40 titres de 210 s, AutoCue actif | Départ à 20 s. **Non probant** : les titres annotés comme des sons entiers ne sont sans doute pas analysés. L'essai 13b donne environ 3 s d'analyse par titre |
| Écran **souple** pendant la suite | Il attend la fin de la suite, puis les titres déjà dans la file (ici 50 s de plus) |
| Écran **strict** pendant la suite | Il coupe ; la fin de la suite est **perdue** |
| Direct pendant la suite | Tout s'arrête, rien ne revient |
| Redémarrage de la station à +40 s | La suite n'est pas reprise |
| **B, blocs** titre-voix-titre, écran souple entre deux blocs | Un titre de l'AutoDJ s'intercale entre les blocs, et l'écran passe **après** le second bloc |
| Plusieurs voix superposées (titre, voix, titre, voix, titre, voix, titre), prototype `multi` | Avances de 3 s et 2 s tenues, aucun blanc, 7 lignes d'historique |
| **C, son par son** (`request.dynamic`), 6 sons | Ordre exact, aucun blanc, 6 preuves sur 6 |
| C, écran strict pendant la suite | L'écran passe à l'heure, puis l'émission **reprend au milieu du son coupé**, sans titre intercalé ni son perdu |
| C, direct | Tout s'arrête, rien ne revient |

**Non essayé** : C avec superposition, C avec un écran souple (la source ne rend pas la main entre deux sons : il attendrait comme en A), reprise après redémarrage, AutoCue sur une longue suite, preuve d'un écran placé dans la suite, durée réelle de 2 h.

## Émission voice-trackée (VT-08, plugin 0.11.0)

```json
{
  "id": "0194f3c2-7b1e-7c4a-9d57-1f0f6f1b2a10",
  "kind": "show",
  "dueAt": "2027-01-11T06:00:00Z",
  "windowEnd": "2027-01-11T07:00:00Z",
  "mode": "soft",
  "priority": 30,
  "media": ["titre", "voix", "titre", "titre"],
  "voices": [ { "position": 1, "mix": { "voiceLeadMs": 3000, "nextLeadMs": 2000, "musicDuckDb": -12 } } ]
}
```
- `dueAt` et `windowEnd` : début et fin du créneau. `mode` : toujours `soft`. `voices` : position de chaque voix, toujours entre deux titres ; `mix` nul ou absent : à la suite. Liste mal formée : 400 `invalid_plan`.
- Un plugin sans `show` refuserait le plan entier : le portail ne lui envoie pas l'élément, marqué `show_unavailable`, et l'AutoDJ garde le créneau.
- **Départ** : à la fin du titre en cours à `dueAt`. **Fin** : le titre en cours à `windowEnd` se termine, puis l'AutoDJ reprend. Le reste de la liste ne passe pas.
- **Son par son** : le plugin tient deux à trois sons d'avance dans une source Liquidsoap dédiée. Une voix part avec le titre qui la suit, et seulement si le titre d'avant vient d'être accepté. Son absent ou illisible : il est sauté, avec sa voix.
- **Écrans et chroniques souples** : ils restent des éléments du plan, avec leur propre identifiant. Le plugin les place à la première jonction sans voix. Si leur fenêtre se ferme avant, ils passent juste après une voix, et le titre suivant démarre sans superposition.
- **Heure stricte** : elle suspend l'émission, qui reprend au milieu du son coupé. Le journal a alors deux lignes pour ce son, la première sans `planItemId` ; la preuve les additionne.
- **Direct** : l'émission s'arrête pour de bon, même s'il a commencé avant elle et déborde sur son début.
- **Redémarrage de la station** : l'émission reprend au premier son pas encore commencé. Le son coupé est perdu, jamais rejoué.
- **Interventions H24** (`voice_track`) dues pendant l'émission : elles ne partent pas.
- **Panne** : plus de réponse du plugin, liste vide ou script absent, la source n'a plus rien à jouer et l'AutoDJ reprend.
- `shows` de `health` donne l'état des émissions de la veille au lendemain : `waiting` (pas commencée), `open` (prise en charge, trois minutes avant l'heure), `live` (arrêtée par un direct), `unavailable` (commande absente : station à redémarrer), `ended`. C'est un état, jamais une preuve : la preuve reste `/plays`.
- Redémarrer les stations après l'installation du plugin 0.11.0, pour générer la source dédiée.

Commandes Liquidsoap, internes au plugin : `portail_show.open`, `push`, `status`, `close`.

### Constats sur une vraie instance (0.24.3, Liquidsoap 2.4.7, étape 17c)

Station de test isolée, le 28/12/2026. Fréquences pures (titres de 20 s, voix de 5 s, écran de deux sons de 4 s), sortie mesurée par tranches de 0,1 s sur un `output.file`, preuves relues par `/plays`.

| Essai | Observation |
|---|---|
| Émission de titres et de deux voix superposées, -12 dB | Ordre exact, avances tenues, baisse de 12 dB, aucun blanc, un passage par son |
| La même, AutoCue actif | Même résultat, repères d'AutoCue respectés |
| Écran souple de deux sons dû pendant titre, voix, titre | Il passe à la jonction suivante sans voix. Deux lignes à son identifiant, positions 0 et 1, puis l'émission continue |
| Écran souple dont la fenêtre se ferme avant une jonction libre | Il passe juste après la voix, prouvé ; le titre suivant démarre sans superposition |
| Heure stricte pendant une voix | L'écran passe à l'heure, la voix reprend où elle était, aucun titre étranger |
| Redémarrage de la station pendant la voix | Reprise en moins d'une minute au titre suivant. L'AutoDJ joue entre-temps |
| Direct pendant l'émission | Tout s'arrête, rien ne revient, état `live` |
| Fin de liste | L'AutoDJ reprend sans blanc, état `ended` |

- **Après l'émission**, les titres déjà dans la file de l'AutoDJ passent d'abord : un écran dû à ce moment attend.
- Le bouton « Passer au titre suivant » d'AzuraCast n'agit pas sur un son de l'émission.
- **Fin d'un direct** : environ 3 s de silence avant le retour de la musique. Mesuré à l'identique avec le plugin 0.10.0 : ce n'est pas lié à l'émission.
- **Non essayé** : émission de 2 h en durée réelle, serveur lent.

## Émission enregistrée (PAD-04, plugin 0.12.0)

Même élément `show`, sans `voices`, avec `breaks` :

```json
{
  "id": "0194f3c2-7b1e-7c4a-9d57-1f0f6f1b2a10",
  "kind": "show",
  "dueAt": "2027-01-11T06:00:00Z",
  "windowEnd": "2027-01-11T07:00:00Z",
  "mode": "soft",
  "priority": 30,
  "media": ["partie 1", "partie 2", "partie 3"],
  "breaks": [
    { "after": 0, "itemId": "0194f3c2-7b1e-7c4a-9d57-1f0f6f1b2a11", "notBefore": "2027-01-11T06:10:00Z" }
  ]
}
```
- `breaks` présent, même vide : les sons sont des **parties**, jouées en entier, sans fondu ni repère. Aucun élément souple ne passe pendant l'émission, sauf ceux de la liste. Avec `voices` : 400 `invalid_plan`.
- `after` : rang de la partie que l'élément suit, à partir de 0 ; -1 : juste avant la première. Ordre croissant.
- `itemId` : élément `soft` du même plan. Il peut passer **avant** son `dueAt`, jamais avant `notBefore` ni après son `windowEnd`. Absent, déjà passé ou hors de ces bornes : la partie suivante enchaîne.
- Capacité **`recorded_show`**. Sans elle, le portail n'envoie pas l'émission, marquée `show_unavailable`, et laisse ses écrans stricts en `strict`.
- Départ, fin, heure stricte, direct, redémarrage et panne : comme une émission voice-trackée. Une partie en cours à `windowEnd` se termine, même longtemps après.
- Aucun changement du script Liquidsoap depuis 0.11.0 : pas de redémarrage de station pour cette version.

### Constats sur une vraie instance (0.24.3, Liquidsoap 2.4.7, étape 18b)
Parties courtes (80 à 100 s), son enregistré sur le flux et analysé.
- Trois parties et deux écrans s'enchaînent dans l'ordre, sans fondu. Sur une partie, un écran et une partie, aucun blanc de plus de 0,05 s entre eux ; 0,08 s à l'entrée de l'émission. Un écran dû 20 min plus tard passe bien à sa coupure. Parties et écrans ont chacun leur ligne au journal.
- Portail absent pendant tout l'essai : l'émission et ses écrans passent quand même.
- Heure stricte au milieu d'une partie : elle passe à l'heure, puis la partie reprend au même endroit. La reprise a sa propre ligne au journal, sans `planItemId`.
- Élément souple hors des coupures : absent de l'émission, il passe après.
- Partie en cours à `windowEnd` : elle finit, la suivante ne commence pas.
- Direct pris avant la première partie, ou au milieu d'une partie : état `live`, l'émission ne revient pas. Le journal donne la durée réellement passée de la partie coupée. L'état peut rester `open` quelque temps après la fin du direct.
- AutoCue actif : même ordre, parties et écran joués en entier.
- Redémarrage pendant une partie : un titre de l'AutoDJ, puis la partie **suivante**. La partie coupée n'a aucune ligne au journal : elle est jugée non diffusée, jamais supposée.
- Envoi d'une partie de 3 h (WAV, 475 Mo) par morceaux de 2 Mo : 7 s en local, durée reconnue.

## Versions
Le plugin déclare les versions d'AzuraCast testées. Version inconnue : fonctionnement maintenu, avertissement en supervision. La CI teste la version stable et la version de développement.

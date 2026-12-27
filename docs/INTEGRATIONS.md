# Intégrations

Chacune : interface, implémentation réelle, simulateur, voyant d'état. ⚠️ = à vérifier sur une vraie instance.
Constats AzuraCast relevés dans le code du 22/12/2026 (juste après la 0.24.3). À revérifier à chaque montée de version.

## AzuraCast : API existante
Authentification `X-API-Key`, avec la clé d'un compte dédié au portail, limité à la station.

| Besoin | Route (`/api/station/{id}` en préfixe) | Droit |
|---|---|---|
| Titre en cours, auditeurs, direct | `GET /api/nowplaying/{station}` | public |
| Bibliothèque | `GET /files`, `GET` et `PUT /file/{id}` | Media |
| Envoi d'un son | `POST /files/upload` (protocole Flow.js) | Media |
| Dossiers | `POST /files/mkdir` | Media |
| Suppression | `DELETE /file/{id}` | Delete Media ⚠️ |
| Playlists et planification | `/playlists`, `/playlist/{id}` | Media |
| Historique | `GET /history?start=&end=` | Reports |

- Le portail range ses sons dans `portail/`. Il ne modifie et ne supprime rien en dehors, sauf les tags demandés par le programmateur musical.
- AntennaLive possède déjà un client AzuraCast (lecture, envoi) : s'inspirer de ses règles et de ses constats.

Constats sur la 0.24.3 (définition OpenAPI et sources publiques), pris en compte par le client :
- noms JSON en `snake_case`, instants en secondes Unix ;
- `GET /files` rend un tableau complet ; avec `per_page` et `page`, il pagine (`rows`, `total`). Le portail lit le tableau entier ;
- `POST /files/upload` suit Flow.js (champs `flow*`, fichier `file`, dossier `currentDirectory`) et ne décrit pas le média créé : le client le relit par `GET /files/list?flushCache=true&currentDirectory=` ;
- `POST /files/mkdir` attend `currentDirectory` et `name` ;
- un refus peut arriver avec un statut 2xx et `success: false`.

⚠️ À vérifier sur une vraie instance (étapes 03a et 04a) : statut HTTP d'une clé absente ou fausse, renommage éventuel des fichiers à l'envoi (le client cherche le nom envoyé), présence de tous les champs lus.

### Client du portail
`src/AzuraPortail.Infrastructure/AzuraCast/` : `IAzuraCastClient` (API publique) et `IAzuraCastPluginClient` (plugin). Configuration `AzuraCast:BaseUrl`, `AzuraCast:StationId`, `AzuraCast:ApiKey` (en variables d'environnement : `AzuraCast__ApiKey`, etc.). Les redirections ne sont pas suivies, pour ne pas transmettre la clé. Les échecs lèvent `AzuraCastException` avec un `code` stable.

### Simulateur AzuraCast
`tools/AzuraCastSimulator`, lancé par `compose.dev.yml` sur `127.0.0.1:8081`. Tout est en mémoire, aucun son n'est conservé. Clé de développement : `cle-de-developpement`.

| Commande | Corps | Effet |
|---|---|---|
| `GET /_sim/state` | | heure simulée, titre en cours, révision, direct |
| `POST /_sim/clock` | `{"speed":60,"advanceSeconds":3600}` | accélère ou avance l'horloge |
| `POST /_sim/autocue` | `{"enabled":true}` | annonce AutoCue actif, sans effet sur l'antenne simulée |
| `POST /_sim/audience` | `{"level":"no_ip","keepDays":60}` | réglage des statistiques d'AzuraCast ; autre que `all`, les écoutes sont refusées |
| `POST /_sim/live` | `{"live":true,"streamer":"Studio"}` | ouvre ou ferme un direct |
| `POST /_sim/media` | `{"path":"portail/a.mp3","lengthSeconds":20}` | ajoute un son ou change sa durée (30 s par défaut à l'envoi) |
| `POST /_sim/media/remove` | `{"path":"musique/titre-1.mp3"}` | retire un son |
| `POST /_sim/media/move` | `{"from":"…","to":"…"}` | déplace un son sur le disque : nouvel identifiant |
| `POST /_sim/failure` | `{"status":503,"delaySeconds":0}` | panne ou lenteur ; `{}` rétablit |
| `POST /_sim/stream` | `{"state":"fallback"}` | flux public `/listen/radio.mp3` (silence) : `ok`, `fallback` (titre vide) ou `down` |

Confirmé sur une vraie instance : une heure stricte n'interrompt pas un autre élément strict. Simplifications connues : aucun passage n'est relevé pendant un direct ; la file de l'AutoDJ n'est pas construite à l'avance.

## Bibliothèque (MUS-01)
Mesuré sur une vraie 0.24.3 le 26/12/2026 (station neuve, sons d'essai balisés).

| Essai | Constat |
|---|---|
| `PUT /file/{id}` : `title`, `artist`, `album`, `genre`, `isrc` | Modifiés et **réécrits dans les balises du fichier** ; les autres balises restent. `""` efface |
| `PUT` avec `label`, `composer`, `bpm`, `language` | Ignorés, avec `success: true` |
| `PUT` avec `custom_fields` | Écrits (et balisés si `auto_assign`), mais **tout le bloc est remplacé** |
| Champs personnalisés créés après l'envoi des fichiers | Vides tant que `azuracast:media:reprocess` n'a pas relu les fichiers |
| Renommage par l'API, ou contenu remplacé au même chemin | Même `id`, même `unique_id` |
| Fichier déplacé sur le disque, ou supprimé puis remis | Nouveaux `id` et `unique_id` |
| `PUT` du titre | `song_id` ne change pas avant une relecture du fichier |

- En écrivant des tags, le portail n'envoie que ceux modifiés, jamais `custom_fields` ni `path`. `extra_metadata` n'est envoyé que par les points de repère (MUS-06). `playlists` n'est envoyé que seul, par l'alimentation d'une playlist (ci-dessous).
- Pour préremplir label, compositeur, tempo et langue : créer dans AzuraCast (Administration, champs personnalisés) `label`, `composer`, `bpm`, `language` avec le même nom court et l'attribution automatique de la balise (éditeur, compositeur, BPM, langue), puis lancer `azuracast:media:reprocess`.
- Rattachement d'un fichier dont l'identifiant a changé : même ISRC à 2 s près, sinon mêmes artiste, titre et taille à 1 s près, et seulement si la correspondance est unique.
- Retrait : absent à deux passages espacés d'au moins 10 min. Une panne ou une liste vide ne change rien.
- ⚠️ Non mesuré : durée de `GET /files` sur une grande bibliothèque (délai du client : 30 s).

## Points de repère d'un titre (MUS-06)
Mesuré sur une vraie 0.24.3 (Liquidsoap 2.4.7) le 26/12/2026 : sons de 30 s dont la hauteur dit la seconde, flux enregistré puis analysé, compte limité au droit Media.

**Lire le son.** `GET /file/{id}/play` rend le fichier d'origine à l'octet près, avec lecture par morceaux (`Range`), droit Media suffisant. Sans clé : 403. Le portail le copie, en tire une forme d'onde et une pré-écoute à 128 kbit/s, puis efface la copie.

**Écrire** (`PUT /file/{id}`, `{"extra_metadata": {…}}`, en secondes) :

| Envoi | Constat |
|---|---|
| `cue_in`, `cue_out`, `fade_in`, `fade_out`, `cross_start_next`, `amplify` | Écriture partielle : un champ absent reste. `null` ou `""` efface |
| Valeur négative (sauf `amplify`) | Effacée |
| `cue_out: 0`, sortie avant l'entrée, enchaînement après la fin | **Acceptés sans erreur**, puis ignorés ou faux à l'antenne : le portail contrôle avant d'envoyer |
| Clé inconnue | Ignorée, avec `success: true` |
| Après l'écriture | Points aussi écrits dans les balises du fichier ; ils survivent à `azuracast:media:reprocess`, un point effacé reste effacé |

**À l'antenne** :

| Cas | Constat |
|---|---|
| Entrée 5 s, sortie 25 s, enchaînement 20 s | Entendu de 5 à 25 s, le suivant commence 15 s après le début. Fondus appliqués |
| Titre d'horloge (plugin 0.5.0 et suivants) | Comme dans l'AutoDJ |
| **Titre suivant sans aucun repère** | Chevauchement plafonné au réglage de la station (3 s par défaut) : l'enchaînement est limité. Dès que le suivant porte un repère, il est tenu |
| Titre déjà dans la file (deux titres d'avance environ) | Garde ses anciens points pour ce passage. Écrire pendant la lecture ne coupe rien |
| Fondu enchaîné désactivé | Entrée, sortie et enchaînement restent appliqués ; fondus nuls |
| **AutoCue actif, un seul point saisi** | AutoCue est coupé **en entier** pour ce titre : ni fondus ni gain calculés. Mesuré entre 5 et 9 dB d'écart avec les autres titres |
| AutoCue actif, `amplify` seul | Gain gardé, AutoCue calcule toujours les points |
| Historique | La durée réelle va de l'entrée au départ du suivant (15 s pour l'exemple du haut), pas à la sortie |

- Sous AutoCue, le portail écrit donc avec les points un gain vers -14 LUFS, sauf si un gain est déjà saisi. Il le retire avec le dernier point. L'écran l'annonce avant l'enregistrement. Vérifié sur le flux avec le plugin 0.7.0 : +9,2 dB calculés par le portail (9,206 par AutoCue pour le même son), et 9,2 dB d'écart entendus avec un titre à repère sans gain.
- AutoCue n'est pas lisible avec le droit Media : le plugin 0.7.0 le dit dans `health`.
- AntennaLive ne reçoit aucun de ces points : ils ne valent qu'en H24.

## Playlists et rotation (MUS-02)
Mesuré sur une vraie 0.24.3 le 26/12/2026. Droit nécessaire : Media.

| Essai | Constat |
|---|---|
| `GET /playlists` | Tableau complet ; `source` (`songs`, `playlists`, `remote_url`), `type` (`default` : rotation au poids), `weight`, `is_enabled`, `is_jingle`, `backend_options` (`[""]` : aucune), `schedule_items` (heures HHMM, jours 1 à 7) |
| `POST /playlists` `{name, weight}` | Crée une playlist de titres active. **Deux playlists peuvent porter le même nom** |
| Poids hors bornes | 26 et 99 acceptés, 0 et négatif deviennent 3 |
| `PUT /playlist/{id}` partiel | Seuls les champs envoyés changent, les horaires restent |
| `PUT /file/{id}` `{playlists}` | **Remplace** les playlists directes. Ne réécrit pas le fichier musical |
| `PUT /file/{id}` avec un identifiant inconnu | ⚠️ `success: true`, identifiant ignoré : **le titre sort des autres playlists** |
| Rattachement par dossier (`folder` renseigné dans `playlists`) | Non retiré par ce `PUT` |
| Titre ajouté à un groupe de playlists (`source: playlists`) | Accepté sans erreur, à ne pas faire |
| Poids ou état changés, station démarrée | Pas de redémarrage demandé. Les titres déjà en file passent, les suivants suivent le réglage |
| Choix de l'AutoDJ | Parmi les playlists actives, programmées d'abord, tirage proportionnel au poids |

- Avant chaque écriture, le portail relit les playlists et le fichier, et ne renvoie que des identifiants existants.
- Le portail ne supprime aucune playlist et ne modifie que celles rattachées.

## À l'antenne (GRI-03)
| Donnée | Source |
|---|---|
| Titre en cours, auditeurs, direct | `GET /api/nowplaying/{station}` |
| Titres à venir | `GET /queue` du plugin |
| Version du plugin | `GET /health` du plugin |

L'API du portail relit ces routes à la demande, au plus toutes les 10 s, avec un délai de 3 s. Rien n'est écrit en base. Une réponse de plus de 60 s est montrée comme ancienne.

## Flux public et archive (PIL-04)
Adresse : `station.listen_url` de `GET /api/nowplaying/{station}` (montage par défaut), ou `Archive:StreamUrl` s'il est rempli. MP3 seulement.

Mesuré sur une vraie 0.24.3 le 25/12/2026 :

| Situation | Constat | Effet sur l'archive |
|---|---|---|
| Connexion | Icecast envoie d'un coup jusqu'à 64 Ko, soit 4 s à 128 kbit/s | Avance déduite de l'heure du fichier |
| Liquidsoap arrêté | Le flux continue avec le fichier de repli d'Icecast ; `StreamTitle='';` environ 1 s après | Trou `fallback`, son gardé |
| Icecast arrêté | Connexion fermée, retour en 5 s environ | Trou `stream`, nouvel essai chaque seconde (toutes les 5 s après 30 échecs) |
| Direct sans métadonnées | L'ancien titre reste affiché | Pas de trou |
| `is_online` | Change avec 10 s de retard ou plus | Non utilisé |

- PostgreSQL arrêté : l'enregistrement continue, la base est rattrapée ensuite (vérifié). Arrêt brutal du worker : une seconde de son perdue au plus, en plus du temps d'arrêt.
- L'enregistreur compte pour **1 auditeur**. Aucune exclusion trouvée dans AzuraCast : déduit dans PIL-01, compté parmi les robots dans PIL-06 (agent `AzuraPortail-Archive`).

## Écoutes et statistiques (PIL-06)
Mesuré sur une vraie 0.24.3 le 27/12/2026 :

| Source | Constat |
|---|---|
| `GET /reports/overview/by-client`, `by-country`, `by-browser`, `by-stream` | **Durées fausses** (116,75 annoncées pour 76 s réelles), connexions en cours absentes, ni région ni ville. Non utilisés |
| `GET /listeners?start=&end=` | Durées justes, changements d'heure compris, mais rend **IP, agent et empreinte** de chaque auditeur. Un mois à 5 000 écoutes par jour : 19 Mo, ou erreur 500 (mémoire PHP épuisée) selon `unique`. Non utilisé |
| Table `listener`, lue par le plugin | Totaux exacts, 38 Ko et 1,1 s pour un mois de 150 000 écoutes. **Retenu** (`POST /audience`, ADR-63) |

| Réglage ou situation | Constat |
|---|---|
| `analytics` à `all` (défaut) | Écoutes gardées avec IP, région et ville |
| `analytics` à `no_ip` ou `none` | Table **vidée chaque heure** ; `/listeners` répond alors 200 et une liste vide, un faux zéro. La supervision alerte |
| `history_keep_days` | 60 par défaut, d'après le **début** de l'écoute ; 0 : sans limite. Sous 35, la supervision alerte |
| Géolocalisation | Base DB-IP Lite de l'image : pays en code à deux lettres, région et ville en anglais, approximatives. IP privée : lieu inconnu |
| Enregistreur de l'archive | Agent `AzuraPortail-Archive`, classé robot par AzuraCast |
| AzuraCast arrêté brutalement | Écoutes ouvertes closes au retour seulement, donc un peu trop longues (lu dans le code, non mesuré) |

**Adresse vue par Icecast**, donc pays et auditeurs uniques. Icecast prend la première adresse de `X-Forwarded-For` donnée par le nginx d'AzuraCast :

| Chemin | Adresse retenue |
|---|---|
| Direct, port du flux (8000) | La vraie. Un `X-Forwarded-For` forgé est ignoré |
| Direct, port web d'AzuraCast (8080) | La vraie, mais un `X-Forwarded-For` **forgé est accepté** : ce port doit être fermé de l'extérieur |
| Caddy, `reverse_proxy` sans réglage | La vraie, l'en-tête forgé est écarté |
| nginx, `X-Forwarded-For $remote_addr` | La vraie, l'en-tête forgé est écarté |
| Proxy qui n'envoie pas `X-Forwarded-For` | **Celle du proxy pour tout le monde** : un seul auditeur, aucun pays |

`ip_source` ne change que l'adresse vue par l'interface d'AzuraCast, pas celle des écoutes. Réglage du proxy : `docs/INSTALLATION.md`.

## AzuraCast : instance de développement
Image `ghcr.io/azuracast/azuracast:0.24.3`, publiée sur `127.0.0.1:8080`, lancée avec `MARIADB_RANDOM_ROOT_PASSWORD=yes` (sans quoi la base ne démarre pas). Après le premier démarrage : créer l'administrateur par `/setup/register`, une clé API et une station par l'API d'administration. Plugin copié dans `/var/azuracast/www/plugins/azuraportail`, puis `azuracast:setup:migrate`, vider `www_tmp/app_routes.cache.php`, redémarrer `php-fpm`. Contrôle : `plugin/azuraportail/tests/smoke.sh`. Pour les essais, des sons de 20 s générés avec `ffmpeg` et copiés dans le dossier `media` de la station, puis `azuracast:media:sync` et rattachement aux playlists par `PUT /file/{id}`. Direct : activer `enable_streamers`, créer un DJ, port d'entrée 8005 et point de montage `/` ; `ffmpeg` ne sait pas envoyer sur `/` : ouvrir une connexion TCP vers le port 8005, envoyer `SOURCE / HTTP/1.0` avec `Authorization: Basic` et `Content-Type: audio/mpeg`, puis y recopier la sortie MP3 de `ffmpeg -re`.

## Volume : qui corrige quoi
Lu dans les sources d'AzuraCast 0.24.3, de Liquidsoap 2.4.7 et d'AntennaLive, puis mesuré sur le flux d'une instance 0.24.3 le 23/12/2026 (tableau plus bas).

| Réglage | Effet | Cible du portail |
|---|---|---|
| AzuraCast sans traitement, ou normalisation de base | Aucune cible LUFS | -16 |
| Master_me | Tout le flux, -16 par défaut | -16 |
| AutoCue | Gain par titre vers -14, sans tenir compte de la crête | -14 |
| AutoCue puis Master_me | Gain par titre vers -14, puis Master_me ramène le flux à sa cible et limite les crêtes | -16 |
| ReplayGain | Gain par titre calculé par AzuraCast, ignoré si AutoCue est actif | À mesurer |
| AntennaLive | Gain à la lecture vers -18 par défaut, sur sa propre mesure | Sans effet |

- Le portail répare le fichier une fois, AzuraCast traite tout le flux : les deux se cumulent, mais le volume n'est pas corrigé deux fois si les cibles concordent.
- AutoCue et Master_me ensemble : le gain d'AutoCue (+2 dB sur un son à -16) peut porter la crête au-dessus de 0 dB avant Master_me. Liquidsoap calcule en virgule flottante, donc sans écrêter à ce stade.

### Mesure sur le flux (04c)
Voix de synthèse corrigée par le portail (-16,0 LUFS, -1,3 dBTP), envoyée en heure stricte par le plugin au milieu d'une musique d'essai à -11 LUFS. MP3 du flux mesuré avec `ebur128`.

| Réglage | Voix | Musique | Écart | Avec `liq_amplify` = +2 dB |
|---|---|---|---|---|
| Sans traitement | -15,9 | -11,4 | -4,5 | sans objet |
| AutoCue | -16,3 | -14,3 | **-2,0** | -14,3, écart nul, crête -0,2 dBTP |
| Master_me (-16) | -17,6 | -16,2 | -1,4 | sans objet |
| AutoCue et Master_me | -16,9 | -16,2 | -0,7 | -16,3, écart -0,1, crête -1,3 dBTP |

- **AutoCue ne mesure pas les sons du plan** : le plugin les annote `azuracast_autocue` (ADR-25), et Liquidsoap ne calcule alors rien. Depuis le plugin 0.3.1, il pose lui-même `liq_amplify` = +2 dB quand AutoCue est actif, pour les seuls fichiers sous `portail/` sans gain saisi dans AzuraCast.
- Vérifié sur la même instance avec le plugin 0.3.1, sans gain saisi : écart voix / musique nul sous AutoCue (-14,3, crête -0,2 dBTP) et sous AutoCue et Master_me (-16,2, crête -1,2 dBTP). Sans AutoCue, rien ne change.
- Limites ⚠️ : ces +2 dB supposent la cible du portail à -16 LUFS. Une autre cible dans les réglages décale d'autant le volume sous AutoCue. Un son dont la crête est à -1 dBTP peut atteindre +1 dBTP sans Master_me.
- Les titres joués par une horloge (`clock`) gardent l'annotation d'AzuraCast depuis le plugin 0.5.0 : fondus et points de repère comme dans l'AutoDJ.
- Musique et voix de synthèse : les écarts sont indicatifs, l'écoute sur la station reste à faire.
- Envoi vérifié sur la même instance : le dépôt sous `portail/` crée le dossier, `PUT /api/station/{id}/file/{id}` pose titre et artiste. Un gain manuel se règle par `extra_metadata.amplify`, pas par `amplify`.

## AzuraCast : plugin
Contrat : [api/plugin-azuracast.md](api/plugin-azuracast.md). Points d'extension constatés : `BuildRoutes`, `BuildPermissions`, `BuildQueue`, `BuildDoctrineMappingPaths`, `BuildMigrationConfigurationArray`, `GetSyncTasks`.

- **Interface** : aucun mécanisme trouvé pour ajouter un écran au frontend d'AzuraCast. Tous les écrans sont dans le portail.
- **Heure stricte** : envoyée par une tâche du plugin, sans playlist technique (ADR-26). Celle d'AzuraCast, `QueueInterruptingTracks`, passe chaque minute, mais s'arrête aussitôt si la station n'a **aucune playlist jouable avec l'option d'interruption**. Vérifié sur la 0.24.3 : une playlist de **chansons**, type **avancé** (`custom`), option `interrupt`, avec **au moins un son**, suffit et n'est jamais choisie par l'AutoDJ. Vide, elle ne compte pas ; la source « demandes » perd l'option d'interruption.
- **Historique** : les titres des playlists en mode jingle sont marqués non visibles. Ne pas s'appuyer sur les vues publiques pour prouver un passage.
- **Titre identique deux fois de suite** (titre et artiste, même si le fichier diffère) : AzuraCast l'ignore dans l'historique. Le placement refuse qu'un même son se chevauche, le plugin attend un autre titre avant de l'insérer à nouveau, et le portail donne un titre propre à chaque son envoyé (titre du son et date de dépôt).

## AntennaLive (étapes 🔗)
Contrat : [api/studio-v1.md](api/studio-v1.md). **AntennaLive appelle le portail** en HTTPS public.

| Sens | Contenu |
|---|---|
| Portail → studio | Écrans pub, chroniques validées, conducteurs, messages d'auditeurs, alertes de dernière minute |
| Studio → portail | État du direct, passages réels, marqueurs, incidents, temps de parole |

Déjà présent dans AntennaLive et réutilisable : heures fixes dures et souples, lignes verrouillées, dates de validité, journal `play_log`, envoi idempotent des passages (UUID), modèles d'émission, règles de génération, main courante.

À ajouter dans AntennaLive :
- connecteur `Portail` distinct de celui d'OnAir-Desk, dont le client n'accepte que des adresses privées ;
- copie locale vérifiée (`sha256`) des sons à venir ;
- lignes « écran pub » groupées, verrouillées et rejouables, liées à l'identifiant du plan ;
- bouton « Marqueur » (STU-06).

## Encodeur `radio-encoder-recoder` (étape 🔗)
- Envoie son état au portail toutes les 15 s : diffusion, niveaux, blanc, enregistrement, PC de secours ([contrat](api/studio-v1.md), [prompt](api/prompt-encodeur-11c.md)). Tant que l'encodeur ne l'envoie pas, ne pas l'associer : il serait « hors ligne » et alerterait à chaque direct.
- **Son enregistrement légal ne couvre que la sortie studio**, pas le H24. L'archive de référence est donc celle du portail (PIL-04), prise sur le flux public. Celle de l'encodeur reste un secours pour les directs.

## OnAir-Desk
- Pas de liaison directe en V1. AntennaLive sert de relais au studio.
- Conducteurs (ADR-13) : préparés dans AzuraPortail, exécutés dans AntennaLive. OnAir-Desk garde les scripts, le prompteur et la régie.
- Une ligne modifiée au studio pendant le direct ne remonte pas dans le conducteur préparé : le rapport d'émission montre l'écart.
- Le format de thème (`name`, `colors.primary`, `colors.secondary`) est repris pour importer le même fichier.

## Facturation (externe)
Le portail dit **ce qui a été diffusé**, l'outil externe **ce qui est dû**.
1. V1 : export CSV et JSON des campagnes closes.
2. V1 : API en lecture, clé dédiée limitée aux campagnes closes : [contrat](api/facturation-v1.md).
3. Plus tard : webhook `campaign.closed` et connecteur séparé, idempotent sur l'identifiant de clôture.

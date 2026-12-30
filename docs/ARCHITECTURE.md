# Architecture

## Vue d'ensemble
```
                     SERVEUR DISTANT (Debian, Docker)
 Navigateurs ─HTTPS─► Caddy ─┬─► portail-api ──► PostgreSQL
                             │        │  ▲
                             │        ▼  │
                             │   portail-worker ──► stockage audio
                             │        │
                             │        ▼ API + plugin
                             └─► AzuraCast ──► auditeurs
                                      ▲
 ─────────────────────────────────────┼──────────────────── Internet
                     STUDIO           │ flux du direct
 AntennaLive ─HTTPS sortant─► Caddy   │
 Encodeur ────HTTPS sortant─► Caddy   └── Encodeur
 AntennaLive ◄─réseau local─► OnAir-Desk
```

## Composants
| Composant | Rôle |
|---|---|
| `portail-api` | API HTTP, fichiers statiques du site, sessions, événements vers le navigateur (SSE) |
| `portail-worker` | Même image, autre commande : analyse audio, plans de diffusion, collecte des passages, archive, e-mails |
| PostgreSQL | Données et file de travaux (`SKIP LOCKED`) |
| Volume `audio` | Originaux, versions prêtes à diffuser, formes d'onde, extraits |
| Volume `archive` | Fichiers MP3 du flux public, une heure au plus chacun, nommés par leur instant UTC |
| Plugin `azuraportail` | Monté en lecture seule dans AzuraCast : reçoit le plan, l'insère dans l'AutoDJ, expose les passages |
| Caddy | HTTPS et noms de domaine du portail et d'AzuraCast |

Monolithe modulaire : un module par préfixe du backlog, sans appel direct aux tables d'un autre module.

## Solution
```
src/AzuraPortail.Core            règles pures : temps, placement, rotation, droits
src/AzuraPortail.Infrastructure  EF Core, AzuraCast, FFmpeg, e-mail, stockage
src/AzuraPortail.Api             routes, authentification, SSE
src/AzuraPortail.Worker          traitements de fond
web/                             SvelteKit statique
plugin/azuraportail/            plugin PHP (licence à part)
tools/AzuraCastSimulator         API et plugin simulés, horloge accélérable
tools/StudioSimulator            faux AntennaLive et faux encodeur (association, plan, copies, passages, état ; complété à chaque étape)
tools/LoadSimulator              jeu de données et mesure de charge (base jetable, voir CHARGE.md)
tests/                           unitaires, intégration, bout en bout
deploy/                          compose, Caddy, script final
```
`Core` ne dépend de rien. `Api` et `Worker` dépendent d'`Infrastructure`, elle-même de `Core`.

## Le plan de diffusion : un seul mécanisme
Chroniques, écrans pub, sons de secours et horloges musicales passent par le même objet, l'**élément de plan** : une suite ordonnée de médias, une heure, un mode, une fenêtre de validité.

1. Un module (CHR, PUB, MUS) publie un élément.
2. Le worker vérifie les conflits, puis met les sons dans AzuraCast par son API.
3. Il envoie au plugin le plan des **48 prochaines heures**. Le plugin en garde une copie locale.
4. **H24** : le plugin place l'élément dans l'AutoDJ à l'heure prévue.
5. **Direct** : AntennaLive a déjà récupéré le même élément, qui apparaît dans son conducteur.
6. Le passage réel remonte dans le journal unique (`play`).
7. Sans preuve après la fenêtre : élément `missed`, le module concerné réagit (replanification, alerte).

### Priorités, de la plus haute à la plus basse
Heure stricte > écran pub > chronique > horloge musicale > AutoDJ d'AzuraCast. À priorité égale, le conflit est signalé à la planification, pas résolu à l'antenne. Un son de secours a le rang de la chronique qu'il remplace.

### Moteur dans le portail
`src/AzuraPortail.Core/Playout` (règles pures) et `src/AzuraPortail.Infrastructure/Playout`.
- Un module passe par `PlayoutPlan` : `PublishAsync`, `ReplaceAsync`, `CancelAsync`. La publication renvoie les éléments de même rang qui se chevauchent. Refus : `PlayoutException` avec un `code` stable.
- Deux sons consécutifs de mêmes titre et artiste sont refusés : AzuraCast n'inscrirait pas le second.
- Modifier ou annuler interroge le plugin, seul à savoir si l'élément a commencé. Plugin injoignable : refus (`playout_unreachable`), sauf au-delà de 48 h. Écran confié au studio : refus si le studio est muet (`playout_studio_silent`) ou à moins d'1 min de l'heure.
- Son inconnu d'AzuraCast : l'élément est écarté, le reste du plan part, les admins et les responsables sont prévenus.
- Révision du plugin en avance (base du portail restaurée) : le portail repart au-dessus.

### Heure souple ou stricte en H24
| Mode | Comportement |
|---|---|
| Souple (défaut) | Départ à la fin du titre en cours |
| Strict | Le titre est interrompu, puis reprend où il en était. Le plugin contrôle les éléments dus **une fois par minute** : précision à la minute, pas à la seconde. Attend la fin d'un direct |

### Bascule entre H24 et direct
- Deux signaux : l'état `live` envoyé par AntennaLive et la connexion du DJ vue par AzuraCast. AntennaLive prime s'il a moins de 45 s. Aucun signal récent : la session en cours ne change pas.
- Pendant un direct, seul AntennaLive prouve les passages du studio.
- Au rendu d'antenne, un élément non joué est rattrapé par le H24 tant que sa fenêtre est ouverte. Le verrou est l'identifiant de l'élément : une seule preuve validée par occurrence.
- **Écran pub : un seul détenteur** (ADR-46). `StudioHandover` confie au studio les écrans des 4 h à venir pendant un direct annoncé par AntennaLive, et les reprend au rendu d'antenne. Studio muet : il les garde, même si AzuraCast ne voit plus de direct.
- Un élément commencé au studio, même en partie, est retiré du plan H24. Limite : des sons déjà remis à Liquidsoap ne peuvent plus l'être.
- Un élément prévu pendant un direct attend le journal du studio avant d'être déclaré manqué (ADR-37) : `pendingPlays` à 0 après le direct ou après la fenêtre, 24 h au plus. Sans AntennaLive associé, aucune attente.
- `StudioPlan` donne le plan et les sons, `StudioRundowns` les conducteurs préparés (ADR-38), `StudioJournal` reçoit les passages et l'état. Un passage lié au plan déclenche aussitôt un jugement.
- Limite : un seul AntennaLive actif par station, le dernier état reçu l'emporte.

## Pannes
| Panne | Effet | Reprise |
|---|---|---|
| Portail arrêté | AzuraCast suit sa copie du plan (48 h), puis ses playlists | Passages relus depuis le dernier curseur |
| Plugin en erreur | L'AutoDJ d'origine continue : le plugin intercepte toutes ses exceptions | Alerte de supervision |
| Internet coupé au studio | AntennaLive joue ses copies locales, écrans confiés compris ; AzuraCast reprend le flux web sans ces écrans | Passages renvoyés à la reconnexion, aucun rattrapage avant |
| Analyse audio en échec | Son non planifiable, motif affiché | Relance ou nouveau dépôt |

## Traitements de fond
| Tâche | Rythme |
|---|---|
| Analyse d'un son | À la demande, 2 en parallèle |
| Sons (`audio.maintenance`) : envois abandonnés | Nuit, 3h55 |
| Envoi des chroniques validées (`segment.send`) : fichier vers AzuraCast, puis publication au plan dès que sa fenêtre est ouverte | 15 s |
| Envoi du plan (`plan.push`) | À chaque changement, au moins toutes les 5 min ; nouvel essai toutes les 30 s après un échec |
| Jugement des éléments (`plan.settle`) | 30 s |
| Supervision (`supervision.watch`) : composants, alertes et retours à la normale | 30 s |
| État du direct (`live.watch`) | 15 s |
| Écrans confiés au studio (`studio.handover`) | 15 s, et à la prise d'antenne |
| Bibliothèque (`library.sync`) : copie d'AzuraCast (MUS-01) | 15 min, et à la demande |
| Horloges (`clock.generate`) : titres des 48 h à venir, envoyés au plan (MUS-04) | 5 min, et après une publication de la grille ou un changement de réglage |
| Collecte des passages | 30 s, curseur persistant, trou ouvert après 5 min sans réponse |
| Créneaux (`slot.watch`) : chroniques périmées, alertes de créneau vide, son de secours | 1 min |
| Émissions enregistrées (`recording.watch`) : alertes à H-24 et H-3 sans émission prête (PAD-02) | 1 min |
| Émissions enregistrées à l'antenne (`recording.send`) : envoi des parties prêtes et des coupures, suivi de l'état, alertes (PAD-04) | 30 s |
| Placement publicitaire (`ad.place`) | Chaque nuit à 4h05 et à chaque modification qui compte (campagne, spot, secteur, écran, jingle, règle, fuseau), demandé par `PortalDbContext` dans la même transaction. Un calcul couvre toutes les demandes en attente |
| Envoi des écrans (`ad.send`) : sons vers AzuraCast, puis un élément du plan par écran des 48 h, seulement s'il diffère | 15 s |
| Preuve des spots (`ad.settle`) : jugement de l'élément reporté sur chaque spot, nouveau placement demandé si un passage est manqué | 30 s |
| Archive | Continu, un seul enregistreur à la fois (verrou dans le volume), base mise à jour toutes les 5 s |
| Purges | Nuit (travaux terminés : 3h40, après 7 jours ; accès expirés : 3h45 ; journal : 3h50, après 12 mois ; planning : 4h00, après 12 mois ; archive : 4h05, selon la durée réglée) |
| Sauvegarde et essai de restauration | Hors du portail, par systemd : nuit à 4h40, essai le mardi à 5h40 (`INSTALLATION.md`) |
| Rapports d'émission (`report.send`) : après la fin d'un créneau, PDF envoyé aux animateurs (PIL-05) | 1 min |
| Historique d'audience (`listeners.archive`) : périodes finies pas encore archivées, 300 appels au plus par passage (PIL-06) | 1 h |
| E-mails | À la demande, 28 tentatives (environ un jour) |
| Résumé des notifications | Chaque jour à 7h, heure de la station |
| État des composants (vue « à l'antenne ») | Lu à la demande par l'API, au plus toutes les 10 s |

Chaque tâche est idempotente et reprend après un redémarrage.

### File de travaux
- Table `job`, prise par `FOR UPDATE SKIP LOCKED`. Un travail pris a un **bail** d'une minute, prolongé toutes les 15 s. Worker disparu : le travail est repris à la fin du bail, et l'ancien worker ne peut plus le clôturer.
- 5 tentatives par défaut : attente de 30 s, 2 min, 8 min puis 32 min. Un arrêt propre rend le travail sans compter la tentative.
- Clé anti-doublon : un seul travail par clé tant que la ligne existe (7 jours après la fin). Mettre une révision dans la clé pour relancer après un changement.
- Tâches périodiques : par intervalle, ou chaque jour à une heure de la station. Seul le dernier passage manqué est rattrapé. Un passage attend la fin du précédent. Sans station, les tâches à heure locale attendent.
- Le contenu d'un travail n'est jamais journalisé ; ne pas l'inclure dans un message d'exception.

## Traitement audio
- **Dépôt (CHR-01)** : morceaux de 5 Mo avec empreinte SHA-256. `POST /api/uploads` ouvre ou retrouve un envoi (même personne, même fiche, même taille, même premier morceau), `PUT /api/uploads/{id}?offset=` ajoute, `POST .../complete` crée le son. Le fichier garde son UUID du début à la fin. AntennaLive (PAD-03) passe par ses propres routes et le même service.
- **Prise au micro (CHR-07)** : `MediaRecorder` dans le navigateur, un morceau par seconde gardé dans IndexedDB jusqu'à la fin confirmée de l'envoi. L'envoi est un dépôt ordinaire avec `recording: true`, réservé aux sons d'émission. Avant l'analyse, le worker convertit la prise en FLAC, qui devient l'original de la version (origine `recording`).
- **Vérification** (`audio.analyze`, worker, 2 en parallèle) : `ffprobe`, puis décodage complet pour la durée réelle et la forme d'onde, puis une copie MP3 128 kbit/s de pré-écoute. Ce n'est pas la version de diffusion. Un fichier refusé est effacé.
- Volume : `originals/`, `corrected/` (corrections et découpes), `previews/` et `peaks/` (formes d'onde fines), chemin réglé par `Audio:Path` (`/data/audio` par défaut), le même pour l'API et le worker.
- **Mesures (CHR-06)**, pendant l'analyse : volume intégré et crête vraie (`ebur128`), blancs sous -50 dB, saturation (au moins 10 plateaux de 3 échantillons à pleine échelle), canal muet (20 dB sous l'autre).
- **Correction (CHR-06)** (`audio.correct`, worker), s'il y a de quoi corriger : blancs ramenés à 0,2 s, bon canal copié sur le muet, gain constant (20 dB au plus), limiteur seulement si une crête dépasse (6 dB au plus). Résultat remesuré, avec un second rendu au besoin. La saturation est signalée, jamais réparée.
- La correction est une nouvelle version (FLAC 44,1 kHz, 16 bits), **retenue d'office**. `PUT /api/sounds/{id}/version` revient à l'original ou à la correction. Le son reste `processing` jusque-là ; si la correction échoue, l'original est retenu.
- **Découpe (CHR-08)** (`audio.edit`, worker, 2 essais) : `POST /api/sounds/{id}/edit` (de même pour un spot ou un jingle) reçoit des points sur l'**original**. Coupes, fondu de 5 ms à chaque raccord, fondus d'entrée et de sortie, puis volume mesuré **après** les coupes et corrigé comme pour CHR-06, sans toucher aux blancs. Le résultat est une version de plus, **pas retenue** (ADR-52) ; le son reste `ready` pendant le rendu.
- **Forme d'onde fine** : une crête toutes les 20 ms, écrite à l'analyse. `GET /api/sounds/{id}/peaks` répond 202 pour un son plus ancien et la fait préparer (`audio.peaks`).
- **Son d'un titre (MUS-06)** (`library.sound`, worker, 2 essais) : à l'ouverture des points de repère, copie depuis AzuraCast, mesure, forme d'onde fine et pré-écoute dans `library/`, puis copie effacée. `GET /api/music/tracks/{id}/peaks` et `/preview` répondent 202 en attendant, 422 si le son est illisible.
- **Montage (CHR-09)** (`audio.montage`, worker, 2 essais) : fichier envoyé par le monteur vérifié comme un dépôt, puis volume corrigé comme une découpe (sans toucher aux blancs) ; ou découpe du brut. Le résultat est un brouillon (`montage_task.draft_version_id`), remplacé par le suivant tant qu'il n'est pas rendu. Un fichier envoyé donne deux versions : le sien (`originals/`, origine `montage`) et la corrigée (`corrected/`). Aucune n'est proposée au choix du son avant l'acceptation.
- **Échéances de montage** (`montage.watch`, toutes les 5 min) : un avis unique, et un rendu resté « en préparation » sans travail est libéré.
- **Planning et studio** (`planning.watch`, toutes les 5 min, et juste après une publication de la grille) : demandes de remplacement caduques, à réaccepter, expirées ou à rappeler ; direct tombé sur une réservation. `planning.purge` efface à 4h00 ce qui a plus de 12 mois.
- L'original est conservé, jamais modifié.
- Cible de volume réglable par station, -16 LUFS et crête -1 dBTP par défaut, à aligner avec AzuraCast : voir « Volume » dans `INTEGRATIONS.md`. Un changement vaut pour les prochains sons.
- Processus FFmpeg bridés : durée, mémoire, aucun protocole réseau, arguments en liste, jamais par un shell.

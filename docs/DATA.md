# Modèle de données

PostgreSQL. Clés UUID v7, colonnes `created_at` / `updated_at`, suppression par corbeille (`deleted_at`). Montants : aucun.

## Socle
| Table | Champs clés |
|---|---|
| `station` | nom, slogan, fuseau, langue, `theme` (jsonb, vide : couleurs d'origine), `archive_retention_days` (90, de 31 à 365), `setup_done` (étapes validées de l'assistant, en bits), `setup_dismissed` (rappel masqué). Une seule ligne en V1, clé étrangère présente partout (ADR-9) |
| `station_asset` | logo clair, logo sombre, icône choisie, icône générée : octets réencodés, type, empreinte. Un par genre, remplacé ou effacé pour de bon |
| `app_user` | e-mail unique hors corbeille, en minuscules, nom, mot de passe haché (nul avant l'invitation acceptée), actif, dernière connexion, résumé quotidien des e-mails |
| `user_session` | session de 12 h : empreinte du jeton, expiration, révocation, second facteur franchi le (vide : code attendu), dernier code saisi le. Effacée la nuit après expiration |
| `user_invitation` | lien à usage unique de 48 h : empreinte du jeton, expiration. Un seul par personne, effacé dès qu'il sert |
| `user_otp`, `recovery_code` | secret TOTP chiffré, secret proposé pas encore confirmé, date d'activation, dernier pas utilisé, échecs et fin de blocage ; codes de secours hachés, effacés dès qu'ils servent |
| `trusted_device` | appareil de confiance : empreinte, nom du navigateur, expiration. Effacé à la révocation |
| `role_grant` | utilisateur, rôle, `show_id` facultatif (nul = toute la station, toujours nul pour un admin). Effacé pour de bon au retrait, l'historique va dans `audit_log` |
| `show` | émission ou chronique (`kind` : `program`, `segment`), nom, active ou non. Pas de couleur (ADR-28). Ses animateurs et chroniqueurs sont les rôles `host` et `contributor` limités à elle. Description, `review_mode` (`direct`, `review`, défaut `review`) |
| `show_image` | image d'une fiche : octets réencodés en WebP (512 px au plus), type, empreinte. Remplacée ou effacée pour de bon |
| `show_member_policy` | par personne et par émission : mode de validation propre (`review_mode`, vide : celui de la fiche) et délégation « peut valider » (`can_approve`, réservée à un animateur) |
| `audit_log` | quand, qui (identifiant et nom du moment, vides pour le serveur), action, objet, avant / après en `jsonb`. Ajout seulement : ni corbeille ni `updated_at`, un déclencheur refuse la modification, et l'effacement avant 12 mois |
| `notification` | destinataire, type, valeurs du texte (`jsonb`), lue le, e-mail mis en file le (vide : attend le résumé) |
| `known_device` | navigateur déjà vu pour une personne : empreinte du jeton, dernière connexion. Oublié après 400 jours |
| `job` | file de travaux : type, `payload` (jsonb), statut, `run_at`, tentatives, clé anti-doublon, bail, dernière erreur. `station_id` facultatif (ADR-16) |
| `device` | AntennaLive ou encodeur : nom, type (`antenna_live`, `encoder`), empreinte du code et expiration tant qu'il n'est pas associé, puis empreinte du jeton, associé le, dernière vue (à la minute), version, révoqué le |
| `component_state` | STU-07 : un composant surveillé (`azuracast`, `plugin`, `disk`, `antenna_live`, `encoder`), état (`ok`, `down`, `offline`), motif, depuis quand, dernier contrôle, début de panne, alerte envoyée. La ligne `portal` date le dernier passage de la supervision |
| `encoder_state` | STU-08 : dernier état de chaque encodeur, sans historique |

Statuts d'un travail : `pending` → `running` → `done`. Un échec revient à `pending` avec un délai croissant, puis passe à `failed` après la dernière tentative.

## Sons et chroniques
| Table | Champs clés |
|---|---|
| `audio_asset` | propriétaire : une personne (`owner_id`) ou un appareil du studio (`device_id`, PAD-03), exactement un des deux ; `show_id` (porte les droits, nul pour les sons de station), type (`segment`, `spot`, `jingle`, `music`, `fallback`, `recorded` pour une partie d'émission enregistrée, sans `show_id`), titre, état (`processing`, `ready`, `rejected` avec motif), version retenue (`current_version_id`) dont il reprend durée, `sha256`, LUFS et crête, suivi de la découpe (`edit_status` : `rendering`, `failed`, nul), `expires_at` (fin de validité, nul : jamais) |
| `audio_version` | asset, n°, identifiant du fichier, nom d'origine, taille, format, durée, `sha256`, forme d'onde (800 crêtes), origine (`upload`, `recording`, `edit`, `montage`, `correction`), tâche de montage et date de rendu, mesures (LUFS, crête, blancs, saturation, canal muet, cible du moment), points de coupe et fondus d'une découpe (`edits`, JSON, en ms de l'original), déjà retenue ou non (`was_retained`), `azuracast_media_id` (rempli à l'envoi de la version validée) |
| `audio_upload` | envoi en cours : propriétaire (une personne ou un appareil, exactement un des deux ; un appareil associé à nouveau reprend l'envoi), émission, campagne, jingle, tâche de montage ou partie d'émission enregistrée (un seul des cinq), prise au micro ou non, nom, taille, empreinte du premier morceau (du fichier entier pour un appareil), octets reçus. Effacé à la fin, ou après 24 h sans morceau |
| `segment` | un passage de chronique : émission, auteur et personne qui l'a soumis, son, titre, texte de lancement, `due_at` UTC, `window_end`, `mode`, rendez-vous d'origine, statut, version validée, qui a décidé et quand, motif de refus, élément du plan |
| `montage_task` | CHR-09 : émission, son, brut (version n° 1), demandeur, monteur (nul : ouverte), ouverte à tous ou non, consignes, échéance (instant UTC, saisie en heure de la station), statut (`open`, `assigned`, `delivered`, `returned`, `accepted`, `cancelled`), motif du renvoi, suivi du rendu (`render_status` : `processing`, `failed`), brouillon, version rendue, clôture, alerte d'échéance. Une seule tâche en cours par son |
| `montage_comment` | tâche, auteur, version visée (brut ou rendu), position en ms (nulle : remarque générale), texte |

Une découpe jamais retenue est effacée, fichier compris, quand la suivante est rendue. Retenue une fois, elle a pu partir à l'antenne : elle reste.

Statuts d'une chronique : `submitted` → `approved` → `scheduled`. Sorties : `rejected` (motif obligatoire), `withdrawn`, `expired` (son périmé avant de passer). En validation directe, elle naît `approved`. « Diffusée », « en partie » et « non diffusée » ne sont pas des statuts : ils sont lus sur la preuve de l'élément du plan.

- `approved` : validée, pas encore au plan. Le travail `segment.send` envoie le fichier à AzuraCast puis publie l'élément, qui passe `scheduled`.
- Changer le son ou le texte de lancement d'une chronique validée annule la validation et retire l'élément du plan. En validation directe, l'élément est remplacé quand le nouveau fichier est prêt. Changer seulement le titre ne touche à rien.
- Changer l'heure, la tolérance ou le mode garde la validation : l'élément est retiré puis republié.
- Une chronique retirée, commencée ou dont la fenêtre est passée sans validation ne se modifie plus.
- Conflit (autre chronique, écran publicitaire, heure stricte) : signalé avec les heures libres proches, et confirmable. Un même son ne peut pas se chevaucher avec lui-même.

### Expiration, créneau vide et secours (CHR-04, CHR-05)
- La validité est portée par le son. Valeur de départ : `show.validity_hours` au dépôt, modifiable ensuite en heure de la station.
- La fenêtre de départ au plan s’arrête à l’expiration : le plugin et le studio n’ont rien à savoir. Un son déjà remis à Liquidsoap peut encore passer quelques titres plus tard.
- Périmé à l’heure prévue : placement refusé, ou passage `expired` et retiré du plan.
- Créneau vide : aucun passage validé à l’heure du rendez-vous. Alerte au délai `station.empty_slot_alert_minutes` (60) à l’auteur du son en attente, sinon aux personnes de la fiche, puis aux responsables à la moitié du délai, ou tout de suite s’il n’y a personne sur la fiche.
- Secours : élément `fallback` publié dès que l’occurrence vide est à moins de 48 h. La chronique envoyée à AzuraCast remplace le contenu du même élément. Secours déjà commencé : il reste seul.

## Grille
| Table | Champs clés |
|---|---|
| `schedule_version` | brouillon ou publiée, révision, auteur, numéro et date de publication. Un seul brouillon par station ; une version publiée n'est jamais modifiée |
| `template_slot` | semaine type d'une version : clé gardée d'une version à l'autre, jour, heure locale, durée, type (`live`, `recorded`, `music`), émission (facultative pour la musique), heure type (musique seulement ; nulle : AutoDJ) |
| `schedule_exception` | date d'une version : ajoute (`add`), remplace (`replace`) ou annule (`cancel`) un créneau désigné par sa clé, avec les mêmes champs, heure type comprise |
| `segment_slot` | rendez-vous récurrent : émission, jours, heure locale, tolérance, mode, `fallback_version_id` (version du son de secours) |
| `slot_occurrence` | une date d’un rendez-vous : alertes envoyées aux auteurs puis aux responsables, élément de secours au plan. Unique par rendez-vous et heure |
| `rundown` | conducteur d'une émission à une date : clé du bloc de la grille publiée, dernier horaire connu (ADR-36). Unique par station, date et clé |
| `rundown_item` | ligne : ordre, type (`sound`, `mic`, `title`, `ad_break`, `note`), libellé, artiste, durée, heure locale imposée, « à couper », son, écran du plan et place figée, version, verrou (qui, jusqu'à quand). Retrait en corbeille, annulable |
| `availability` | GRI-05 : personne, jours (un bit par jour), plage en heure locale (00:00 en fin : minuit). Indicative |
| `absence` | personne, jours entiers de la station, bornes comprises. Aucun motif. Effacée pour de bon au retrait |
| `replacement` | créneau désigné par émission, date et clé (comme le conducteur), horaire accepté, personne remplacée, remplaçant, statut, réponse, décision, rappel |
| `studio_booking` | GRI-06 : personne, `starts_at` et `ends_at` UTC, motif. Annulation en corbeille. Contrainte d'exclusion `ex_studio_booking_overlap` sur la station et la plage (extension `btree_gist`) |
| `calendar_feed` | adresse iCal : une par personne, empreinte du jeton seule, créée le |

Un créneau à tenir (« shift ») n'a pas de table : c'est un bloc « direct » ou « enregistré » de la grille publiée, pour les animateurs attitrés de son émission.

Statuts d'un remplacement : `proposed` → `accepted` → `approved`. Sorties : `declined` (collègue), `rejected` (responsable), `cancelled`, `expired` (créneau commencé sans approbation), `lapsed` (créneau disparu ou changé d'émission, personne hors service ou retirée de la fiche). Un changement d'horaire ramène à `proposed`.

## Plan et preuves
| Table | Champs clés |
|---|---|
| `playout_item` | source (`segment`, `ad_break`, `clock`, `fallback`, `voice_track`, `show`), libellé, `due_at` UTC, `mode` (`soft`, `strict`), `window_end`, priorité (déduite), révision du premier envoi, statut, `issue` (refus d'AzuraCast), `interrupted`, `studio_started_at` (pris par le studio), `studio_held_at` (écran confié au studio, absent du H24), `settled_at` |
| `voice_track` | intervention H24 (VT-01) : émission, fichier et version, titre, date et heure locales, jours de répétition, fin de validité, annulation. `previous_track_id` et `next_track_id` (VT-03) : titres de l'enchaînement, remplis ensemble ou pas du tout. `voice_lead_ms`, `next_lead_ms` et `music_duck_db` (VT-04) : avance de la voix sur la sortie du titre précédent, avance du titre suivant sur la fin de la voix, baisse de la musique (-24 à 0 dB) ; figés à la programmation, remplis ensemble et seulement pour un enchaînement, nuls : à la suite |
| `prepared_show` | liste préparée d'un créneau musique (VT-06) : date et clé du bloc (uniques par station), début et fin en UTC, heure type, émission facultative, auteur, `revision` (deux personnes ne s'écrasent pas). `hold` : pourquoi elle ne passera pas (`slot`, `empty`, `plugin`). `air_state` : dernier état donné par AzuraCast. `alerted_at` : alerte déjà envoyée. Son élément du plan la désigne par `prepared_show_id`, un seul non annulé. Effacée 90 jours après sa fin |
| `prepared_item` | ligne d'une liste, dans l'ordre `position` : titre (nul si retiré de la bibliothèque ou emplacement vide), catégorie, réserve, choix à la main ; ou voix (VT-07) : son, version, titre, durée, `voice_lead_ms`, `next_lead_ms`, `music_duck_db`, à réécouter |
| `recording` | émission enregistrée d'un créneau « enregistré » (PAD-01) : émission, date et clé du créneau (uniques par station), titre, début et durée du créneau au dépôt. Son état se lit sur ses parties. `declared_hash` : empreinte de la dernière déclaration du studio (PAD-03), nulle pour un dépôt fait dans le portail ; l'identifiant est alors celui créé par AntennaLive. `air_state` et `hold` : comme `prepared_show`. `warned_at` : annonce de ce qui ne passera pas, au gel. `alerted_at` : arrêt ou diffusion incomplète annoncés. Son élément du plan la désigne par `recording_id`, un seul non annulé ; `airing` (JSON) y garde le déroulé prévu : écrans et leur coupure, heure de chaque partie, fin, écrans sans coupure |
| `recording_part` | partie dans l'ordre `position` : son (nul tant que le fichier n'est pas arrivé), coupure pub après. `declared_sha256`, `declared_size`, `declared_name` : fichier annoncé par le studio, remplis ensemble ou pas du tout |
| `recording_track` | titre entendu dans une partie : début en ms **du fichier d'origine**, titre, artiste, durée et ISRC si le studio les donne. L'écran retire le blanc coupé par la correction |
| `recording_alert` | alertes parties pour une date d'un créneau « enregistré » : auteurs, puis responsables |
| `playout_item_media` | ordre, `media_ref` (`unique_id` AzuraCast), titre, artiste, durée, `audio_version_id` facultatif (le fichier exact du portail, rempli à partir de 04c) ; émission préparée (VT-08) : ligne de la liste et calage de la voix ; émission enregistrée (PAD-04) : la partie (`recording_part_id`) ; après jugement : statut (`aired`, `partial`, `missed`, `cancelled` pour un titre resté à la fin du créneau) et durée prouvée |
| `playout_state` | envoi du plan : dernière révision utilisée, changement en attente, dernier envoi réussi. Une ligne par station, qui sert de verrou au plan |
| `play` | **journal unique** : `event_id` unique par station (`h24:{historyId}` pour AzuraCast, UUID pour le studio), `started_at`, `ended_at`, origine (`h24`, `studio`), `media_ref` (`unique_id` AzuraCast), `plan_item_id` et `media_position` (nuls pour un titre de l'AutoDJ), titre, artiste, auditeurs, direct ; pour le studio : `audio_version_id`, `isrc` et `fingerprint` (empreinte du contenu, distingue un renvoi d'un conflit). « Complet ou coupé » est jugé sur `playout_item_media` |
| `declared_track` | titre déclaré d'une émission enregistrée (PAD-05), **pas une preuve** : élément du plan et titre saisi (uniques ensemble), heure réelle, fin prouvée de sa partie, titre, artiste, durée et ISRC du studio. Récrit à chaque jugement de l'élément |
| `play_cursor` | position de lecture d'une source : curseur, dernier contact réussi. `azuracast`, ou `studio` (dernier instant sans passage en attente, sans curseur). Une ligne par station et par source |
| `play_gap` | trou de collecte : début, fin, statut `open` (un seul à la fois), `filled` (comblé), `lost` (irrattrapable, admins et responsables prévenus) |
| `live_session` | prise et rendu d'antenne, signal d'origine (`studio`, `azuracast`). Une seule ouverte. L'émission viendra avec la grille (05a) |
| `live_signal` | dernier état du direct reçu de chaque source |
| `air_event` | marqueur du studio : identifiant choisi par l'appareil, instant, libellé, nom de l'appareil. Les incidents du rapport viennent des autres tables |
| `studio_span` | période à micro constant annoncée par le studio en direct : début, fin, `mic_open`, d'après l'heure de réception. Plus de 45 s sans état : nouvelle période, rien n'est supposé (PIL-05) |
| `show_report` | rapport d'émission envoyé : date locale, clé du bloc, émission, nombre de destinataires, complet ou non. Unique par station, date et clé. Le PDF n'est pas gardé |
| `studio_alert` | changement de dernière minute d'un élément : nature, chronique d'origine, révision, fichiers retirés, « Vu » le, appliqué au H24 le, appliqué au studio le, ancienne version gardée par le studio le |

Statuts du plan : `planned` → `synced` → `aired`. Sorties : `partial`, `missed`, `cancelled`. `planned` : pas encore reçu par le plugin. Une preuve tardive fait passer `missed`, `partial` ou `cancelled` à ce que dit le journal (ADR-27).

## Publicité
| Table | Champs clés |
|---|---|
| `advertiser` | nom, secteur (`alcohol`, `credit`, `gambling`, `automotive`, `health`, `other`), contact, `external_ref` |
| `campaign` | annonceur, nom, période en jours de la station (bornes comprises), passages prévus, priorité (1 à 5), statut, révision, créateur (`created_by_id`, inchangé ensuite : extraits du commercial), auteur de la saisie, qui a validé et quand, `external_ref`, `closed_at` |
| `campaign_window` | jours (un bit par jour), tranche en heure locale (fin exclue, 00:00 : minuit), poids |
| `spot` | campagne, son, poids de rotation, validité en jours de la station, statut (`pending`, `approved`, `rejected`), auteur de la saisie, version validée, qui a décidé, motif |
| `ad_break_template` | écran type : nom, jours, heure locale, mode, retard toléré (min), durée maximale (s, jingles compris), jingles d'ouverture et de fermeture, actif |
| `ad_break` | occurrence d'un écran, unique par écran type et date de la station : copie du nom, de l'heure (`due_at`, `window_end`), du mode, de la durée et des jingles, `issue` (`jingle`, `overlap`) si elle ne peut rien recevoir. Tenue à jour pour les 28 jours à venir, jamais réécrite une fois gelée ou passée. Élément du plan, partie à l'antenne avant un changement (`locked_at`), dernier jugement reporté |
| `ad_sector_rule`, `ad_forbidden_window` | règle d'un secteur quand la station la modifie ou la confirme : mention, qui a confirmé et quand, plages interdites. Sans ligne : règle livrée (seul l'alcool en a une) |
| `ad_placement` | écran, position, campagne (une fois par écran), spot, version validée et sa durée, durée prouvée, statut (`planned`, `aired`, `missed`, `cancelled` : retiré par l'automate d'un écran gelé ou d'un placement à la main, `made_good` : manqué puis rattrapé, `excluded` : retiré à la main), date du placement à la main (`manual_at`, nul : automate), passage manqué qu'il rattrape, alerte envoyée |
| `ad_shortfall` | passages sans place d'une campagne au dernier calcul, et nombre d'écrans par motif. Pas de ligne : tout est placé |
| `campaign_closure` | une par campagne : date, auteur, bilan en JSON (texte, rendu tel quel). La base refuse de la modifier ou de l'effacer |
| `campaign_adjustment` | clôture, n° d'ordre, nature (`late_proof`, `withdrawal`), passage, copie en JSON, motif, auteur (nul : portail). Ajout seulement, comme la clôture |
| `api_key` | clé de facturation : nom, empreinte (la clé n'est jamais gardée), dernier appel, révocation |

Statuts de campagne enregistrés : `draft` → `approved`, puis `paused` ou `cancelled` ; `closed` après clôture (PUB-10), sans retour. « En cours » et « terminée » ne sont pas enregistrés : ils se lisent sur la date à la station (ADR-41).

- Changer l'annonceur, la période, les passages, la priorité, les tranches ou le secteur de l'annonceur remet la campagne en brouillon et augmente sa révision. La validation porte sur la révision lue.
- Un spot est envoyé comme un son de chronique (`audio_upload.campaign_id` à la place de `show_id`) : type `spot`, sans émission ni péremption. Choisir une autre version annule sa validation.
- Un jingle de station est envoyé de même (`audio_upload.is_jingle`) : type `jingle`, sans émission ni péremption. La cible d'un envoi est exactement l'une des cinq (avec le rendu d'un montage et la partie d'une émission enregistrée).
- Seul un brouillon jamais validé s'efface. Un annonceur qui a des campagnes ne s'efface pas.

## Musique, auditeurs, archive
| Table | Champs clés |
|---|---|
| `track` | copie de la bibliothèque d'AzuraCast, sans `portail/` (ADR-55) : numéro et identifiant unique AzuraCast, chemin, titre, artiste, album, genre, ISRC, durée, taille ; au portail : label, compositeur, langue (`zxx` : instrumental ; nul : inconnue), tempo, énergie (1 à 5), catégorie, étiquettes, champs saisis à la main ; points de repère en millisecondes, tous facultatifs (MUS-06) : `cue_in_ms`, `cue_out_ms`, `fade_in_ms`, `fade_out_ms`, `start_next_ms` (copie d'AzuraCast), `intro_end_ms`, `outro_start_ms` (au portail, effacés si le fichier est remplacé) ; playlists directes et par dossier (copie d'AzuraCast) ; `missing_since`, `retired_at` |
| `track_media` | chaque identifiant unique AzuraCast qu'un titre a porté : relie ses passages (`play.media_ref`) |
| `library_state` | dernière synchronisation : essai, réussite, motif d'échec |
| `music_category` | nom, « habillage » (hors part francophone, sans écart d'artiste ni d'album), écart titre propre en minutes (nul : celui de la station) |
| `playlist` | copie d'AzuraCast, qui fait foi (ADR-56) : numéro, nom, type, source, poids, active, jingles, options, horaires ; au portail : rattachée, catégorie qui dicte le contenu (une playlist au plus par catégorie), dernier motif d'échec |
| `quota_slot` | tranche de la part francophone : nom, jours (un bit par jour), début et fin en heure de la station, seuil en pourcentage. Aucune n'est livrée |
| `rotation_rule` | écarts titre, artiste et album de la station, en minutes, de début à début (MUS-03). Sans ligne : 240, 60 et 60 |
| `track_forbidden_window` | tranche interdite d'un titre : jours (un bit par jour), début et fin en heure de la station |
| `clock`, `clock_slot` | heure type (MUS-04) : nom, et ses emplacements dans l'ordre, chacun une catégorie (nulle si elle a été supprimée : emplacement sauté) |
| `clock_hour` | heure générée : début et fin UTC, heure type, empreinte des réglages utilisés, durée des écrans et chroniques comptés. Gardée 90 jours |
| `clock_pick` | emplacement d'une heure générée : titre, heure estimée, réserve, règle levée (`none`, `album`, `artist`, `title`), raison d'un vide (`no_category`, `no_track`, `forbidden`), passage précédent, titres de la catégorie et titres possibles, imposé à la main, imposé puis perdu, élément du plan |
| `listener_message` | texte, canal, statut de modération, date d'effacement |
| `archive_hour` | un fichier : `started_at` (instant UTC, aussi son nom), `duration_ms`, `sha256` (nul tant qu'il s'écrit). Coupé à chaque heure et à chaque reprise, donc plusieurs lignes pour une heure interrompue |
| `archive_gap` | début, fin (nulle : en cours), cause (`stream`, `fallback`, `stopped`, `disk`, `format`), `alerted_at` |
| `air_log_format` | format d'export du relevé (PIL-03) : nom unique, mise en forme en JSON (colonnes et intitulés, groupement, séparateur, dates, durées, ligne d'intitulés) |
| `listener_sample` | relevé toutes les 30 s : instant, connectés, direct vu par AzuraCast, enregistreur de l'archive à l'écoute (nul : relevé antérieur). Gardé sans limite pour l'instant (totaux seuls, aucune donnée personnelle) |
| `listener_stat_period` | audience d'une période finie (PIL-06) : émission ou chronique (nulle : toute la station), `day`, `week` (lundi) ou `month`, premier jour en heure de la station, `collected` ou `missing` avec sa cause (`expired`, `purged`, `unproven`), part confirmée par les relevés du portail, temps d'antenne mesuré, auditeurs uniques, écoutes et durée d'écoute, les mêmes pour les robots. Un trou n'a aucun chiffre (contrainte en base). Écrite une fois, gardée sans limite. Aucune IP |
| `listener_stat_line` | répartition d'une période : dimension (`country`, `region`, `city`, `device`, `os`, `client`, `bot`), pays et région d'une ville, valeur (vide : inconnue), auditeurs, écoutes, durée |

- Archive : les fichiers font foi. Au démarrage, le worker recale les lignes d'après le dossier ; un fichier absent disparaît de la base.
- Deux fichiers séparés d'une seconde au plus se suivent. Au-delà, il y a un trou.

## Règles de temps
- Stockage en UTC. Une récurrence est stockée en heure locale et convertie à chaque occurrence.
- **Passage à l'heure d'été** : un créneau entre 2h et 3h inexistant est décalé à 3h (2h30 devient 3h00, pas 3h30), avec un avertissement. S'il rejoint un créneau déjà prévu à 3h, les deux sont renvoyés et le plan (03c) traite le conflit.
- **Passage à l'heure d'hiver** : l'heure répétée n'est jouée qu'une fois, à la première occurrence.
- **Studio** : saisie en heure de la station, convertie comme la grille (début et fin séparément, une fin avant le début désigne le lendemain). La durée limite de 4 h compte en temps réel. Le flux iCal donne des instants UTC ; les absences sont des dates.
- **Grille** : le début et la fin d'un créneau sont convertis séparément depuis l'heure locale, donc deux voisins restent jointifs. Un créneau entièrement dans l'heure supprimée ne passe pas et l'éditeur le signale ; celui qui couvre l'heure répétée dure une heure de plus.
- Les bornes viennent du fuseau de la station, jamais de « 2h-3h » en dur : certains fuseaux changent à minuit ou de 30 minutes.
- Une journée de diffusion va de 0h à 24h, heure de la station, soit 23, 24 ou 25 h réelles. Une règle publicitaire se vérifie sur l'heure **réelle** de passage.

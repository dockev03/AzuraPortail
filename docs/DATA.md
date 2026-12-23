# Modèle de données

PostgreSQL. Clés UUID v7, colonnes `created_at` / `updated_at`, suppression par corbeille (`deleted_at`). Montants : aucun.

## Socle
| Table | Champs clés |
|---|---|
| `station` | nom, slogan, fuseau, langue, `theme` (jsonb), logos. Une seule ligne en V1, clé étrangère présente partout (ADR-9) |
| `app_user` | e-mail unique, nom, mot de passe haché, actif, dernière connexion |
| `user_otp`, `recovery_code` | secret TOTP chiffré, date d'activation, dernier pas utilisé ; codes de secours hachés |
| `trusted_device` | appareil de confiance : empreinte, expiration, révocation |
| `role_grant` | utilisateur, rôle, `show_id` facultatif (nul = toute la station) |
| `show` | émission : nom, couleur, description, `review_mode` (`direct`, `review`) |
| `show_member_policy` | exception de validation par personne et par émission |
| `audit_log` | qui, quand, action, objet, avant / après. Ajout seulement |
| `notification`, `job` | notifications ; file de travaux |
| `device` | AntennaLive ou encodeur associé : nom, type, empreinte du jeton, dernière vue, révoqué |

## Sons et chroniques
| Table | Champs clés |
|---|---|
| `audio_asset` | propriétaire, type (`segment`, `spot`, `jingle`, `music`, `fallback`), état, durée, LUFS, crête, `sha256`, `azuracast_media_id` |
| `audio_version` | asset, n°, fichier, origine (`upload`, `recording`, `edit`, `montage`), points de coupe et fondus |
| `segment` | chronique : émission, auteur, titre, texte de lancement, version retenue, statut, `valid_from` / `valid_to` |
| `segment_comment` | commentaire horodaté dans le son |
| `montage_task` | brut, consignes, monteur, échéance, rendu |

Statuts d'une chronique : `draft` → `processing` → `submitted` → `approved` → `scheduled` → `aired`. Sorties : `rejected` (motif obligatoire), `expired`, `withdrawn`. En validation directe, `submitted` devient `approved` sans intervention.

## Grille
| Table | Champs clés |
|---|---|
| `week_template`, `template_slot` | semaine type : jour, heure locale, durée, émission, type (`live`, `recorded`, `music`), horloge |
| `schedule_version` | brouillon ou publiée, auteur, date |
| `schedule_exception` | date, remplace ou annule un créneau |
| `segment_slot` | rendez-vous récurrent : émission, heure, tolérance, mode, son de secours |
| `rundown`, `rundown_item` | conducteur : ligne, type, durée, son, heure fixe, verrouillée, « à couper » |
| `shift`, `absence` | planning, absences, remplacements |
| `studio_booking` | réservation, sans chevauchement (contrainte d'exclusion) |

## Plan et preuves
| Table | Champs clés |
|---|---|
| `playout_item` | source (`segment`, `ad_break`, `clock`, `fallback`), `due_at` UTC, `mode` (`soft`, `strict`), `window_end`, priorité, révision, statut |
| `playout_item_media` | ordre, asset, durée |
| `play` | **journal unique** : `event_id` unique, `started_at`, `ended_at`, origine (`h24`, `studio`), média, ligne de plan, titre, artiste, auditeurs, complet ou coupé |
| `live_session` | prise et rendu d'antenne, émission |
| `air_event` | marqueur, incident, micro ouvert / fermé |

Statuts du plan : `planned` → `synced` → `aired`. Sorties : `partial`, `missed`, `cancelled`.

## Publicité
| Table | Champs clés |
|---|---|
| `advertiser` | nom, secteur, contact, `external_ref` |
| `campaign` | annonceur, période, passages prévus, priorité, statut, `external_ref`, `closed_at` |
| `campaign_window` | jours, tranche horaire, poids |
| `spot` | campagne, asset, poids de rotation, validité, statut de validation |
| `ad_break_template`, `ad_break` | écrans types et occurrences : heure, durée maximale, jingles |
| `ad_placement` | écran, position, spot, statut (`planned`, `aired`, `missed`, `made_good`, `cancelled`) |
| `campaign_closure`, `campaign_adjustment` | bilan figé ; corrections postérieures |

Statuts de campagne : `draft` → `approved` → `running` → `ended` → `closed`. `paused` et `cancelled` possibles avant `ended`.

## Musique, auditeurs, archive
| Table | Champs clés |
|---|---|
| `track` | copie de la bibliothèque AzuraCast : tags, ISRC, label, compositeur, langue, tempo, énergie, catégorie |
| `music_category`, `rotation_rule` | poids, écarts titre / artiste / album |
| `clock`, `clock_slot` | heure type |
| `listener_message` | texte, canal, statut de modération, date d'effacement |
| `archive_hour`, `archive_gap` | fichier par heure, durée réelle, empreinte ; trous détectés |
| `listener_sample` | auditeurs par minute |

## Règles de temps
- Stockage en UTC. Une récurrence est stockée en heure locale et convertie à chaque occurrence.
- **Passage à l'heure d'été** : un créneau entre 2h et 3h inexistant est décalé à 3h, avec un avertissement.
- **Passage à l'heure d'hiver** : l'heure répétée n'est jouée qu'une fois, à la première occurrence.
- Une journée de diffusion va de 0h à 24h, heure de la station. Une règle publicitaire se vérifie sur l'heure **réelle** de passage.

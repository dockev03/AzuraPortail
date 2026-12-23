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

## AzuraCast : plugin
Contrat : [api/plugin-azuracast.md](api/plugin-azuracast.md). Points d'extension constatés : `BuildRoutes`, `BuildPermissions`, `BuildQueue`, `BuildDoctrineMappingPaths`, `BuildMigrationConfigurationArray`, `GetSyncTasks`.

- **Interface** : aucun mécanisme trouvé pour ajouter un écran au frontend d'AzuraCast. Tous les écrans sont dans le portail.
- **Heure stricte** : la tâche `QueueInterruptingTracks` passe chaque minute, mais s'arrête aussitôt si la station n'a **aucune playlist jouable avec l'option d'interruption**. L'installation doit créer une playlist technique « Portail (heure stricte) » ⚠️ : vérifier qu'elle reste jouable sans jamais passer d'elle-même.
- **Historique** : les titres des playlists en mode jingle sont marqués non visibles. Ne pas s'appuyer sur les vues publiques pour prouver un passage.
- **Titre identique deux fois de suite** : AzuraCast l'ignore dans l'historique. Le placement interdit donc deux occurrences consécutives du même son.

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
- Envoie son état au portail toutes les 15 s : diffusion, niveaux, blanc, enregistrement, PC de secours.
- **Son enregistrement légal ne couvre que la sortie studio**, pas le H24. L'archive de référence est donc celle du portail (PIL-04), prise sur le flux public. Celle de l'encodeur reste un secours pour les directs.

## OnAir-Desk
- Pas de liaison directe en V1. AntennaLive sert de relais au studio.
- Conducteurs (ADR-13) : préparés dans AzuraPortail, exécutés dans AntennaLive. OnAir-Desk garde les scripts, le prompteur et la régie.
- Une ligne modifiée au studio pendant le direct ne remonte pas dans le conducteur préparé : le rapport d'émission montre l'écart.
- Le format de thème (`name`, `colors.primary`, `colors.secondary`) est repris pour importer le même fichier.

## Facturation (externe)
Le portail dit **ce qui a été diffusé**, l'outil externe **ce qui est dû**.
1. V1 : export CSV et JSON des campagnes closes.
2. V1 : API en lecture, clé dédiée limitée aux campagnes closes.
3. Plus tard : webhook `campaign.closed` et connecteur séparé, idempotent sur l'identifiant de clôture.

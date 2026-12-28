# Recette finale (étape 12d)

Une ligne à cocher par vérification : ce qu'on fait, ce qu'on doit obtenir, et la preuve.

- **Partie A** : jouée le 28/12/2026 sur un poste de développement, avec PostgreSQL, Mailpit et les simulateurs AzuraCast et studio. Elle prouve le comportement du portail, pas celui de l'antenne.
- **Partie B** : à jouer par le responsable, sur un vrai AzuraCast et au studio. **La mise en service attend la partie B.**

Pour chaque ligne de la partie B, noter la date, la version du portail, d'AzuraCast et du plugin, puis ce qui a été entendu et affiché. Une capture ou un extrait de journal sert de preuve.

## A. Joué ici

### A.1 Vérifications automatiques

| Fait | Commande | Résultat obtenu |
|---|---|---|
| [x] | `dotnet build` | 0 avertissement, 0 erreur |
| [x] | `dotnet test` | 1 377 réussis (711 règles, 248 infrastructure, 418 API), 0 échec |
| [x] | `dotnet format --verify-no-changes` | aucun écart |
| [x] | `npm --prefix web run lint`, `check`, `test`, `build` | aucun écart, 377 tests réussis |
| [x] | `vendor/bin/phpunit`, `composer audit` (plugin) | 82 réussis, aucune vulnérabilité connue |
| [x] | `deploy/tests/scenario.sh` sur l'image construite ici | « Tout est vert » (voir A.3) |

Non joué ici, laissé à la CI : `shellcheck`, l'analyse de l'image (Trivy), la recherche de secrets et de paquets vulnérables.

### A.2 Par module

Les preuves sont des fichiers de `tests/`. « Écran » : page ouverte avec les données de démonstration, captures dans `docs/guides/images/`.

| Fait | Module | Vérifié | Preuve |
|---|---|---|---|
| [x] | Comptes, droits, OTP (SOC-01, SOC-05) | invitation, connexion, OTP obligatoire, matrice des droits sur chaque route, limite de tentatives | `AccountTests`, `MandatoryOtpTests`, `OtpTests`, `RouteAccessTests`, `ShowScopeTests` ; écrans `commun-*` |
| [x] | Tableau de bord, journal, e-mails (SOC-02 à SOC-04) | blocs par rôle, traces avant et après, notifications | `DashboardTests`, `AuditTests`, `AuditCoverageTests`, `NotificationTests` |
| [x] | Sons et chroniques (CHR-01 à CHR-07) | envoi, contrôle, correction, placement, validation, expiration ; un chroniqueur ne peut pas imposer le mode strict (403) | `AudioTests`, `AudioCorrectionTests`, `SegmentRouteTests` ; écrans `chroniqueur-*` |
| [x] | Découpe et montage (CHR-08, CHR-09) | découpe non destructive, circuit de montage, dans Chromium seulement | `AudioEditTests`, `MontageTests` ; écrans `monteur-*` |
| [x] | Grille, conducteur, planning, studio (GRI-01 à GRI-06) | brouillon, publication, exceptions, changements d'heure, remplacements, réservations | `ScheduleTests`, `RundownTests`, `PlanningTests` ; écrans `responsable-grille`, `animateur-*`, `commun-studio` |
| [x] | Interventions H24 et enchaînements (VT-01 à VT-05) | rien ne part pendant un direct, calage figé, preuve du passage | `VoiceTrackTests`, `VoiceTrackChainTests`, `VoiceTrackCommandTest.php` |
| [x] | Publicité (PUB-01 à PUB-10) | campagnes, écrans, placement, règles par secteur, rattrapage, justificatif, clôture | `AdTests`, `AdBreakTests`, `AdPlacementTests`, `AdProofTests`, `AdClosureTests` ; écrans `commercial-*` |
| [x] | Musique (MUS-01 à MUS-06) | bibliothèque, playlists, horloges, écarts, part francophone, repères | `MusicTests`, `ClockTests`, `QuotaTests`, `PlaylistTests` ; écrans `musique-*` |
| [x] | Statistiques, relevé, archive, rapport (PIL-01, PIL-03 à PIL-06) | chiffres tirés du journal et des relevés, trous signalés | `StatisticsTests`, `ListenerHistoryTests`, `ArchiveTests`, `ShowReportTests` |
| [x] | Studio (STU-01 à STU-08) | association d'un appareil, copie de tous les sons du plan par le simulateur, journal unique, supervision | `DeviceTests`, `StudioContractTests`, `StudioSyncTests`, `SupervisionTests` |
| [x] | Thème et assistant (THE-01 à THE-04, INS-05) | identité, couleurs, logo, tests de liaison | `StationTests`, `SetupTests`, `LogoImageTests` ; écran `admin-assistant` |
| [x] | Résistance aux pannes | base coupée, secrets absents des journaux, en-têtes de sécurité | `DatabaseOutageTests`, `LogSecrecyTests`, `SecurityHeadersTests` |
| [x] | Rôles à l'écran | toutes les pages du menu ouvertes pour chaque rôle, aucune réponse en erreur | tournée des 51 pages, 28/12/2026 |

PIL-02 (messages et dédicaces) n'est pas développé (étape 11b en attente) : rien à recetter.

### A.3 Exploitation (INS-03, INS-04)

Par `deploy/tests/scenario.sh`, qui installe le portail dans un dossier jetable.

| Fait | Vérifié | Résultat |
|---|---|---|
| [x] | sauvegarde, puis clés gardées à part | vert |
| [x] | sinistre simulé, restauration comme sur une machine neuve (même machine) | vert |
| [x] | restauration refusée sans rien toucher | vert |
| [x] | mise à jour refusée pendant un direct (simulé) | vert |
| [x] | mise à jour cassée : retour automatique ; mise à jour réussie | vert |
| [x] | retour arrière avec un schéma plus récent ; ménage des sauvegardes | vert |

## B. À jouer sur un vrai AzuraCast et au studio

Hors heures d'écoute, avec le flux sous l'oreille. Prévoir une demi-journée.

### B.1 Liaison et diffusion

| Fait | Action | Résultat attendu | Preuve |
|---|---|---|---|
| [ ] | Installer le plugin, puis « Tester la liaison » dans l'assistant | AzuraCast et plugin « Joignable » | capture de la supervision |
| [ ] | Envoyer un son, le placer dans 15 minutes, le valider | il passe à la fin du titre en cours, puis « Diffusée » | écoute, heure au journal |
| [ ] | Même chose en mode strict | le titre est interrompu à l'heure dite, à quelques secondes près | heure entendue et heure affichée |
| [ ] | Écran publicitaire de deux spots avec ses jingles | un seul bloc, dans l'ordre, chaque spot prouvé | écoute, justificatif PDF |
| [ ] | Intervention H24, puis enchaînement titre, voix, titre | la voix passe au bon moment, musique baissée | enregistrement |
| [ ] | Horloge musicale attachée à un créneau pendant 1 h | les titres prévus passent, écarts respectés | titres prévus et journal |
| [ ] | Rattacher une playlist et changer son poids | AzuraCast montre la même valeur | capture des deux côtés |
| [ ] | Saisir des points de repère sur un titre | entendus au passage suivant | écoute |
| [ ] | Laisser l'archive tourner 24 h | aucune coupure, réécoute et extrait corrects | page Archive |
| [ ] | Activer l'historique d'audience (conservation AzuraCast assez longue) | totaux cohérents avec AzuraCast | capture des deux côtés |

### B.2 Studio : AntennaLive et encodeur

| Fait | Action | Résultat attendu | Preuve |
|---|---|---|---|
| [ ] | Associer AntennaLive et l'encodeur avec leur code | « Joignable », état de l'encodeur affiché | supervision |
| [ ] | Préparer un conducteur avec chronique et écran pub | sons présents au studio avant le direct, lancement visible | médiathèque AntennaLive |
| [ ] | Passer un direct : chronique, écran, marqueur, micro | passages prouvés au journal, marqueur sur l'archive, temps de parole plausible (PIL-05) | journal, rapport d'émission |
| [ ] | Remplacer un spot à la dernière minute | alerte au studio, accusé « Vu » | capture des deux côtés |
| [ ] | Revenir en H24 après le direct | les playlists et le plan reprennent | écoute |

### B.3 Pannes : l'antenne d'abord

Jouer les cinq lignes de [RECETTE_PANNES.md](RECETTE_PANNES.md) (portail, base, réseau vers AzuraCast, plugin, studio sans Internet).

| Fait | Coupure | Entendu | Affiché |
|---|---|---|---|
| [ ] | Portail, 30 min | | |
| [ ] | Base, 10 min | | |
| [ ] | Réseau portail vers AzuraCast, 30 min | | |
| [ ] | Plugin désactivé | | |
| [ ] | Studio sans Internet pendant un direct | | |

### B.4 Exploitation

Commandes détaillées : [guide d'exploitation](guides/exploitation.md).

| Fait | Action | Résultat attendu | Preuve |
|---|---|---|---|
| [ ] | `export-keys`, fichier et phrase rangés hors du serveur | deux emplacements distincts | noté par le responsable |
| [ ] | Activer les minuteurs, attendre une nuit et un mardi | sauvegarde et essai réussis | `journalctl` |
| [ ] | **Restauration sur une autre machine** : copier le dossier des sauvegardes, `import-keys`, `restore` | portail ouvert, connexion avec OTP, un son s'écoute | captures, durée mesurée |
| [ ] | **Pendant un vrai direct** : `update --version X.Y.Z` | refus, version inchangée, direct non touché | sortie du script, écoute |
| [ ] | La même mise à jour hors direct, puis `rollback` | les deux réussissent, antenne continue | sortie du script |
| [ ] | Provoquer un échec de sauvegarde (par exemple disque de sauvegarde en lecture seule) | e-mail aux admins, trace dans le journal système | e-mail, `journalctl` |

### B.5 Appareils des utilisateurs

| Fait | Action | Résultat attendu | Preuve |
|---|---|---|---|
| [ ] | Enregistrer et découper un son sur iPhone, Android et Firefox (CHR-07, CHR-08) | son écoutable et conforme | liste des appareils essayés |
| [ ] | Faire suivre son guide à un chroniqueur et à un animateur, sans aide | tâche réussie, points obscurs notés | notes |

### B.6 À confirmer avec la station

| Fait | Point |
|---|---|
| [ ] | Règle « alcool » et mentions par secteur (PUB-05) |
| [ ] | Obligations de part francophone (MUS-05) |
| [ ] | Format des relevés attendus par les organismes (QO-6) |

### B.7 Installation (INS-06)

Sur une machine virtuelle neuve, avec un instantané avant de commencer. Il faut d'abord publier une version (tag `v*`).

| Fait | Action | Résultat attendu | Preuve |
|---|---|---|---|
| [ ] | `install --dry-run` puis `install` sur **Debian 13** neuf, avec les vrais noms de domaine | terminé sans autre geste que les questions ; AzuraCast et le portail répondent en HTTPS | sortie du script, journal |
| [ ] | La même chose sur **Debian 12** | idem | idem |
| [ ] | Vérifier les certificats : `status`, puis le cadenas du navigateur | certificats Let's Encrypt valides des deux noms | capture |
| [ ] | Créer l'administrateur et la station dans AzuraCast, puis le premier admin du portail | OTP exigé avant tout réglage | captures |
| [ ] | Relancer `install` | aucun conteneur recréé, réglages inchangés | `docker ps` avant et après |
| [ ] | Recommencer depuis l'instantané, couper le réseau pendant le téléchargement, relancer | la reprise aboutit | journal |
| [ ] | Chercher dans `/var/log/azuraportail` les mots de passe, clés et liens | rien | commande et résultat |
| [ ] | Depuis une **autre machine** : joindre les ports 8080, 8443, 5432 et 8081 | tous injoignables | `nc -zv` |
| [ ] | Redémarrer le serveur | tout revient seul, le H24 et le pare-feu compris | `status` |
| [ ] | Écouter en 4G par l'adresse publique | AzuraCast montre l'adresse et le pays du téléphone | capture « Auditeurs » |
| [ ] | Dans AzuraCast, avec HTTPS devant : lecteur public, adresses des flux, envoi d'un fichier | adresses en `https://`, aucune erreur | capture |
| [ ] | Depuis le portail : « Tester la liaison » après avoir saisi la clé d'API | joignable par `host.docker.internal` | capture |
| [ ] | `uninstall`, en écoutant le flux, puis `install` | le flux ne coupe pas, les données reviennent | écoute |
| [ ] | Serveur `arm64`, seulement si la station en veut un | installation complète | sortie du script |
| [ ] | Créer le compte du portail dans AzuraCast avec les quatre droits, puis `link` | « Portail relié », dossier `portail/` créé, clé absente du journal et de l'écran | sortie du script |
| [ ] | `link` avec la clé d'un administrateur d'AzuraCast | refus « admin » : confirme la détection sur la vraie API | sortie du script |
| [ ] | Retirer un droit au compte, puis `link` | refus, réglages inchangés | sortie du script |
| [ ] | Hors antenne, avec un plugin plus récent : `update`, puis `plugin` | `update` le signale ; `plugin` redémarre, `azuracast:radio:restart` existe et les stations reviennent | écoute, sortie du script |
| [ ] | Sur une machine avec un AzuraCast autonome (80, 443, son certificat, musique) : `install --existing-azuracast` | `azuracast:backup` produit un fichier ; médias, playlists et réglages intacts ; durée de la coupure notée | sauvegarde, captures, écoute |
| [ ] | La même chose avec « toujours HTTPS » actif dans AzuraCast | le réglage est détecté et désactivé, aucune boucle de redirection | capture |

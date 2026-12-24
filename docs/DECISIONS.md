# Décisions (ADR courts)

Format : **ADR-n : titre** · statut · décision · raison. Ajouter en bas, ne pas réécrire l'historique. « Proposée » = à valider avant l'étape qui en dépend.

- **ADR-1 : Pas de fork d'AzuraCast** · proposée · Portail séparé et plugin. · Mises à jour simples ; le cœur n'a pas besoin d'être modifié pour le périmètre V1. Un fork resterait à étudier seulement si un point d'extension disparaissait.
- **ADR-2 : Stack** · acceptée · .NET 10, PostgreSQL, SvelteKit statique. · C# déjà utilisé pour AntennaLive et l'encodeur, Svelte pour OnAir-Desk.
- **ADR-3 : Plugin à part** · proposée · Dossier et licence propres, AGPL-3.0-or-later envisagée car il s'exécute dans AzuraCast. Rien n'est proposé au projet officiel. · Le projet AzuraCast restreint fortement le code généré par IA. Licence à faire confirmer.
- **ADR-4 : Le studio appelle le portail** · acceptée · AntennaLive et l'encodeur sont clients. · Portail distant, aucun port ouvert au studio.
- **ADR-5 : Hébergement** · acceptée · Même serveur qu'AzuraCast, à distance du studio.
- **ADR-6 : Un seul plan de diffusion** · acceptée · Pub, chroniques, secours et horloges passent par le même objet. · Un seul mécanisme de priorité, de preuve et de reprise à fiabiliser.
- **ADR-7 : Facturation externe** · acceptée · Le portail prouve, l'outil externe facture. Références externes et clôture figée dès la V1.
- **ADR-8 : Validation des chroniques au choix** · acceptée · Directe ou par un responsable, par émission, avec exception par personne.
- **ADR-9 : Une station par installation** · acceptée · `station_id` présent partout, mais une seule station en V1. · Évite une migration lourde plus tard sans payer le multi-station maintenant.
- **ADR-10 : Archive faite par le serveur** · proposée · Enregistrement du flux public. · L'encodeur n'enregistre que la sortie studio, donc pas le H24.
- **ADR-11 : Thème à deux couleurs** · acceptée sur le principe · Nom, logo et couleurs réglables, nuances calculées, couleurs d'état fixes. · Demande du responsable produit ; lisibilité garantie.
- **ADR-12 : OTP** · acceptée · Double authentification TOTP obligatoire pour les admins et les responsables d'antenne, facultative pour les autres (SOC-05). · Portail exposé sur Internet.
- **ADR-13 : Conducteurs** · acceptée · AzuraPortail pour la préparation, OnAir-Desk pour les scripts et le prompteur, AntennaLive pour l'exécution du direct. · Un seul maître par usage.
- **ADR-14 : Nom** · acceptée · AzuraPortail. Dépôt et fichiers : `azuraportail`. Voir QO-11 avant toute diffusion publique.
- **ADR-15 : Style** · acceptée · Tableau de bord clair à cartes arrondies, rail sombre, un seul accent, d'après la vidéo du 23/12/2026. Détail dans `UI.md`. · Demande du responsable produit.
- **ADR-16 : File de travaux** · acceptée · Table `job` dans PostgreSQL, sans outil externe. `station_id` y est facultatif, seule exception à ADR-9. · Certains travaux existent avant la création de la station.
- **ADR-17 : Sessions et mots de passe** · acceptée · Session en base avec jeton opaque, sans ASP.NET Identity ni JWT. Argon2id par NSec.Cryptography (MIT, libsodium ISC). · Un droit retiré s'applique à la requête suivante ; .NET ne fournit pas Argon2id.
- **ADR-18 : Premier admin à l'installation** · acceptée · Créé par la commande `create-admin`, appelée par le script d'installation, jamais par une page web. · Demande du responsable produit ; aucune fenêtre pendant laquelle un inconnu pourrait prendre le portail.
- **ADR-19 : E-mails** · acceptée · Envoyés par le worker depuis la file, par MailKit (MIT, MimeKit MIT), contenu chiffré avec une clé hors base. Le lien d'invitation reste montré à l'admin. · Le `SmtpClient` de .NET est déconseillé et ignore le TLS implicite ; un SMTP en panne ne doit rien bloquer ; les jetons ne sont jamais en clair dans la base.
- **ADR-20 : Codes OTP** · acceptée · TOTP écrit dans le projet (RFC 6238, testé sur ses vecteurs), sans paquet .NET. Un code ouvre les actions sensibles pendant 10 min dans la session. QR code dessiné dans le navigateur par `qrcode-generator` (MIT, sans dépendance). · Un code par action imposerait jusqu'à 30 s d'attente, puisqu'il ne sert qu'une fois ; le secret ne part chez aucun tiers.
- **ADR-21 : Thème calculé par le serveur** · acceptée · Nuances et contrastes dans `Core`, servis par `/api/theme.css` avant l'affichage ; l'aperçu passe par la même règle. Apparence par personne dans le navigateur. Images décodées puis réencodées par SkiaSharp (MIT, Skia BSD-3) et gardées en base. · Une seule règle de lisibilité, aucun script en ligne, et la sauvegarde de la base suffit à les retrouver.
- **ADR-22 : Contrat studio** · acceptée · OpenAPI écrit à la main, en JSON, qui fait foi ; un test vérifie que les routes servies sont celles non marquées `planned`. · Aucun paquet à ajouter, et le contrat existe avant le code des routes suivantes.
- **ADR-23 : Icônes, police et fichier de thème** · acceptée · Icônes `@lucide/svelte` (ISC) et police Outfit par `@fontsource-variable/outfit` (OFL-1.1), incluses dans le site, sans appel à un tiers. Export du thème limité à `name` et `colors`. · Le schéma de thème d'OnAir-Desk refuse tout champ en plus.
- **ADR-24 : Fin d'un passage coupé par un direct** · acceptée · Ramenée à la connexion de l'animateur, pour les sons du plan comme pour la musique. · AzuraCast compte sinon tout le direct ; sous-compter de quelques secondes vaut mieux qu'une fausse preuve.
- **ADR-25 : Sons du plan sans fondu** · acceptée · Annotés par le plugin, joués en entier. · Le fondu par défaut fait se chevaucher les spots de trois secondes.
- **ADR-26 : Heure stricte par une tâche du plugin** · acceptée · Le plugin envoie lui-même les sons stricts à Liquidsoap, sans playlist technique. · Rien à créer à l'installation, et personne ne peut couper l'heure stricte en désactivant une playlist. Dépend de classes internes d'AzuraCast, à revérifier à chaque montée de version.
- **ADR-27 : Jugement d'un passage** · acceptée · « Diffusé » si chaque son est prouvé en entier, à 2 s près ; « manqué » ou « partiel » seulement 15 min après la fenêtre et la durée de l'élément, si le journal a été relu au-delà. Un son coupé par une heure stricte puis repris est diffusé, avec une marque `interrupted`. Une preuve tardive corrige le jugement. · Le contrat arrondit à la seconde, et une panne de collecte ne doit pas créer de faux manqué.
- **ADR-28 : Une chronique est une émission courte** · acceptée · Même table `show` avec `kind`, image et état actif ; animateurs et chroniqueurs sont les rôles de la fiche. La couleur quitte la fiche : elle désignera le type de contenu dans la grille. · Demande du responsable produit ; les droits par émission s'appliquent sans doublon.
- **ADR-29 : Pas de quota de dépôt** · acceptée · 500 Mo et 3 h par fichier, sans plafond par personne ; l'espace libre du disque est surveillé. · Demande du responsable produit.
- **ADR-30 : Envoi par morceaux écrit dans le projet** · acceptée · Pas de protocole tus ni de paquet. FFmpeg, installé dans l'image depuis la distribution (GPL), est lancé comme programme séparé. · Cinq routes suffisent, et aucune dépendance NuGet ou npm de plus.
- **ADR-31 : Correction audio retenue d'office** · acceptée · Le portail fabrique une version corrigée (blancs, canal muet, gain constant, limiteur léger) et la retient sans attendre un clic. L'original reste disponible. Cible -16 LUFS / -1 dBTP, réglable par station. · Sans cela, des sons partiraient non corrigés. Un gain constant garde la dynamique de la voix, contrairement à `loudnorm`.
- **ADR-32 : Chronique et plan** · acceptée · La chronique garde sa propre table ; seule une version validée part à AzuraCast et entre au plan, par un travail de fond. Changer le son ou le texte annule la validation, sauf en mode direct ; changer l'heure la garde. Le conflit prévient sans bloquer, sauf un son sur lui-même. · Le plan ne contient que ce qui doit passer, et AzuraCast en panne n'empêche pas de travailler.
- **ADR-33 : Expiration et son de secours** · acceptée · La validité est portée par le son et borne la fenêtre de départ au plan. Le secours est un élément `fallback` publié 48 h à l’avance, dont la chronique reprend l’identifiant ; la version du secours est figée par le responsable qui la choisit. · Aucun changement du plugin ni du contrat studio, jamais les deux à l’antenne, et le secours passe même portail arrêté.
- **ADR-34 : Grille par versions** · acceptée · Une version porte sa semaine type et ses exceptions ; revenir en arrière recopie une version dans le brouillon, qui repasse par la publication. La grille publiée fait référence mais ne pilote ni AzuraCast ni AntennaLive avant les horloges (10d). La publication liste les chroniques touchées sans les déplacer. · L'historique n'est jamais réécrit, et une chronique validée ne bouge pas sans décision humaine.

## Questions ouvertes
| N° | Question | Avant l'étape | Proposition |
|---|---|---|---|
| QO-2 | Licence du portail | 12d | |
| QO-6 | Formats de relevés SACEM, SCPP, SPPF | 11a | CSV générique |
| QO-7 | Durée de conservation de l'archive | 08a | 90 jours, comme l'encodeur |
| QO-8 | Outil de facturation visé | 08c | Export générique |
| QO-9 | Installation neuve seulement, ou aussi à côté d'un AzuraCast existant ? | 12e | Les deux, le mode existant sans rien modifier d'office |
| QO-10 | Noms de domaine du portail et d'AzuraCast | 12e | `portail.` et `radio.` |
| QO-11 | Le nom, proche d'« AzuraCast », peut-il être utilisé publiquement ? | 12d | Usage interne sans changement ; avant diffusion, demander l'accord du projet AzuraCast ou choisir un autre nom, et afficher « projet indépendant » |

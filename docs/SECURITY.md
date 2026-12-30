# Sécurité et droits

Le portail est **exposé sur Internet**. C'est la différence principale avec les outils du studio.

## Rôles
Cumulables. Portée : toute la station ou une liste d'émissions.

| Action | Chroniqueur | Monteur | Animateur | Program. musical | Resp. antenne | Commercial | Admin |
|---|---|---|---|---|---|---|---|
| Déposer et placer ses sons | ses émissions | non | ses émissions | non | oui | non | oui |
| Voir les sons des autres | non | tâches confiées | ses émissions | non | oui | non | oui |
| Valider une chronique | non | non | si délégué | non | oui | non | oui |
| Conducteur | lecture | non | ses émissions | lecture | oui | non | oui |
| Publier la grille | non | non | non | non | oui | non | oui |
| Bibliothèque, rotations | non | non | lecture | oui | lecture | non | oui |
| Tranches et seuils de la part francophone | non | non | non | non | oui | non | oui |
| Campagnes, justificatifs | non | non | non | non | lecture | oui | oui |
| Valider campagnes et spots | non | non | non | non | oui | non | oui |
| Clore et ajuster une campagne | non | non | non | non | oui | non | oui |
| Écrans publicitaires et jingles | non | non | non | non | oui | lecture | oui |
| Écouter l'archive | ses passages | non | ses émissions | non | oui | extraits de campagne | oui |
| Statistiques d'audience | non | non | ses émissions | non | oui | non | oui |
| Relevé des titres et ses formats | non | non | non | oui | oui | non | oui |
| Modérer les messages | non | non | ses émissions | non | oui | non | oui |
| Planning : ses disponibilités, absences, remplacements | non | non | ses émissions | non | oui | non | oui |
| Planning de l'équipe, approbation | non | non | non | non | oui | non | oui |
| Réserver le studio | oui | oui | oui | non | oui | non | oui |
| Annuler la réservation d'autrui | non | non | non | non | oui | non | oui |
| Réglages, comptes, appareils | non | non | non | non | non | non | oui |

La matrice est du code testé (`AccessMatrix`) : un test par case. Lecture des cases :
- Archive : l'animateur écoute les créneaux de ses émissions selon la grille en vigueur **ce jour-là**, le chroniqueur ses passages **prouvés**, avec 10 s de marge de chaque côté. Le commercial n'a que les extraits des passages prouvés des campagnes qu'il a créées, choisis passage par passage (jamais par heures), avec la même marge ; le reste de l'archive lui est fermé. Chaque téléchargement est inscrit au journal (`archive.extracted`), l'écoute depuis un compte ne l'est pas, celle depuis le studio l'est.
- Bibliothèque : elle n'appartient à aucune émission, sa lecture est donc ouverte à un rôle limité à une émission. La modifier exige le rôle sur toute la station. Écrire un tag réécrit le fichier dans AzuraCast : chaque changement va au journal avec l'avant et l'après.
- Interventions H24 : programmer suit le droit de déposer sur l'émission. Choisir les titres d'un enchaînement (VT-03) demande en plus la lecture de la bibliothèque. Le calage (VT-04) suit les mêmes droits et n'ouvre pas la saisie des repères. Son écoute passe par les routes de pré-écoute existantes, chacune avec son contrôle.
- Émissions préparées (VT-06 à VT-08) : liste d'un créneau avec émission, droit de programmer une intervention sur cette émission **et** lire la bibliothèque. Sans émission : programmateur musical, responsable d'antenne, admin. Chaque voix reste un son d'une émission où la personne peut programmer. Sans droit, la réponse est « introuvable », pour ne rien révéler.
- Une intervention ne passe pas par une validation, mais le son d'une chronique en attente ou refusée ne peut pas en être une. Un refus retire du plan les interventions de ce son pas encore parties.
- Points de repère : mêmes droits que la bibliothèque, écoute du titre comprise. Le son passe par le portail, jamais par une adresse d'AzuraCast ; la copie de l'original est effacée dès l'analyse, la pré-écoute après 7 jours. Le fichier est analysé comme un dépôt : 500 Mo et 3 h au plus.
- Playlists : une playlist non rattachée est en lecture seule, quel que soit le rôle. Rattachement, réglages et contenu dicté vont au journal. La part francophone se lit avec la bibliothèque.
- Conducteur : sans droit de lecture sur l'émission, il répond « introuvable ».
- Personne ne valide la campagne ou le spot qu'il a saisi, admin excepté. Les spots ne s'écoutent que par les routes des campagnes.
- Placer ou retirer un spot d'un écran à la main suit le droit d'écriture des écrans, et va au journal.
- Les règles par secteur se lisent avec les écrans ; seul l'admin les modifie ou les confirme, avec un code récent. Valider un spot à mention obligatoire est refusé sans confirmation de la mention.
- « À l'antenne » est ouverte à tout compte actif. Sa supervision est réservée à qui publie la grille. Hors supervision, les éléments du plan pas encore à l'antenne y sont sans titre, ceux de la file compris ; la musique des horloges garde le sien.
- Contrôle d'un placement : un créneau occupé n'est nommé qu'à qui voit son émission, ou à la supervision pour le reste du plan. Exclure un passage du contrôle demande le droit de le modifier.
- `/health` et `/health/worker` sont sans authentification et ne disent que « en état » ou un code. L'état de l'encodeur n'est accepté que d'un appareil `encoder` et n'est montré qu'à la supervision.
- Montage (CHR-09) : le monteur passe par `/api/montage` seulement, les routes des sons lui restent fermées. Sur une tâche ouverte à tous (rôle Monteur couvrant l'émission), il lit les consignes et écoute le brut. Sur la sienne : brut écoutable et téléchargeable (chaque téléchargement au journal, `montage.source_downloaded`), rendus, commentaires. Acceptée : titre, émission et dates seulement. Réattribuée ou annulée : « introuvable ». Décider (accepter, renvoyer, réattribuer, annuler) suit le droit de choisir la version du son.
- Personne ne valide une chronique dont il a monté la version retenue, admin excepté.
- Planning et réservation : ce qui est à soi ne dépend pas de la portée du rôle (un animateur d'une seule émission gère son planning, un chroniqueur réserve). Voir l'équipe, approuver et annuler chez autrui exigent le rôle sur toute la station.
- Absences : la personne et les responsables les voient ; les co-animateurs en voient les dates. La liste des collègues sollicitables dit seulement « disponible » : elle ne distingue pas un absent.
- Remplacement : seul le collègue sollicité répond, et personne n'approuve un remplacement qui le concerne, admin excepté. Approuvé, il ouvre au remplaçant le conducteur de ce créneau seulement, en écriture.
- Réservations (nom, horaire, motif) : visibles de tout compte actif.
- Statistiques : l'animateur ne voit que les émissions et chroniques couvertes par son rôle ; les tranches horaires portent sur la station et demandent le rôle sur toute la station. Historique (PIL-06) : même règle, export CSV compris ; la station entière est fermée à l'animateur, même de toutes les émissions, et un refus ne dit pas si l'émission existe.
- Relevé des titres : droit sur toute la station. Les formats d'export vont au journal. Chaque cellule du CSV est neutralisée contre les formules.
- La portée du rôle s'applique toujours : « oui » pour un rôle limité à une émission vaut pour cette émission seulement.
- « Ses émissions » : l'action vise une émission précise. Un rôle donné pour toute la station couvre toutes les émissions.
- Case conditionnelle (tâche confiée, délégation, ses passages, extraits) : refusée tant que la route n'a pas vérifié la condition.
- Le rôle admin vaut toujours pour toute la station.
- Délégation de validation : case « peut valider » d'un animateur sur une fiche (`show_member_policy`), réglée par un admin avec un code récent.
- Personne ne valide son son (auteur, personne qui l'a placé ou propriétaire du fichier), admin excepté, et c'est journalisé. Les rendez-vous récurrents et le mode strict sont réservés aux responsables d'antenne et aux admins.
- Chaque route déclare sa règle d'accès. Une route sans règle est refusée à tous, et un test échoue.

## Comptes et sessions
- Premier admin créé **à l'installation** par `create-admin`, depuis le serveur seulement. Aucune page web ne permet de le créer. L'étape « admin » de l'assistant de configuration (INS-05) ne fait que vérifier.
- Assistant de configuration : toutes ses routes exigent l'admin avec OTP. Les tests de liaison ne reçoivent aucun paramètre (seuls les réglages du serveur sont joints), AzuraCast n'est que lu, par des routes authentifiées, l'e-mail d'essai ne part qu'à l'admin connecté, 10 essais par personne sur 15 min. Ni clé, ni identifiant, ni mot de passe, ni message d'erreur distant ne sont renvoyés ou journalisés.
- Création sur invitation (lien à usage unique, 48 h). Pas d'inscription libre. Le jeton suit `#` dans le lien : il n'arrive pas dans les journaux du serveur.
- Mot de passe oublié : un admin crée un nouveau lien, ce qui ferme les sessions de la personne. L'ancien mot de passe reste valable jusqu'à l'utilisation du lien. L'OTP reste en place : un nouveau mot de passe n'en dispense jamais.
- Argon2id (64 Mio, 3 passes), 12 à 200 caractères, refus des mots de passe courants, des répétitions et de l'adresse e-mail.
- Corps des routes ouvertes sans session (connexion, invitation, association) : 4 Ko. Tout corps de requête : 6 Mo au plus, juste au-dessus d'un morceau d'envoi.
- Cookie `HttpOnly`, `Secure`, `SameSite=Lax`, en-tête `X-CSRF-Token` pour toute écriture, session de 12 h, révocable. Compte et droits relus en base à chaque requête.
- Limitation sur 15 min : 10 tentatives par compte, 50 par adresse (par réseau /64 en IPv6). Réponse identique que le compte existe ou non. Compteurs en mémoire : remis à zéro au redémarrage.
- Adresse du visiteur lue dans `X-Forwarded-For` seulement si l'appel vient d'un réseau de `Portal:TrustedProxies`.
- Le dernier admin en service ne peut être ni supprimé, ni désactivé, ni privé de son rôle. Un admin compte seulement s'il a choisi son mot de passe et activé l'OTP.
- Alerte par e-mail à toute connexion d'un admin ou d'un responsable depuis un nouvel appareil. L'appareil est le navigateur, reconnu par un cookie `__Host-` de 400 jours dont seule l'empreinte est en base. Aucune adresse IP n'est conservée.

## Journal et e-mails
- Journal des actions : lecture et export réservés à l'admin, aucune route d'écriture, protection aussi dans la base. Les valeurs avant / après sont choisies champ par champ : ni mot de passe, ni jeton, ni empreinte. Export CSV neutralisé contre les formules de tableur.
- Un e-mail en attente peut porter un lien secret : son contenu est chiffré (AES-256-GCM) avec `Portal:SecretKey`, 32 octets aléatoires hors de la base. L'API et le worker refusent de démarrer sans elle ou sans `Portal:PublicUrl`.
- Rapport d'émission (PIL-05) : PDF joint, envoyé aux seuls animateurs de l'émission ; il porte des chiffres d'audience et sort donc du portail. Consultation et téléchargement contrôlés par émission, comme les statistiques.
- SMTP : STARTTLS ou TLS exigé. Le mode sans chiffrement refuse tout identifiant et ne sert qu'aux tests locaux.

## Double authentification (SOC-05)
- **Obligatoire** pour les admins et les responsables d'antenne. Facultative pour les autres.
- Code à usage unique (TOTP, RFC 6238) par application : 6 chiffres, 30 s, un pas de tolérance. Ni SMS, ni e-mail.
- Attribution d'un rôle concerné : accès au portail limité à l'écran d'activation tant que l'OTP n'est pas en place. Les droits du rôle ne s'appliquent qu'après, ceux de ses autres rôles non plus.
- Connexion : le mot de passe ouvre une session **en attente** de 10 min, sans aucun droit. Elle ne permet que de saisir le code ou de se déconnecter, pas d'activer un autre téléphone.
- 10 codes de secours à usage unique, montrés une fois, stockés hachés.
- Secret TOTP chiffré en base, clé hors de la base. Un code déjà utilisé est refusé. Échecs comptés par compte, en base : au 5e puis à chacun des suivants, blocage de 1, 5, 15 puis 60 min, jusqu'au prochain code juste.
- Activation ou changement de téléphone : confirmé par un premier code, l'ancien téléphone marche jusque-là. Les autres sessions sont fermées et les codes de secours remplacés.
- Désactivation refusée tant qu'un rôle exige l'OTP.
- Code redemandé s'il date de plus de 10 min dans la session, connexion comprise (`RequireRecentCode`, ADR-20), pour : gérer les comptes et les droits, associer un appareil, voir ou créer une clé d'API, désactiver l'OTP.
- Appareil de confiance : 30 jours au plus, révocable, jamais pour les actions ci-dessus. Oublié aussi quand les sessions de la personne sont fermées : nouveau lien, nouveau mot de passe, compte désactivé, OTP réinitialisé.
- Téléphone perdu : réinitialisation par un **autre** admin, journalisée, avec e-mail à l'intéressé. Elle ferme ses sessions. Dernier recours sur le serveur : `azuraportail.sh reset-otp <e-mail>`. Voir [exploitation](guides/exploitation.md#seul-admin-bloqué).
- Les appareils du studio utilisent leur jeton, pas l'OTP.

## Appareils du studio
- Association par code à usage unique (10 min), puis jeton de 256 bits, un par appareil, stocké haché, révocable.
- Code de 8 caractères ; `/pair` limité à 50 essais par adresse sur 15 min, compteur distinct des connexions.
- Les routes du studio ignorent les sessions : seul le jeton d'appareil compte.
- Un son n'est servi que s'il est dans le plan des 48 h, et à AntennaLive seulement.
- Portée minimale : AntennaLive ne voit que le plan, les conducteurs, les messages, l'archive de l'antenne et les créneaux « enregistré », et n'écrit de fichiers que pour ces créneaux ; l'encodeur n'envoie que son état.
- Émissions enregistrées (PAD-03) : un appareil `antenna_live` dépose pour tout créneau « enregistré » de la station, sans la matrice des rôles. Mêmes contrôles qu'un dépôt fait dans le portail : 500 Mo, 3 h, 20 parties, réserve de disque, décodage par FFmpeg bridé, gel 1 h avant. En plus, le fichier entier doit avoir le `sha256` déclaré, sinon il est effacé. Une émission déposée dans le portail est introuvable pour le studio : il n'en voit que le créneau, le titre et l'état, et ne peut que la remplacer en la nommant.
- **Un jeton volé peut mettre du son à l'antenne** sur un créneau « enregistré » pas encore figé, puisque rien n'est validé (ADR-83). Garde-fous : l'équipe de l'émission et les responsables sont prévenus à la première réception et au remplacement, chaque écriture est au journal au nom de l'appareil, l'émission se supprime dans le portail jusqu'au gel. Une nouvelle version d'une émission déjà reçue est au journal, sans notification. Révoquer l'appareil coupe ses envois à la requête suivante, mais ne retire pas ce qu'il a déjà déposé : supprimer l'émission.
- Archive (PIL-04) : un appareil `antenna_live` entend toute l'archive de sa station, en lecture seule, sans la matrice des rôles. Chaque période écoutée est au journal (`archive.listened` : appareil, début, fin), une entrée au plus par période sur 10 min. Un jeton volé ouvre toute la durée conservée : révoquer l'appareil coupe l'accès à la requête suivante.

## Clés d'API de facturation
- Créées et révoquées par un admin avec un code récent. La clé (256 bits, préfixe `azp_`) est montrée une seule fois ; la base ne garde que son empreinte, les journaux ni l'une ni l'autre.
- En-tête `Authorization: Bearer`, seules routes ouvertes : `/api/billing/v1/`, en lecture, campagnes closes. Ces routes ignorent les sessions.
- Pas de limite d'essais : 256 bits ne se devinent pas.

## Flux iCal personnel
- `GET /api/calendar/<jeton>.ics`, sans session : le jeton de 256 bits est la seule preuve. La base n'en garde que l'empreinte, il est montré une fois.
- Remplacer l'adresse ou la révoquer coupe l'ancienne. Un compte désactivé ou supprimé répond « introuvable ». Un nouveau mot de passe ne la révoque pas.
- Contenu : ses créneaux, ses absences et ses réservations. Aucun nom d'autrui.
- Limitation sur 15 min : 10 lectures par adresse secrète, 50 par adresse réseau.
- Le jeton est dans le chemin : ne pas activer les journaux d'accès de Caddy, ou y masquer `/api/calendar/`.

## Fichiers envoyés
- Type vérifié par décodage, pas par extension. 500 Mo et 3 h au plus par défaut.
- Nom d'origine conservé en base seulement ; fichiers nommés par UUID, hors de la racine web.
- Lecture par route contrôlée, jamais par adresse publique.
- SVG refusé pour le logo : PNG ou WebP, réencodé côté serveur, 2 Mo et 4096 pixels de côté au plus.
- Le nom, le slogan, le fuseau, le logo et la feuille du thème sont publics : la page de connexion les affiche.
- Fichier de thème importé : 4 Ko au plus, champs connus seulement, couleurs `#RRGGBB`, rien n'est enregistré avant validation.
- Un envoi est relu et verrouillé avant chaque écriture, la clôture et l'abandon prennent le même verrou. L'empreinte SHA-256 relevée à l'analyse est vérifiée avant tout envoi à AzuraCast : un fichier différent ne part pas.
- L'image repose sur Debian, dont FFmpeg est suivi par une équipe de sécurité, avec le runtime .NET officiel par-dessus. Ne pas revenir à un paquet sans correctifs : l'analyse de l'image en CI (`ignore-unfixed`) ne le signalerait pas. La reconstruction applique les correctifs publiés.
- Aucun quota par personne (ADR-29). Un envoi ou un morceau qui laisserait moins de 1 Go libre est refusé, et les admins sont prévenus chaque nuit au-delà de 80 % d'occupation.
- La conversion d'une prise n'entame pas la réserve du disque. Faute de place, la prise est gardée telle quelle et reprise 15 min plus tard.
- Prise au micro : WebM, MP4 et Ogg (Opus, Vorbis ou AAC, un seul flux audio) ne sont ouverts que pour un envoi déclaré comme prise, puis convertis en FLAC. Ce drapeau vient du navigateur : il évite les fichiers hors liste, pas un envoi forgé, qui passe par les mêmes brides.
- Copie locale d'une prise : dans le navigateur, sans chiffrement, proposée au seul compte qui l'a faite, effacée à l'envoi confirmé ou à l'abandon.
- Découpe : mêmes droits que choisir la version d'un son (son auteur s'il peut encore déposer, ou un responsable ; campagnes en écriture pour un spot, écrans pour un jingle). Les points sont des entiers bornés côté serveur avant d'entrer dans un filtre FFmpeg, et chaque demande est au journal (`audio.edited`).
- FFmpeg : formats et codecs d'une liste fermée, protocoles `file` et `pipe` seulement, mémoire bridée (`-max_alloc`), 10 min au plus (30 pour le seul rendu d'une version), arguments en liste. Ses messages ne sont pas journalisés.
- Image d'une fiche : PNG, JPEG ou WebP, 2 Mo et 4096 px au plus, réencodée en WebP sans métadonnées, visible des seules personnes qui voient la fiche.
- Ajouter une personne à une fiche lui donne un rôle : admin et code récent exigés, comme pour les comptes.
- Émission enregistrée (PAD-01) : mêmes contrôles et mêmes limites que tout dépôt, 20 parties au plus. Écrire demande de pouvoir déposer un son sur l'émission du créneau ; lire, cela ou voir les sons des autres. Sans droit : « introuvable ». Rien ne change à partir de 1 h avant le créneau. Une partie n'est pas un son de l'émission : les routes des sons ne la servent pas. Reçue du studio : voir « Appareils du studio ». La diffusion (PAD-04) n'ajoute aucune route d'écriture : elle suit la grille et le dépôt. L'écran de l'émission donne l'heure et la durée des écrans et chroniques du créneau, jamais leur nom, à qui peut la lire. Sur l'écran d'antenne, le nom des parties n'est montré qu'à la supervision.

## Exposition
- Seuls Caddy (80, 443), les ports de flux AzuraCast et SFTP si activé sont publics. PostgreSQL ne l'est jamais.
- Grille publiée : `GET /api/public/schedule` est ouvert à tous et lisible depuis un autre site (`Access-Control-Allow-Origin: *`). Il donne le nom de la station et des émissions et les horaires, jamais un nom de personne ni le brouillon.
- **Docker contourne `ufw`** pour les ports publiés : filtrer dans la chaîne `DOCKER-USER`.
- En-têtes, posés par l'API (ADR-67) : CSP (tout vient du portail, seul le script de la page est admis par son empreinte ; les attributs `style` restent permis), HSTS d'un an sur les appels HTTPS, `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`. HSTS demande que Caddy figure dans `Portal:TrustedProxies`, comme la limitation par adresse.
- Conteneurs : utilisateur non root (en place dans l'image).
- Conteneurs du portail et Caddy : système de fichiers en lecture seule, `cap_drop: ALL` (cinq capacités rendues à PostgreSQL, `NET_BIND_SERVICE` à Caddy), `no-new-privileges`, limites de mémoire.
- 8080 et 8443 d'AzuraCast fermés à l'extérieur par la chaîne `AZURAPORTAIL` (`DOCKER-USER` et `INPUT`), reposée à chaque démarrage de Docker. Aucun pare-feu n'est activé, SSH n'est pas touché.
- Caddy : aucun journal d'accès ; dans ses erreurs, l'adresse du calendrier personnel est masquée et `X-Api-Key` retiré.
- Au reverse proxy, seules les routes du plugin sont fermées à l'extérieur. Le reste de l'API d'AzuraCast reste ouvert, car son interface et AntennaLive en ont besoin : à réduire après essai sur une vraie instance ⚠️.
- CI : Trivy (image et dépendances), recherche de secrets, `dotnet list package --vulnerable`. Seul le travail de publication, sur les étiquettes de version, peut écrire dans le registre.
- Images épinglées par empreinte, mises à jour par Dependabot. À relever à la main : Caddy (`deploy/proxy.yml`) et les services de la CI.

- La clé d'API d'AzuraCast ne circule qu'en `https`, sauf vers la machine même ou un réseau interne autorisé par `AzuraCast:AllowHttp`.
- La clé de développement du dépôt est refusée au démarrage hors `Development`. `Portal:TrustedProxies` vide y est signalé au journal.
- Les adresses e-mail sont retirées des erreurs de tâches de fond, au journal comme en base.

## Sauvegardes
- Chiffrées et authentifiées avec `age`. `Portal:SecretKey` n'y est jamais : seule son empreinte, pour refuser une restauration avec une autre clé.
- La clé de lecture est aussi sur le serveur (`/etc/azuraportail/backup.key`, 600, root), sans quoi l'essai automatique est impossible (ADR-70). Les copies distantes sont protégées, pas contre une personne déjà root sur le serveur.
- Après restauration ou retour à la base d'avant : sessions, appareils de confiance et invitations effacés, e-mails en attente abandonnés, entrée au journal. L'OTP reste exigé. Comptes, appareils et clés d'API révoqués entre-temps redeviennent valables : à revoir à la main.
- Une donnée personnelle effacée du portail reste dans les sauvegardes environ quatre semaines.
- Pendant une opération, la base est écrite en clair dans un dossier réservé à root, effacé à la fin.

## Vérifications automatiques (étape 12a)
- `MandatoryOtpTests` : chaque route servie, lue dans l'application, refuse un admin ou un responsable d'antenne sans code saisi ou sans OTP, en `Development` comme en `Production`. La liste des actions à code récent est figée.
- `ShowScopeTests` : tous les rôles sur une émission n'ouvrent rien d'une autre. Une nouvelle route à paramètre doit y être attaquée ou justifiée.
- `LogSecrecyTests`, `SecurityHeadersTests`, `DatabaseOutageTests`.
- Sans OTP par nature : appareils du studio, clés de facturation, flux iCal (lecture de son propre planning).

## Risques connus
- Dix essais sur l'e-mail d'un compte bloquent sa connexion 15 min, y compris pour son titulaire.
- Un relevé des titres sur un an est construit en mémoire, un à la fois, sous un plafond : voir `CHARGE.md`.

## Données personnelles
| Donnée | Conservation par défaut |
|---|---|
| Messages d'auditeurs | 30 jours, puis effacement |
| Journal des actions | 12 mois |
| Absences, remplacements, réservations | 12 mois après leur fin, sans motif d'absence |
| Archive d'antenne | 90 jours, réglable de 31 à 365 ⚠️ |
| Adresses IP des auditeurs | Jamais copiées depuis AzuraCast : le plugin ne rend que des totaux (ADR-63). AzuraCast, lui, les garde 60 jours (`history_keep_days`), ce que l'historique d'audience exige : à dire dans la politique de confidentialité de la station |
| Historique d'audience | Sans limite : totaux par période, lieu et appareil. Une petite audience reste montrée telle quelle, une ville avec un seul auditeur comprise : accès réservé (PIL-06) |

Formulaire auditeur : mention d'information et lien vers la politique de confidentialité, à fournir par la station.

## Règles d'antenne à vérifier par la station
Ce document n'est pas un avis juridique. À confirmer avec l'Arcom :
- identification des écrans par un signal sonore avant et après ;
- conservation de l'antenne et du conducteur pendant un mois au moins ;
- publicité pour l'alcool à la radio : autorisée de 0h à 17h, et de 0h à 7h le mercredi (article R3323-1 du Code de la santé publique) ;
- mentions obligatoires par secteur (crédit, jeux d'argent, automobile, santé).

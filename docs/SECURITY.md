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
| Campagnes, justificatifs | non | non | non | non | lecture | oui | oui |
| Écouter l'archive | ses passages | non | ses émissions | non | oui | extraits de campagne | oui |
| Modérer les messages | non | non | ses émissions | non | oui | non | oui |
| Réglages, comptes, appareils | non | non | non | non | non | non | oui |

La matrice est du code testé : un test par case.

## Comptes et sessions
- Création sur invitation (lien à usage unique, 48 h). Pas d'inscription libre.
- Argon2id, 12 caractères au moins, refus des mots de passe les plus courants.
- Cookie `HttpOnly`, `Secure`, `SameSite=Lax`, jeton anti-CSRF, session de 12 h, révocable.
- Limitation par compte et par adresse. Réponse identique que le compte existe ou non.
- Alerte par e-mail à toute connexion d'un admin ou d'un responsable depuis un nouvel appareil.

## Double authentification (SOC-05)
- **Obligatoire** pour les admins et les responsables d'antenne. Facultative pour les autres.
- Code à usage unique (TOTP, RFC 6238) par application : 6 chiffres, 30 s, un pas de tolérance. Ni SMS, ni e-mail.
- Attribution d'un rôle concerné : accès au portail limité à l'écran d'activation tant que l'OTP n'est pas en place. Les droits du rôle ne s'appliquent qu'après.
- 10 codes de secours à usage unique, montrés une fois, stockés hachés.
- Secret TOTP chiffré en base, clé hors de la base. Un code déjà utilisé est refusé. 5 échecs : blocage progressif.
- Code redemandé pour : gérer les comptes et les droits, associer un appareil, voir ou créer une clé d'API, désactiver l'OTP.
- Appareil de confiance : 30 jours au plus, révocable, jamais pour les actions ci-dessus.
- Téléphone perdu : réinitialisation par un **autre** admin, journalisée, avec e-mail à l'intéressé. Dernier recours sur le serveur : `azuraportail.sh reset-otp <e-mail>`.
- Les appareils du studio utilisent leur jeton, pas l'OTP.

## Appareils du studio
- Association par code à usage unique (10 min), puis jeton de 256 bits, un par appareil, stocké haché, révocable.
- Portée minimale : AntennaLive ne voit que le plan, les conducteurs et les messages ; l'encodeur n'envoie que son état.

## Fichiers envoyés
- Type vérifié par décodage, pas par extension. 500 Mo et 3 h au plus par défaut.
- Nom d'origine conservé en base seulement ; fichiers nommés par UUID, hors de la racine web.
- Lecture par route contrôlée, jamais par adresse publique.
- SVG refusé pour le logo : PNG ou WebP, réencodé côté serveur.
- Quota par personne et alerte d'espace disque à 80 %.

## Exposition
- Seuls Caddy (80, 443), les ports de flux AzuraCast et SFTP si activé sont publics. PostgreSQL ne l'est jamais.
- **Docker contourne `ufw`** pour les ports publiés : filtrer dans la chaîne `DOCKER-USER`.
- En-têtes : CSP stricte, HSTS, `X-Content-Type-Options`, `Referrer-Policy`.
- Conteneurs : utilisateur non root, système de fichiers en lecture seule, `cap_drop: ALL`, `no-new-privileges`.
- CI : Trivy (image et dépendances), recherche de secrets, `dotnet list package --vulnerable`.

## Données personnelles
| Donnée | Conservation par défaut |
|---|---|
| Messages d'auditeurs | 30 jours, puis effacement |
| Journal des actions | 12 mois |
| Archive d'antenne | 90 jours, réglable, 31 au moins ⚠️ |
| Adresses IP des auditeurs | Jamais copiées depuis AzuraCast |

Formulaire auditeur : mention d'information et lien vers la politique de confidentialité, à fournir par la station.

## Règles d'antenne à vérifier par la station
Ce document n'est pas un avis juridique. À confirmer avec l'Arcom :
- identification des écrans par un signal sonore avant et après ;
- conservation de l'antenne et du conducteur pendant un mois au moins ;
- publicité pour l'alcool à la radio : autorisée de 0h à 17h, et de 0h à 7h le mercredi (article R3323-1 du Code de la santé publique) ;
- mentions obligatoires par secteur (crédit, jeux d'argent, automobile, santé).

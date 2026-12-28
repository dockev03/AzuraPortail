# INS : installation et exploitation

- **INS-01** (Cx 3) **Environnement de développement** : une commande pour la base, la boîte e-mail de test et les simulateurs.
- **INS-02** (Cx 3) **Image et CI** : image unique, tests, analyse, publication sur GHCR à chaque version.
- **INS-03** (Cx 3) **Sauvegarde et restauration** : base, sons et réglages, chiffrée, avec test de restauration.
  - ✅ `deploy/azuraportail.sh` : `backup`, `verify`, `restore`, `export-keys`, `import-keys` (12c, ADR-70).
- **INS-04** (Cx 3) **Mise à jour et retour arrière** : sauvegarde avant, contrôle après, refus pendant un direct.
  - ✅ `update` et `rollback` (12c), mise à jour du plugin par `plugin` (12f).
- **INS-05** (Cx 2) **Assistant de première configuration** : admin, station, thème, liaison AzuraCast, e-mail, avec test de chaque liaison. Écran « Assistant de configuration », réservé à l'admin avec OTP, à reprendre quand on veut (ADR-69) :
  - **admin** : ne crée aucun compte (le premier vient de `create-admin`). Vérifie la protection du compte et propose d'inviter un second admin ;
  - **station** et **thème** : mêmes réglages et mêmes routes que « Réglages de la station » ;
  - **AzuraCast** et **e-mail** : réglages lus sur le serveur et montrés sans secret, puis testés. Ces deux étapes ne sont validées que par un test réussi, et un échec les annule.
- **INS-06** (Cx 5) **Script d'installation Debian** : portail et AzuraCast. **Dernière étape du projet.** Spécification : `docs/INSTALLATION.md`.
  - ✅ Serveur neuf : `install`, `status`, `admin-link`, `reset-otp`, `uninstall`, Caddy, durcissement, pare-feu (12e, ADR-72).
  - ✅ `link`, `plugin`, `install --existing-azuracast` (12f, ADR-73).
- **INS-07** (ajouté le 28/12/2026, Cx 2) **Surveillance externe** : un outil hébergé hors du serveur vérifie le portail, le worker, le flux public et les certificats, et alerte même si le serveur entier est arrêté.
  - ✅ Serveur éteint : une alerte part sans rien qui dépende de lui.
  - ✅ Les routes surveillées sans authentification ne disent que « en état » ou un code, comme `/health` et `/health/worker`.
  - ✅ La procédure de mise en place et l'essai d'alerte sont dans le guide d'exploitation et la recette.
  - Outil à choisir (QO-13). Il ne devient pas une dépendance du portail.

# INS : installation et exploitation

- **INS-01** (Cx 3) **Environnement de développement** : une commande pour la base, la boîte e-mail de test et les simulateurs.
- **INS-02** (Cx 3) **Image et CI** : image unique, tests, analyse, publication sur GHCR à chaque version.
- **INS-03** (Cx 3) **Sauvegarde et restauration** : base, sons et réglages, chiffrée, avec test de restauration.
  - ✅ `deploy/azuraportail.sh` : `backup`, `verify`, `restore`, `export-keys`, `import-keys` (12c, ADR-70).
- **INS-04** (Cx 3) **Mise à jour et retour arrière** : sauvegarde avant, contrôle après, refus pendant un direct.
  - ✅ `update` et `rollback` (12c). Le plugin AzuraCast reste à part, jusqu'à la 12f.
- **INS-05** (Cx 2) **Assistant de première configuration** : admin, station, thème, liaison AzuraCast, e-mail, avec test de chaque liaison. Écran « Assistant de configuration », réservé à l'admin avec OTP, à reprendre quand on veut (ADR-69) :
  - **admin** : ne crée aucun compte (le premier vient de `create-admin`). Vérifie la protection du compte et propose d'inviter un second admin ;
  - **station** et **thème** : mêmes réglages et mêmes routes que « Réglages de la station » ;
  - **AzuraCast** et **e-mail** : réglages lus sur le serveur et montrés sans secret, puis testés. Ces deux étapes ne sont validées que par un test réussi, et un échec les annule.
- **INS-06** (Cx 5) **Script d'installation Debian** : portail et AzuraCast. **Dernière étape du projet.** Spécification : `docs/INSTALLATION.md`.
  - ✅ Serveur neuf : `install`, `status`, `admin-link`, `reset-otp`, `uninstall`, Caddy, durcissement, pare-feu (12e, ADR-72).
  - ⬜ `link`, mise à jour du plugin, AzuraCast existant (12f).

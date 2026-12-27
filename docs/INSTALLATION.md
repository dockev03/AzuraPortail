# Installation et exploitation

Spécification du script livré à l'**étape 12e**, la dernière. Le script n'existe pas encore : il a besoin de l'image du portail et du plugin terminés.

## Cible
| Élément | Valeur |
|---|---|
| Système | Debian 13 (stable) et 12, `amd64` ; `arm64` à confirmer ⚠️ |
| Machine | 4 vCPU, 8 Go de mémoire conseillés. 2 vCPU et 4 Go au minimum ⚠️ à mesurer |
| Disque | 40 Go, plus la musique, plus environ 125 Go pour 90 jours d'archive à 128 kbit/s |
| Domaines | Deux noms pointant vers le serveur, par exemple `portail.` et `radio.` |
| Ports ouverts | 80, 443, ports de flux AzuraCast utilisés, 2022 si SFTP |

## Emplacements
```
/opt/azuraportail/        compose.yml, Caddyfile, plugin/, version installée
/etc/azuraportail/        azuraportail.env (600, root)
/var/azuracast/            installation officielle d'AzuraCast
/var/backups/azuraportail/
/var/log/azuraportail/    journaux du script
```

## Commandes
```bash
sudo ./azuraportail.sh install       # portail et AzuraCast
sudo ./azuraportail.sh link          # relie le portail à AzuraCast après sa première configuration
sudo ./azuraportail.sh status        # état, versions, certificats, espace disque
sudo ./azuraportail.sh update        # met à jour le portail et son plugin
sudo ./azuraportail.sh backup
sudo ./azuraportail.sh restore <fichier>
sudo ./azuraportail.sh rollback
sudo ./azuraportail.sh admin-link <e-mail>  # nouveau lien pour un admin existant
sudo ./azuraportail.sh reset-otp <e-mail>   # dernier recours, journalisé
sudo ./azuraportail.sh uninstall     # garde les données, sauf --purge confirmé en toutes lettres
```
Options : `--config fichier` (sans question), `--dry-run`, `--existing-azuracast`, `--version X.Y.Z`.

## Déroulé de `install`
1. **Contrôles, sans rien modifier** : root, Debian pris en charge, architecture, mémoire, disque, heure synchronisée, ports libres, DNS des deux domaines. Liste complète des problèmes en une fois.
2. **Questions** : domaines, e-mail pour les certificats, nom de la station, nom et e-mail du **premier admin**, SMTP, fuseau, conservation de l'archive. Récapitulatif et accord avant la première modification.
3. **Paquets** : Docker et Compose depuis le dépôt APT officiel de Docker, signature vérifiée. Pas de `curl | sh`.
4. **AzuraCast** par son script officiel, canal `stable` :
   - préparer `/var/azuracast/.env` avec `AZURACAST_VERSION=stable`, `AZURACAST_HTTP_PORT=8080`, `AZURACAST_HTTPS_PORT=8443`, car Caddy occupe 80 et 443 ;
   - récupérer `docker.sh`, le lancer avec les réponses par défaut ;
   - ne modifier aucun fichier géré par AzuraCast : le plugin passe par `docker-compose.override.yml`.
5. **Plugin** monté en lecture seule :
   ```yaml
   services:
     web:
       volumes:
         - /opt/azuraportail/plugin/azuraportail:/var/azuracast/www/plugins/azuraportail:ro
   ```
   Si un `docker-compose.override.yml` existe : le fusionner après sauvegarde et accord, ne jamais l'écraser.
6. **Portail** : secrets aléatoires, `compose.yml`, base, migrations, API, worker.
   - Volume `audio` monté sur `/data/audio` dans l'API **et** le worker (chemin réglable par `Audio__Path`), à inclure dans les sauvegardes. FFmpeg est déjà dans l'image.
   - Volume `archive` monté sur `/data/archive` dans l'API **et** le worker (`Archive__Path`). `Archive__StreamUrl` remplace l'adresse du flux donnée par AzuraCast, par exemple pour passer par le réseau interne. À moins de 2 Go libres (`Archive__MinFreeBytes`), l'archive s'arrête et alerte plutôt que de remplir le disque.
   - Le reverse proxy doit accepter des requêtes de 6 Mo (morceaux d'envoi).
   - Réglages : `Portal__PublicUrl` (adresse publique, avec `https://`) et `Portal__TrustedProxies__0` (réseau Docker de Caddy, en CIDR). Sans le second, tous les visiteurs partagent la même limite de connexion.
   - `Portal__SecretKey` : 32 octets aléatoires en base64 (`openssl rand -base64 32`), la même pour l'API et le worker. À sauvegarder avec la base, mais dans un fichier à part : sans elle, les e-mails en attente sont perdus et les codes OTP ne sont plus vérifiables. Il reste alors les codes de secours, ou `reset-otp` compte par compte.
   - E-mails, pour le worker et l'API : `Smtp__Host`, `Smtp__Port` (587), `Smtp__Security` (`StartTls` par défaut, ou `Tls`), `Smtp__User`, `Smtp__Password`, `Smtp__From`. Le worker a aussi besoin de `Portal__PublicUrl`.
   - **Premier admin**, toujours créé ici, juste après les migrations :
     ```bash
     dotnet AzuraPortail.Api.dll create-admin <e-mail> --name <nom> --station-name <nom> --time-zone Europe/Paris
     ```
     Aucune question posée. Le lien est la seule ligne de la sortie standard, les messages vont sur la sortie d'erreur. Code 0 : fait, ou admin déjà en service (sortie vide) ; 1 : refusé ; 2 : arguments invalides.
   - Relancée avant que l'admin ait choisi son mot de passe, la commande remplace le lien. `--new-link` en crée un pour un admin déjà en service.
   - Dernier recours si le seul admin a perdu son téléphone et ses codes de secours :
     ```bash
     dotnet AzuraPortail.Api.dll reset-otp <e-mail>
     ```
     Journalisé, avec un e-mail à la personne. Code 0 : fait ; 1 : compte inconnu ou OTP inactif ; 2 : arguments invalides.
7. **Caddy** : HTTPS automatique pour les deux domaines, WebSocket compris.
8. **Pare-feu** : bloquer 8080 et 8443 depuis l'extérieur dans `DOCKER-USER`. Ne pas couper la session SSH ; ne pas activer un pare-feu absent sans accord.
9. **Vérifications** : HTTPS, santé de chaque service, plugin chargé, redémarrage des conteneurs.
10. **Suite affichée** : adresse d'AzuraCast pour créer son administrateur et la station, lien à usage unique du premier admin du portail (mot de passe, puis OTP obligatoire), commande `link`.

## Déroulé de `link`
AzuraCast exige la création de son administrateur et de sa station dans son interface : cette partie reste manuelle.
1. Demander la clé d'API d'un compte dédié, saisie masquée.
2. Vérifier la station, les droits et le plugin. Signaler un droit **en trop** comme un droit manquant.
3. Créer le dossier `portail/` et la playlist technique de l'heure stricte.
4. Planifier un son de test, avec accord car il passe à l'antenne, et vérifier que le passage remonte.

## Exigences du script
- Bash, `set -Eeuo pipefail`, `shellcheck` sans avertissement, messages en français.
- **Relançable** : une étape déjà faite est reconnue et passée.
- Échec : s'arrêter, dire quoi, où est le journal et comment reprendre. Aucune suppression automatique de données.
- Aucun secret à l'écran, dans le journal ou en argument de commande.
- Images fixées par version, empreintes des fichiers téléchargés vérifiées quand elles sont publiées.
- AzuraCast déjà présent : `--existing-azuracast` obligatoire, sauvegarde d'abord, ports et domaine modifiés seulement après accord.
- `update` refusé pendant un direct ou dans les 10 min avant un direct prévu. `--force` demande une confirmation.
- AzuraCast garde sa propre commande de mise à jour ; le script prévient si la version n'a pas été testée avec le plugin.

La base doit pouvoir créer l'extension `btree_gist` (migration de l'étape 09d). Elle est fournie avec l'image officielle de PostgreSQL et le propriétaire de la base peut la créer, sans être superutilisateur.

## Sauvegarde
- Portail : base, sons originaux, réglages. Chiffrée, 7 quotidiennes et 4 hebdomadaires, copie distante conseillée.
- AzuraCast : sa propre commande de sauvegarde, médias compris ou non selon le choix.
- L'archive d'antenne est exclue par défaut à cause de sa taille.
- Une restauration est essayée à la recette, puis une fois par trimestre.

## Surveillance extérieure
Le portail ne peut pas signaler sa propre panne. Faire surveiller, depuis une autre machine (Uptime Kuma par exemple), `GET /health` (API et base) et `GET /health/worker` (tâches de fond) : 200 si tout va, 503 sinon. Juste après un redémarrage, `/health/worker` répond 503 quelques secondes.

## Critères d'acceptation (étape 12e)
- [ ] Debian 13 neuf : installation complète sans modification manuelle hors création du compte et de la station AzuraCast.
- [ ] Même test sur Debian 12.
- [ ] Deuxième lancement : aucun changement.
- [ ] Coupure pendant le téléchargement des images : la reprise aboutit.
- [ ] Redémarrage du serveur : tout revient seul, le H24 aussi.
- [ ] Premier admin créé pendant l'installation, sans page web d'inscription. Relancer le script n'en crée pas un second.
- [ ] Premier admin : OTP exigé avant tout accès aux réglages.
- [ ] Portail arrêté : AzuraCast continue de diffuser.
- [ ] Ports 8080, 8443 et 5432 injoignables depuis une autre machine.
- [ ] Mode `--existing-azuracast` : médias, playlists et réglages intacts.
- [ ] Sauvegarde restaurée sur une autre machine.
- [ ] `shellcheck` et test d'installation automatisés en CI sur une machine virtuelle.

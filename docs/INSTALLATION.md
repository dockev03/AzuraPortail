# Installation et exploitation

Spécification du script livré à l'**étape 12e**, la dernière. `install`, `link`, `status`, `admin-link`, `reset-otp` et `uninstall` n'existent pas encore. **En place depuis la 12c**, dans `deploy/` : `azuraportail.sh` (`backup`, `verify`, `restore`, `update`, `rollback`, `export-keys`, `import-keys`), `compose.yml` et les minuteurs systemd.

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
sudo ./azuraportail.sh update --version X.Y.Z   # met à jour le portail ; le plugin attend la 12e
sudo ./azuraportail.sh backup
sudo ./azuraportail.sh verify [fichier]         # essaie une sauvegarde à part
sudo ./azuraportail.sh restore <fichier>
sudo ./azuraportail.sh rollback
sudo ./azuraportail.sh export-keys <fichier>    # clés à garder hors du serveur
sudo ./azuraportail.sh import-keys <fichier>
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
   Puis `plugin/azuraportail/configure.sh --apply --behind-proxy`, qui passe les migrations du plugin, recharge ses routes et règle AzuraCast :

   | Réglage | Valeur | Sinon |
   |---|---|---|
   | `analytics` | `all` | AzuraCast efface les écoutes chaque heure : pas d'historique d'audience |
   | `history_keep_days` | 60, ou plus, ou 0 (sans limite) | Un mois ne peut plus être calculé, une panne de quelques jours devient un trou |
   | `ip_source` | `xff` | L'interface d'AzuraCast voit l'adresse du proxy |

   Un réglage déjà suffisant n'est pas touché. Relançable, à refaire à chaque mise à jour du plugin. Après une mise à jour, redémarrer les stations : leur configuration Liquidsoap porte le script du plugin. **AzuraCast déjà présent** (`--existing-azuracast`) : lancer d'abord sans `--apply`, qui liste ce qui manque sans rien changer (code 1), puis appliquer après accord : garder les écoutes, c'est garder les IP des auditeurs dans AzuraCast.
6. **Portail** : secrets aléatoires, `compose.yml`, base, migrations, API, worker.
   - Volume `audio` monté sur `/data/audio` dans l'API **et** le worker (chemin réglable par `Audio__Path`), à inclure dans les sauvegardes. FFmpeg est déjà dans l'image.
   - Volume `archive` monté sur `/data/archive` dans l'API **et** le worker (`Archive__Path`). `Archive__StreamUrl` remplace l'adresse du flux donnée par AzuraCast, par exemple pour passer par le réseau interne. À moins de 2 Go libres (`Archive__MinFreeBytes`), l'archive s'arrête et alerte plutôt que de remplir le disque.
   - Le reverse proxy doit accepter des requêtes de 6 Mo (morceaux d'envoi).
   - Réglages : `Portal__PublicUrl` (adresse publique, avec `https://`) et `Portal__TrustedProxies__0` (réseau Docker de Caddy, en CIDR). Sans le second, tous les visiteurs partagent la même limite de connexion.
   - `Portal__SecretKey` : 32 octets aléatoires en base64 (`openssl rand -base64 32`), la même pour l'API et le worker. À sauvegarder avec la base, mais dans un fichier à part : sans elle, les e-mails en attente sont perdus et les codes OTP ne sont plus vérifiables. Il reste alors les codes de secours, ou `reset-otp` compte par compte.
   - Liaison AzuraCast et e-mails : se vérifient dans le portail, écran « Assistant de configuration » (INS-05). Il montre les réglages sans les secrets et les teste ; il ne les saisit pas.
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
8. **Pare-feu** : bloquer 8080 et 8443 depuis l'extérieur dans `DOCKER-USER` (ces ports acceptent une adresse d'auditeur forgée, voir « Reverse proxy »). Ne pas couper la session SSH ; ne pas activer un pare-feu absent sans accord.
9. **Vérifications** : HTTPS, santé de chaque service, plugin chargé, redémarrage des conteneurs.
10. **Suite affichée** : adresse d'AzuraCast pour créer son administrateur et la station, lien à usage unique du premier admin du portail (mot de passe, puis OTP obligatoire), commande `link`.

## Déroulé de `link`
AzuraCast exige la création de son administrateur et de sa station dans son interface : cette partie reste manuelle.
1. Demander la clé d'API d'un compte dédié, saisie masquée.
2. Relancer `configure.sh` sans `--apply` : il doit répondre « prêt ». Vérifier la station, les droits et le plugin. Signaler un droit **en trop** comme un droit manquant.
3. Créer le dossier `portail/` et la playlist technique de l'heure stricte.
4. Planifier un son de test, avec accord car il passe à l'antenne, et vérifier que le passage remonte.

## Reverse proxy : garder l'adresse des auditeurs
Sans elle, AzuraCast voit tous les auditeurs avec l'adresse du proxy : un seul auditeur unique, aucun pays, et l'historique d'audience est faux **sans erreur visible**. Le proxy doit donc envoyer à AzuraCast un en-tête `X-Forwarded-For` qui **commence par l'adresse réelle** de l'auditeur, en écartant celui que le visiteur aurait forgé. Vaut pour tout le site AzuraCast, `/listen/` compris.

**Caddy** (celui du script) : rien à ajouter, il le fait d'office.
```
radio.example.org {
    reverse_proxy 127.0.0.1:8080
}
```

**nginx** : remplacer l'en-tête, ne pas le compléter. `$proxy_add_x_forwarded_for`, souvent recopié, garde en tête l'adresse forgée par le visiteur.
```nginx
location / {
    proxy_pass http://127.0.0.1:8080;
    proxy_http_version 1.1;
    proxy_set_header Host $host;
    proxy_set_header X-Real-IP $remote_addr;
    proxy_set_header X-Forwarded-For $remote_addr;
    proxy_set_header X-Forwarded-Proto $scheme;
    proxy_set_header Upgrade $http_upgrade;
    proxy_set_header Connection "upgrade";
    proxy_buffering off;
    proxy_read_timeout 1h;
}
```

**Deux proxys à la suite** (Cloudflare, répartiteur de charge) : le premier transmet l'adresse réelle, le second doit la reprendre au lieu d'y mettre celle du premier, et ne faire confiance qu'à lui.
- Caddy : `trusted_proxies static <réseaux du premier>` dans l'option globale `servers`.
- nginx : `set_real_ip_from <réseaux du premier>;` et `real_ip_header CF-Connecting-IP;` pour Cloudflare, avec le bloc du dessus.
- Traefik : `forwardedHeaders.trustedIPs` sur le point d'entrée, jamais `insecure`.

Mesurés sur une 0.24.3 le 27/12/2026, avec un en-tête forgé : le bloc Caddy et le bloc nginx, qui retiennent la vraie adresse. Deux proxys à la suite et Traefik : d'après leur documentation, non essayés ⚠️. Dans tous les cas, faire la vérification qui suit.

**Vérifier**, depuis un téléphone en 4G : écouter la radio une minute par l'adresse publique, puis ouvrir dans AzuraCast « Rapports », « Auditeurs ». L'adresse et le pays du téléphone doivent y être, pas `172.…`, `10.…` ou `192.168.…`. Recommencer après chaque changement de proxy : les écoutes déjà enregistrées avec une mauvaise adresse ne se corrigent pas.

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
**Avant tout** : Docker Compose 2.30 ou plus, paquet Debian `age`, puis copier `deploy/azuraportail.sh` et `deploy/compose.yml` dans `/opt/azuraportail`, et `deploy/systemd/*` dans `/etc/systemd/system`. `/opt/azuraportail/.env` contient `PORTAL_VERSION=X.Y.Z`. Dans `azuraportail.env`, une ligne `NOM=valeur` par réglage, sans guillemets, dont `POSTGRES_PASSWORD` et `ConnectionStrings__Portal`.
```bash
systemctl enable --now azuraportail-backup.timer azuraportail-verify.timer
```

**Contenu** : `/var/backups/azuraportail/portail-<date UTC>.age` (base, réglages, liste des sons) et `sounds/`, où chaque son est chiffré une seule fois. **Les deux vont ensemble** : copier tout le dossier sur une autre machine (`rsync`). Exclus : l'archive d'antenne à cause de sa taille, les aperçus et formes d'onde, et `Portal__SecretKey`.

**Clés, à faire dès la première sauvegarde** : `export-keys` réunit la clé des sauvegardes (`/etc/azuraportail/backup.key`) et `Portal__SecretKey` dans un fichier protégé par une phrase secrète. Le garder hors du serveur. **Serveur perdu sans ce fichier : aucune sauvegarde n'est lisible.**

**Rythme** : chaque nuit à 4h40, après les purges. Restent 7 quotidiennes, 4 hebdomadaires, toutes celles des dernières 24 h et celle d'avant la dernière mise à jour. Un son quitte le dossier quand plus aucune sauvegarde ne le cite.

**Essai** : chaque mardi à 5h40, `verify` restaure la dernière dans un PostgreSQL jetable et sans réseau, compare le nombre de lignes de chaque table et relit tous les sons. Un échec de l'un ou de l'autre part par e-mail aux admins ; si le portail lui-même est arrêté, seul `journalctl -u azuraportail-backup` le dit.

**Restaurer** sur le même serveur : `restore <fichier>`. La sauvegarde est essayée d'abord, l'ancienne base est mise de côté et jamais effacée, un échec remet tout en place. Ensuite, les sessions sont fermées et les e-mails en attente abandonnés. **À revoir à la main** : un compte, un appareil ou une clé d'API révoqués depuis la sauvegarde sont de nouveau valables.

**Machine neuve** : installer Docker, `age` et les deux fichiers, copier le dossier des sauvegardes, puis `import-keys <fichier>` et `restore <fichier>`. Les réglages et la version viennent de la sauvegarde. `Portal__SecretKey` perdue : `--new-secret-key`, puis codes de secours ou `reset-otp`.

- AzuraCast : sa propre commande de sauvegarde, médias compris ou non selon le choix.
- L'archive d'antenne est exclue par défaut à cause de sa taille.
- Une restauration est essayée à la recette, puis une fois par trimestre.

## Mise à jour et retour arrière
`update --version X.Y.Z` :
1. refuse pendant un direct, dans les 10 min avant un direct prévu, ou si AzuraCast ne répond pas. `--force` demande de taper une phrase ;
2. télécharge l'image, sauvegarde, contrôle à nouveau le direct ;
3. arrête le portail, copie la base, passe les migrations, puis essaie la nouvelle version **sans l'ouvrir** ;
4. ouvre et contrôle `/health` et `/health/worker`.

Échec avant l'ouverture : retour automatique, sans perte. Échec après : rien n'est défait tout seul, car le studio a pu envoyer des passages.

`rollback` annule la dernière mise à jour. Si l'ancienne version sait lire la base, seule l'image change. Sinon la base d'avant revient, et celle d'après est gardée de côté : ce qui a été fait entre les deux, passages du studio compris, n'est plus dans le portail.

Pendant l'arrêt, AzuraCast suit sa copie du plan (48 h) et l'archive d'antenne a un trou. Le script ne touche pas au plugin : sa mise à jour peut demander de redémarrer les stations, donc de couper le H24.

Essai complet, sur une machine sans portail : `sudo deploy/tests/scenario.sh <image>`. La CI le lance à chaque PR.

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
- [ ] `configure.sh` répond « prêt », et une écoute en 4G montre l'adresse du téléphone dans AzuraCast.
- [ ] Mode `--existing-azuracast` : médias, playlists et réglages intacts.
- [ ] Sauvegarde restaurée sur une autre machine.
- [ ] `shellcheck` et test d'installation automatisés en CI sur une machine virtuelle.

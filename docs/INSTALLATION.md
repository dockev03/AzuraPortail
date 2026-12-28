# Installation et exploitation

Le script est `deploy/azuraportail.sh` : `install` (serveur neuf ou AzuraCast existant), `link`, `plugin`, `status`, `admin-link`, `reset-otp`, `uninstall`, `backup`, `verify`, `restore`, `update`, `rollback`, `export-keys`, `import-keys`. Essayé avec le simulateur AzuraCast, **pas encore sur une vraie Debian ni un vrai AzuraCast** ([recette](RECETTE.md), B.7).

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
/opt/azuraportail/        azuraportail.sh, compose.yml, proxy.yml, Caddyfile, plugin/, .env (version)
/etc/azuraportail/        azuraportail.env, proxy.env, install.conf, backup.key (root seul)
/var/azuracast/           installation officielle d'AzuraCast
/var/backups/azuraportail/
/var/log/azuraportail/    journaux d'installation
```

## Installer sur un serveur neuf
**Avant** : un serveur Debian 12 ou 13, deux noms de domaine qui pointent dessus (par exemple `portail.` et `radio.`), les ports 80 et 443 ouverts, une version publiée du portail (tag `v*`).

**1. Copier le seul script** sur le serveur, depuis un poste qui a le dépôt :
```bash
scp deploy/azuraportail.sh admin@serveur:
```
**2. Donner accès à l'image**, puisque le dépôt est privé. Au choix :
- un jeton GitHub **classique** limité à `read:packages` : le script le demande en saisie masquée. Docker le garde, non chiffré, dans `/root/.docker/config.json` : le renouveler à son expiration ;
- sans jeton : sur un poste, `docker save ghcr.io/dockev03/azuraportail:X.Y.Z -o portail.tar`, copier le fichier, puis ajouter `--image-file portail.tar`. Les images PostgreSQL, Caddy et AzuraCast restent téléchargées.

**3. Lancer** :
```bash
sudo ./azuraportail.sh install --version X.Y.Z --dry-run   # contrôles et récapitulatif, sans rien modifier
sudo ./azuraportail.sh install --version X.Y.Z
```
`--config <fichier>` répond aux questions, une ligne `NOM=valeur` par réponse : `PORTAL_DOMAIN`, `RADIO_DOMAIN`, `ACME_EMAIL`, `STATION_NAME`, `ADMIN_EMAIL`, `ADMIN_NAME`, `TIME_ZONE`, `SMTP_HOST`, `SMTP_PORT`, `SMTP_SECURITY`, `SMTP_USER`, `SMTP_FROM`, `SMTP_PASSWORD` (dans ce cas, `chmod 600`). Avec `--yes`, aucune question.

### Ce que fait `install`
1. **Contrôles sans rien modifier** : root, Debian, architecture, mémoire (4 Go au moins), disque, heure synchronisée, ports libres, DNS des deux domaines. Tous les problèmes d'un coup.
2. **Questions**, récapitulatif, puis `OUI` avant la première modification.
3. **Paquets** : Docker et Compose depuis le dépôt APT officiel, clé vérifiée par son empreinte ; `age`.
4. **Fichiers** : repris de l'image, donc à la version du portail, plugin compris.
5. **Réglages** : secrets tirés au hasard, écrits une seule fois, jamais affichés ni journalisés.
6. **AzuraCast** par son script officiel, canal `stable`, sur les ports 8080 et 8443. Ses questions reçoivent la réponse par défaut. L'empreinte de `docker.sh`, qui n'en publie pas, est notée au journal.
7. **Plugin** monté en lecture seule par `docker-compose.override.yml`, le seul fichier écrit dans AzuraCast, puis `configure.sh --apply --behind-proxy`.
8. **Portail** : base, migrations, premier admin, API et tâches de fond.
9. **Caddy**, HTTPS automatique, dans un projet Compose à part (`azuraportail-proxy`) : arrêter le portail ne coupe pas le flux public.
10. **Pare-feu** : 8080 et 8443 fermés à l'extérieur, minuteurs de sauvegarde activés.
11. **Suite affichée** : créer l'administrateur et la station dans AzuraCast, lien à usage unique du premier admin du portail (à l'écran seulement).

**Relancer est sans risque** : une étape faite est passée, rien n'est recréé. Après une coupure, relancer la même commande. Tant que l'admin n'a pas choisi son mot de passe, son lien est remplacé. Un AzuraCast que le script n'a pas installé est **refusé sans rien modifier** (voir plus bas).

| Réglage de `configure.sh` | Valeur | Sinon |
|---|---|---|
| `analytics` | `all` | AzuraCast efface les écoutes chaque heure : pas d'historique d'audience |
| `history_keep_days` | 60, ou plus, ou 0 (sans limite) | Un mois ne peut plus être calculé, une panne de quelques jours devient un trou |
| `ip_source` | `xff` | L'interface d'AzuraCast voit l'adresse du proxy |

Après une mise à jour du plugin, redémarrer les stations : leur configuration Liquidsoap porte le script du plugin.

### Réglages du portail
Écrits dans `azuraportail.env`. `audio` et `archive` sont des volumes Docker (`Audio__Path`, `Archive__Path`). `Archive__StreamUrl` remplace l'adresse du flux donnée par AzuraCast. À moins de 2 Go libres (`Archive__MinFreeBytes`), l'archive s'arrête et alerte. `Portal__TrustedProxies__0` est la passerelle du réseau du portail (`172.31.250.1/32`) : si `172.31.250.0/24` est déjà pris, changer `PORTAL_SUBNET` dans `/opt/azuraportail/.env` et cette ligne. E-mails : `Smtp__Host`, `Smtp__Port`, `Smtp__Security` (`StartTls` ou `Tls`), `Smtp__User`, `Smtp__Password`, `Smtp__From`. `AzuraCast__BaseUrl` doit être en `https`, sauf vers la machine même (`localhost`, `host.docker.internal`) ; sur un réseau interne de confiance, ajouter `AzuraCast__AllowHttp=true`. Derrière un autre reverse proxy que celui du script, renseigner `Portal__TrustedProxies__0`, sinon l'API l'écrit en avertissement au démarrage. La liaison AzuraCast et les e-mails se vérifient dans le portail, « Assistant de configuration ».

### Comptes, état, désinstallation
```bash
sudo ./azuraportail.sh status                 # santé, certificats, disque, dernière sauvegarde
sudo ./azuraportail.sh admin-link <e-mail>    # nouveau lien, pour un admin actif seulement
sudo ./azuraportail.sh reset-otp <e-mail>     # dernier recours, journalisé, e-mail à la personne
sudo ./azuraportail.sh uninstall              # garde les données
sudo ./azuraportail.sh uninstall --purge      # les efface, confirmation en toutes lettres
```
`uninstall` retire le portail et ses minuteurs. **AzuraCast, son plugin, Caddy et le pare-feu restent** : le flux public passe par Caddy. Les sauvegardes et leur clé ne sont jamais effacées.

## AzuraCast déjà en place
```bash
sudo ./azuraportail.sh install --version X.Y.Z --existing-azuracast
```
Sans l'option, un AzuraCast que le script n'a pas installé est refusé sans rien modifier. Avec elle :
1. le portail est installé d'abord, sans toucher à AzuraCast ;
2. AzuraCast est sauvegardé par sa propre commande (sans les médias, qui ne sont pas touchés), avec une copie de `.env` et de l'override, dans `/var/backups/azuraportail/azuracast-avant-<date>/` ;
3. ses ports web 80 et 443 passent à 8080 et 8443, le plugin est ajouté, Caddy prend 80 et 443. **L'antenne coupe** pendant ce temps : il faut taper `COUPER L'ANTENNE`. Si Caddy ne répond pas en HTTPS, AzuraCast est remis sur ses ports ;
4. les réglages manquants sont montrés, puis changés après accord, dont « toujours HTTPS » désactivé car Caddy s'en charge.

Refusé avant toute modification : un `docker-compose.override.yml` sans le plugin (ajouter la ligne que le script affiche), ou les ports 80 et 443 tenus par autre chose qu'AzuraCast (autre reverse proxy : non pris en charge). Le domaine donné pour AzuraCast doit déjà pointer sur le serveur.

## Précautions sur AzuraCast
Le portail ne modifie pas le cœur d'AzuraCast. Relevé du 28/12/2026, à revoir à chaque nouvelle version :
- Version vérifiée 0.24.3. Passer à 0.24.4 dès sa publication et sa vérification avec le plugin (avis GHSA-pcvg-fmxm-jrxx, jetons de connexion expirés).
- Avis GHSA-8q4p-879q-g78h sans correctif publié : n'accorder les droits « Media » et « Remotes » qu'à des personnes de confiance.
- Avis GHSA-3j87-7pwq-q255 : les versions annoncées touchées vont jusqu'à 0.24.1. Ne pas installer de version antérieure à 0.24.2.

## Relier le portail : `link`
AzuraCast exige la création de son administrateur et de sa station dans son interface. Créer ensuite un compte **réservé au portail**, limité à la station, avec les droits médias, suppression des médias, rapports et « Manage Portail Playout », puis sa clé d'API.
```bash
sudo ./azuraportail.sh link
```
1. Numéro de la station et clé, en saisie masquée (`--config` : `AZURACAST_STATION_ID`, `AZURACAST_API_KEY`).
2. `configure.sh` contrôle AzuraCast et le plugin ; ce qui manque est appliqué après accord. Refusé pendant un direct.
3. La clé est essayée : médias, plugin, et **refus d'une clé qui ouvre l'administration**. Le dossier `portail/` est créé. Aucune playlist technique : l'heure stricte est une tâche du plugin (ADR-26).
4. En cas d'échec, les réglages d'avant sont remis.

**Reste à la main** : envoyer un son depuis le portail, le placer dans 15 minutes, le valider et vérifier qu'il est marqué « Diffusée ». Le script ne met rien à l'antenne.

## Plugin : `plugin`
`update` signale que le plugin a changé sans y toucher. Hors antenne :
```bash
sudo ./azuraportail.sh plugin
```
AzuraCast redémarre, puis les stations : **l'antenne coupe**, H24 compris. Refusé pendant un direct. Si AzuraCast ne prend pas le nouveau plugin, l'ancien est remis.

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
`install` pose les fichiers et active les minuteurs.

**Contenu** : `/var/backups/azuraportail/portail-<date UTC>.age` (base, réglages, liste des sons) et `sounds/`, où chaque son est chiffré une seule fois. **Les deux vont ensemble** : copier tout le dossier sur une autre machine (`rsync`). Exclus : l'archive d'antenne à cause de sa taille, les aperçus et formes d'onde, et `Portal__SecretKey`.

**Clés, à faire dès la première sauvegarde** : `export-keys` réunit la clé des sauvegardes (`/etc/azuraportail/backup.key`) et `Portal__SecretKey` dans un fichier protégé par une phrase secrète. Le garder hors du serveur. **Serveur perdu sans ce fichier : aucune sauvegarde n'est lisible.**

**Rythme** : chaque nuit à 4h40, après les purges. Restent 7 quotidiennes, 4 hebdomadaires, toutes celles des dernières 24 h et celle d'avant la dernière mise à jour. Un son quitte le dossier quand plus aucune sauvegarde ne le cite.

**Essai** : chaque mardi à 5h40, `verify` restaure la dernière dans un PostgreSQL jetable et sans réseau, compare le nombre de lignes de chaque table et relit tous les sons. Un échec de l'un ou de l'autre part par e-mail aux admins ; si le portail lui-même est arrêté, seul `journalctl -u azuraportail-backup` le dit.

**Restaurer** sur le même serveur : `restore <fichier>`. La sauvegarde est essayée d'abord, l'ancienne base est mise de côté et jamais effacée, un échec remet tout en place. Ensuite, les sessions sont fermées et les e-mails en attente abandonnés. **À revoir à la main** : un compte, un appareil ou une clé d'API révoqués depuis la sauvegarde sont de nouveau valables.

**Machine neuve** : copier le dossier des sauvegardes, puis, **dans cet ordre** :
```bash
apt-get install -y age
./azuraportail.sh import-keys <fichier des clés>   # avant install, qui reprend alors la même Portal__SecretKey
./azuraportail.sh install --version X.Y.Z
./azuraportail.sh restore /var/backups/azuraportail/<sauvegarde>.age
```
`Portal__SecretKey` perdue : `--new-secret-key` au `restore`, puis codes de secours ou `reset-otp`.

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

Pendant l'arrêt, AzuraCast suit sa copie du plan (48 h) et l'archive d'antenne a un trou. `update` reprend de la nouvelle image le script, `compose.yml`, les minuteurs et le `Caddyfile` (rechargé sans coupure). Il ne touche pas au plugin : voir `plugin`.

Essai complet, sur une machine sans portail : `sudo deploy/tests/scenario.sh <image>`. La CI le lance à chaque PR.

## Surveillance extérieure
Le portail ne peut pas signaler sa propre panne. Faire surveiller, depuis une autre machine (Uptime Kuma par exemple), `GET /health` (API et base) et `GET /health/worker` (tâches de fond) : 200 si tout va, 503 sinon. Juste après un redémarrage, `/health/worker` répond 503 quelques secondes.

## Critères d'acceptation (12e et 12f)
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

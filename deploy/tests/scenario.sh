#!/usr/bin/env bash
# Essai complet d'azuraportail.sh avec de vrais conteneurs et un faux AzuraCast : installation, sauvegarde,
# sinistre, restauration, mise à jour, désinstallation.
#   sudo deploy/tests/scenario.sh <image du portail> <image du simulateur AzuraCast>
# Crée puis EFFACE le projet Docker « azuraportail » : refuse de démarrer s'il existe déjà.
set -Eeuo pipefail

base_image=${1:?image du portail attendue}
export AZP_SIM_IMAGE=${2:?image du simulateur AzuraCast attendue}
here=$(cd "$(dirname "$0")/.." && pwd)
if [ -n "$(docker volume ls -q --filter name='^azuraportail_')" ]; then
  echo "Un portail existe sur cette machine : essai refusé." >&2
  exit 1
fi

if [ -n "$(docker ps -aq --filter name='^azuracast$')" ]; then
  echo "Un AzuraCast existe sur cette machine : essai refusé." >&2
  exit 1
fi

root=$(mktemp -d)
export AZP_HOME=$root/home AZP_ETC=$root/etc AZP_BACKUPS=$root/backups AZP_LOGS=$root/logs
export AZP_AZURACAST=$root/azuracast AZP_SYSTEMD=$root/systemd
# Ni paquets ni systemd ici, et des certificats internes à la place de Let's Encrypt.
export AZP_TEST_SYSTEM=skip AZP_TLS="tls internal" AZP_DOCKER_SH_URL=file://$root/docker.sh
export PORTAL_IMAGE=azuraportail-scenario PORTAL_PORT=${PORTAL_PORT:-18090} PORTAL_ENV_FILE=$AZP_ETC/azuraportail.env
mkdir -p "$root/depart" "$AZP_SYSTEMD"
cp "$here/azuraportail.sh" "$root/depart/" # sur un serveur neuf, ce seul fichier suffit

step=préparation

compose() { docker compose --progress quiet --project-directory "$AZP_HOME" -f "$AZP_HOME/compose.yml" "$@"; }
finish() {
  local code=$?
  if [ "$code" -ne 0 ]; then
    echo "ÉCHEC pendant : $step" >&2
    tail -n 30 "$root/out" >&2 || true
    compose logs --tail 20 api worker >&2 || true
    docker logs --tail 20 azuraportail-proxy-caddy-1 >&2 || true
    # Qui tient les ports de Caddy, et son tout premier démarrage.
    ss -ltnp '( sport = :80 or sport = :443 )' >&2 || true
    docker ps -a --format '{{.Names}} | {{.Status}} | {{.Ports}}' >&2 || true
    docker logs azuraportail-proxy-caddy-1 2>&1 | head -n 25 >&2 || true
  fi
  PORTAL_VERSION=1.0.0 compose down -v --remove-orphans >/dev/null 2>&1 || true
  docker compose -p azuraportail-proxy down -v >/dev/null 2>&1 || true
  docker compose -p azuracast down -v >/dev/null 2>&1 || true
  ip netns del azpessai 2>/dev/null || true
  for tables in iptables ip6tables; do
    for chain in DOCKER-USER INPUT; do "$tables" -w -D $chain -j AZURAPORTAIL 2>/dev/null || true; done
    { "$tables" -w -F AZURAPORTAIL && "$tables" -w -X AZURAPORTAIL; } 2>/dev/null || true
  done
  docker rmi -f "$PORTAL_IMAGE":{1.0.0,1.1.0,1.2.0,essai} >/dev/null 2>&1 || true
  rm -rf -- "$root"
}
trap finish EXIT
trap 'echo "ligne $LINENO : $BASH_COMMAND" >&2' ERR

begin() { step=$1; echo "== $1 (${SECONDS}s)"; }
run() { "$AZP_HOME/azuraportail.sh" "$@" >"$root/out" 2>&1; }
refused() { # <texte attendu> <commande...>
  local text=$1
  shift
  if run "$@"; then echo "« $* » aurait dû échouer." >&2; return 1; fi
  grep -q -- "$text" "$root/out"
}
sql() { compose exec -T postgres psql -X -qAt -v ON_ERROR_STOP=1 -U azuraportail -d azuraportail -c "$1" </dev/null; }
is() { [ "$2" = "$3" ] || { echo "$1 : « $2 », attendu « $3 »" >&2; return 1; }; }
absent() { if grep "$@"; then echo "trouvé alors que ce doit être absent" >&2; return 1; fi; }
databases() { sql "SELECT count(*) FROM pg_database WHERE datname LIKE 'azuraportail%'"; }
station() { sql "SELECT name FROM station"; }
version() { sed -n 's/^PORTAL_VERSION=//p' "$AZP_HOME/.env"; }
with_passphrase() { printf 'une phrase secrète\nune phrase secrète\n' | script -qec "$1" /dev/null >"$root/out"; }

# Certaines machines de CI ont déjà un « outbound-proxy » sur 127.0.0.2:443 : un Caddy à l'écoute de toutes
# les adresses n'y démarre pas. Ici seulement, il écoute sur les deux adresses que l'essai interroge,
# dont l'adresse « extérieure » du test du pare-feu, qui doit donc exister avant l'installation.
ip netns add azpessai
ip link add azpessai0 type veth peer name azpessai1
ip link set azpessai1 netns azpessai
ip addr add 10.231.99.1/24 dev azpessai0 && ip link set azpessai0 up
ip netns exec azpessai ip addr add 10.231.99.2/24 dev azpessai1
ip netns exec azpessai ip link set azpessai1 up
docker build -q -t "$PORTAL_IMAGE:essai" - >/dev/null <<DOCKER
FROM $base_image
USER root
RUN sed -i '0,/^{\$/s//{\n\tdefault_bind 127.0.0.1 10.231.99.1/' /app/deploy/Caddyfile && grep -q default_bind /app/deploy/Caddyfile
USER 1654
DOCKER
base_image=$PORTAL_IMAGE:essai

docker tag "$base_image" "$PORTAL_IMAGE:1.0.0"
docker tag "$base_image" "$PORTAL_IMAGE:1.1.0"
# Version cassée : ses commandes marchent, son API ne démarre pas.
docker build -q -t "$PORTAL_IMAGE:1.2.0" - >/dev/null <<DOCKER
FROM $base_image
USER root
RUN printf '#!/bin/bash\n[ "\$*" != AzuraPortail.Api.dll ] || exit 1\nexec /usr/bin/dotnet "\$@"\n' >/usr/local/bin/dotnet && chmod 755 /usr/local/bin/dotnet
USER 1654
DOCKER

# Faux AzuraCast : le simulateur du projet, avec les deux commandes dont les scripts ont besoin.
cat >"$root/docker.sh" <<'FAKE'
#!/usr/bin/env bash
set -eu
read -r _ # une question, réponse par défaut
mkdir -p bin etat
cat >bin/azuracast_cli <<'CLI'
#!/bin/sh
s=/etat/reglages
[ -f $s ] || printf 'analytics all\nhistory_keep_days 14\nip_source local\nalways_use_ssl 1\n' >$s
case "$1" in
  azuracast:settings:list) cat $s ;;
  azuracast:settings:set) sed -i "s/^$2 .*/$2 $3/" $s ;;
  azuracast:backup) mkdir -p "$(dirname "$2")" && cp $s "$2" ;;
  azuracast:radio:restart) echo redémarrées >>/etat/radios ;;
esac
CLI
printf '#!/bin/sh\nexit 0\n' >bin/supervisorctl
chmod -R a+rX bin && chmod 755 bin/*
# HTTPS sur la seule boucle locale : un « outbound-proxy » de CI tient parfois 127.0.0.2:443.
cat >docker-compose.yml <<'YML'
name: azuracast
services:
  web:
    image: ${AZP_SIM_IMAGE}
    container_name: azuracast
    user: root
    environment:
      Simulator__ApiKey: cle-d-essai
    ports: ["${AZURACAST_HTTP_PORT:-80}:8080", "127.0.0.1:${AZURACAST_HTTPS_PORT:-443}:8443"]
    volumes:
      - ./etat:/etat
      - ./bin/azuracast_cli:/usr/local/bin/azuracast_cli:ro
      - ./bin/supervisorctl:/usr/local/bin/supervisorctl:ro
YML
docker compose up -d
FAKE
setting_of() { docker exec azuracast azuracast_cli azuracast:settings:list | awk -v k="$1" '$1 == k { print $2 }'; }

# shellcheck disable=SC2016 # un « $ » littéral, exprès
password='mot$de{passe}#1'
cat >"$root/reponses" <<CONF
PORTAL_DOMAIN=portail.test
RADIO_DOMAIN=radio.test
ACME_EMAIL=admin@example.test
STATION_NAME=Essai
ADMIN_EMAIL=admin@example.test
ADMIN_NAME=Admin
TIME_ZONE=Europe/Paris
SMTP_HOST=smtp.invalid
SMTP_PORT=587
SMTP_SECURITY=StartTls
SMTP_USER=portail
SMTP_FROM=portail@example.test
SMTP_PASSWORD=$password
CONF
setup() { "$root/depart/azuraportail.sh" install --version 1.0.0 "$@" >"$root/out" 2>&1; }
https() { curl -sk --noproxy '*' --max-time 10 --resolve "$1:443:127.0.0.1" -o "$root/page" -w '%{http_code}' "https://$1$2"; }

begin "installation : essai à blanc, puis AzuraCast inconnu respecté"
setup --config "$root/reponses" --dry-run
[ ! -e "$AZP_HOME" ] && [ ! -e "$AZP_ETC" ]
mkdir -p "$AZP_AZURACAST" && echo "name: azuracast" >"$AZP_AZURACAST/docker-compose.yml"
if setup --config "$root/reponses" --yes; then echo "AzuraCast inconnu modifié" >&2; exit 1; fi
grep -q "déjà présent" "$root/out"
[ ! -e "$AZP_ETC" ]
rm -rf "$AZP_AZURACAST"

begin "installation sur une machine neuve"
setup --config "$root/reponses" --yes
grep -q "https://portail.test/.*#" "$root/out"
secret=$(sed -n 's/^Portal__SecretKey=//p' "$PORTAL_ENV_FILE")
database_password=$(sed -n 's/^POSTGRES_PASSWORD=//p' "$PORTAL_ENV_FILE")
# Aucun secret ni lien au journal.
absent -rqF -e "$secret" -e "$database_password" -e "$password" -e "/#" "$AZP_LOGS"
absent -qF "$password" "$AZP_ETC/install.conf"
is "mot de passe SMTP intact" "$(compose exec -T api printenv Smtp__Password)" "$password"
is "droits des réglages" "$(stat -c %a "$PORTAL_ENV_FILE")" 600
is "réglage d'AzuraCast" "$(docker exec azuracast azuracast_cli azuracast:settings:list | grep -c -e 'history_keep_days 60' -e 'ip_source xff')" 2
docker exec azuracast test -f /var/azuracast/www/plugins/azuraportail/events.php

begin "conteneurs durcis"
for container in azuraportail-api-1 azuraportail-worker-1 azuraportail-postgres-1 azuraportail-proxy-caddy-1; do
  is "$container" "$(docker inspect -f '{{.HostConfig.ReadonlyRootfs}} {{.HostConfig.CapDrop}} {{gt .HostConfig.Memory 0}}' "$container")" "true [ALL] true"
done
is "utilisateur de l'API" "$(docker exec azuraportail-api-1 id -u)" 1654

begin "HTTPS par Caddy"
for _ in $(seq 30); do [ "$(https portail.test /health || true)" = 200 ] && break; sleep 1; done
is "portail" "$(https portail.test /health)" 200
is "AzuraCast" "$(https radio.test /api/nowplaying/1)" 200
is "routes du plugin fermées" "$(https radio.test /api/station/1/portail/health)" 404
# HSTS n'est posé que si l'API reconnaît Caddy, donc l'adresse réelle des visiteurs.
curl -sk --noproxy '*' --resolve portail.test:443:127.0.0.1 -D - -o /dev/null https://portail.test/ | grep -qi '^strict-transport-security'
compose stop api >/dev/null
is "portail arrêté" "$(https portail.test /api/calendar/jeton-secret.ics)" 502
is "AzuraCast répond quand même" "$(https radio.test /api/nowplaying/1)" 200
docker logs azuraportail-proxy-caddy-1 >"$root/caddy" 2>&1
grep -q "/api/calendar/masque" "$root/caddy"
absent -qF jeton-secret "$root/caddy"
compose start api >/dev/null

begin "deuxième installation : rien ne change"
containers() { docker ps -q --no-trunc --filter name=azura | sort; }
before="$(containers)$(sha256sum "$PORTAL_ENV_FILE" "$AZP_ETC/proxy.env")"
setup --yes
is "conteneurs et réglages" "$(containers)$(sha256sum "$PORTAL_ENV_FILE" "$AZP_ETC/proxy.env")" "$before"

begin "état et comptes"
run status || { cat "$root/out" >&2; exit 1; }
grep -q "portail.test .*jusqu'au" "$root/out"
run admin-link admin@example.test
grep -q "https://portail.test/.*#" "$root/out"
refused "n'est pas un admin" admin-link inconnu@example.test
refused "réinitialisation refusée" reset-otp admin@example.test --yes
is "comptes" "$(sql 'SELECT count(*) FROM app_user')" 1

begin "pare-feu : 8080 fermé à l'extérieur, ouvert à la machine"
outside() { ip netns exec azpessai timeout 3 bash -c "exec 3<>/dev/tcp/10.231.99.1/$1" 2>/dev/null; }
outside 8080
run firewall
run firewall # relançable
if outside 8080; then echo "8080 joignable de l'extérieur" >&2; exit 1; fi
outside 443
timeout 3 bash -c 'exec 3<>/dev/tcp/127.0.0.1/8080'
compose exec -T api bash -c 'exec 3<>/dev/tcp/host.docker.internal/8080'

begin "liaison avec AzuraCast : mauvaise clé, puis la bonne"
link() { printf 'AZURACAST_STATION_ID=1\nAZURACAST_API_KEY=%s\n' "$1" >"$root/liaison"; }
before=$(sha256sum <"$PORTAL_ENV_FILE")
link mauvaise-cle
refused "liaison refusée" link --config "$root/liaison"
is "réglages inchangés" "$(sha256sum <"$PORTAL_ENV_FILE")" "$before"
link cle-d-essai
run link --config "$root/liaison" || { cat "$root/out" >&2; exit 1; }
absent -qF cle-d-essai "$root/out"
is "clé écrite" "$(sed -n 's/^AzuraCast__ApiKey=//p' "$PORTAL_ENV_FILE")" cle-d-essai
is "clé prise en compte par l'API" "$(docker exec azuraportail-api-1 printenv AzuraCast__ApiKey)" cle-d-essai
curl -sf --noproxy '*' -H 'X-API-Key: cle-d-essai' "http://127.0.0.1:8080/api/station/1/files/list?currentDirectory=" |
  grep -q '"portail"'

begin "plugin en retard : mis à jour, stations redémarrées"
run plugin
grep -q "déjà à la version" "$root/out"
echo '// ancien' >>"$AZP_HOME/plugin/azuraportail/events.php"
run plugin --yes || { cat "$root/out" >&2; exit 1; }
absent -q '// ancien' "$AZP_HOME/plugin/azuraportail/events.php"
docker exec azuracast test -f /var/azuracast/www/plugins/azuraportail/events.php
is "stations redémarrées" "$(wc -l <"$AZP_AZURACAST/etat/radios")" 1

begin "autre version par install : refusée"
refused "déjà installée" install --version 1.1.0 --yes

begin "désinstallation, données gardées, puis réinstallation"
run uninstall --yes
is "AzuraCast et Caddy restent" "$(docker ps -q --filter name=azura | wc -l)" 2
setup --yes
is "station gardée" "$(sql 'SELECT name FROM station')" Essai

begin "sauvegarde : un son"
audio=$(docker volume inspect -f '{{.Mountpoint}}' azuraportail_audio)
file=11111111111111111111111111111111
draft=22222222222222222222222222222222
install -d -o 1654 -g 1654 "$audio"/{originals,previews}
head -c 3000000 /dev/urandom >"$audio/originals/$file"
echo envoi >"$audio/originals/$draft"
echo aperçu >"$audio/previews/$file.mp3"
sound=$(sha256sum <"$audio/originals/$file")
sql "INSERT INTO audio_asset (id, station_id, owner_id, kind, title, status, created_at, updated_at)
       SELECT gen_random_uuid(), s.id, u.id, 'jingle', 'Son', 'ready', now(), now() FROM station s, app_user u;
     INSERT INTO audio_version (id, asset_id, number, origin, file_id, original_name, size_bytes, is_clipped, was_retained, created_at, updated_at)
       SELECT gen_random_uuid(), id, 1, 'upload', '$file', 'a.wav', 3000000, false, true, now(), now() FROM audio_asset;
     INSERT INTO audio_upload (id, station_id, owner_id, is_jingle, is_recording, file_name, size_bytes, fingerprint, received_bytes, created_at, updated_at)
       SELECT '$draft', s.id, u.id, true, false, 'b.wav', 10, repeat('0', 64), 6, now(), now() FROM station s, app_user u;"

begin "sauvegarde"
run backup
backup=$(find "$AZP_BACKUPS" -name 'portail-*.age')
is "un seul son gardé, sans l'envoi en cours" "$(find "$AZP_BACKUPS/sounds" -name '*.age' | wc -l)" 1
# Rien de lisible, et la clé Portal__SecretKey n'est nulle part, même chiffrée.
absent -rqa -e "$secret" -e Essai "$AZP_BACKUPS"
settings=$(age -d -i "$AZP_ETC/backup.key" "$backup" | tar -xO settings.env)
grep -qF "$password" <<<"$settings"
absent -qi secretkey <<<"$settings"
is "droits" "$(stat -c %a "$backup")" 600
run verify

begin "clés gardées à part"
with_passphrase "$AZP_HOME/azuraportail.sh export-keys $root/cles.age"
absent -qa "$secret" "$root/cles.age"

begin "sinistre, puis restauration sur une machine neuve"
compose down -v
rm -rf "$AZP_ETC" "$AZP_HOME/.env"
refused "import-keys" restore "$backup" --yes
with_passphrase "$AZP_HOME/azuraportail.sh import-keys $root/cles.age"
run restore "$backup" --yes
is "station" "$(station)" Essai
is "clé" "$(sed -n 's/^Portal__SecretKey=//p' "$PORTAL_ENV_FILE")" "$secret"
is "son" "$(sha256sum <"$audio/originals/$file")" "$sound"
is "propriétaire du son" "$(stat -c %u "$audio/originals/$file")" 1654
is "invitations oubliées" "$(sql 'SELECT count(*) FROM user_invitation')" 0
is "accès au son depuis le portail" "$(compose exec -T api head -c 3 "/data/audio/originals/$file" | wc -c)" 3

begin "restauration refusée sans rien toucher"
sql "UPDATE station SET name = 'Après'"
cp "$PORTAL_ENV_FILE" "$root/env"
sed -i "s|^Portal__SecretKey=.*|Portal__SecretKey=$(head -c 32 /dev/urandom | base64)|" "$PORTAL_ENV_FILE"
refused "n'est pas celle de cette sauvegarde" restore "$backup" --yes
cp "$root/env" "$PORTAL_ENV_FILE"
damaged=$root/portail-20260101T000000Z.age
cp "$backup" "$damaged"
middle=$(($(stat -c %s "$damaged") / 2))
byte=$(od -An -tu1 -j "$middle" -N1 "$damaged")
printf '%b' "\\$(printf '%03o' $((byte ^ 255)))" | dd of="$damaged" bs=1 seek="$middle" conv=notrunc status=none
refused "sauvegarde illisible" restore "$damaged" --yes
stored=$(find "$AZP_BACKUPS/sounds" -name '*.age')
mv "$stored" "$root/son.age"
refused "1 son(s) en défaut" verify "$backup"
mv "$root/son.age" "$stored"
is "base intacte" "$(station)" Après

begin "mise à jour refusée pendant un direct"
compose stop worker >/dev/null # il refermerait le faux direct, qu'AzuraCast ne voit pas
sql "INSERT INTO live_session (id, station_id, started_at, source, created_at, updated_at)
     SELECT gen_random_uuid(), id, now(), 'studio', now(), now() FROM station"
refused "Un direct est en cours" update --version 1.1.0 --yes
refused "Confirmation impossible" update --version 1.1.0 --yes --force
is "version" "$(version)" 1.0.0
sql "DELETE FROM live_session"
compose start worker >/dev/null

begin "mise à jour cassée : retour automatique"
before=$(databases)
refused "aucune donnée perdue" update --version 1.2.0 --yes
is "version" "$(version)" 1.0.0
is "données" "$(station)" Après
is "aucune base en trop" "$(databases)" "$before"

begin "mise à jour réussie"
run update --version 1.1.0 --yes
is "version" "$(version)" 1.1.0
is "données" "$(station)" Après

begin "retour arrière, avec un schéma plus récent"
sql "INSERT INTO \"__EFMigrationsHistory\" VALUES ('99990101000000_Future', '10.0.0'); UPDATE station SET name = 'Nouvelle version'"
run rollback --yes
is "version" "$(version)" 1.0.0
is "données d'avant la mise à jour" "$(station)" Après
grep -q "azuraportail_apres_" "$root/out"

begin "ménage des sauvegardes"
newest=$(find "$AZP_BACKUPS" -maxdepth 1 -name 'portail-*.age' | sort | tail -n 1)
for age in $(seq 2 45); do
  old=$AZP_BACKUPS/portail-$(date -u -d "-$age days" +%Y%m%dT023000Z)
  cp "$newest" "$old.age"
  cp "${newest%.age}.sounds" "$old.sounds"
done
printf orphelin >"$AZP_BACKUPS/sounds/$(printf '0%.0s' {1..64}).age"
run backup
kept=$(find "$AZP_BACKUPS" -maxdepth 1 -name 'portail-*T023000Z.age' | wc -l)
if [ "$kept" -lt 6 ] || [ "$kept" -gt 10 ]; then echo "$kept anciennes sauvegardes gardées" >&2; exit 1; fi
is "son orphelin effacé, son utile gardé" "$(find "$AZP_BACKUPS/sounds" -name '*.age')" "$stored"
is "aucun fichier de travail laissé" "$(find "$AZP_BACKUPS" -maxdepth 1 -name '.work.*' | wc -l)" 0

begin "désinstallation avec effacement, sur confirmation écrite"
refused "Confirmation impossible" uninstall --purge --yes
printf 'EFFACER LES DONNEES\n' | script -qec "$AZP_HOME/azuraportail.sh uninstall --purge" /dev/null >"$root/out"
is "volumes effacés" "$(docker volume ls -q --filter name='^azuraportail_' | wc -l)" 0
[ ! -e "$PORTAL_ENV_FILE" ] && [ -f "$AZP_ETC/backup.key" ]

begin "AzuraCast déjà à l'antenne : rien sans le demander"
docker compose -p azuraportail-proxy down -v >/dev/null 2>&1
docker compose -p azuracast down -v >/dev/null 2>&1
rm -rf "$AZP_HOME" "$AZP_ETC" "$AZP_AZURACAST" "$AZP_BACKUPS"
mkdir -p "$AZP_AZURACAST"
(cd "$AZP_AZURACAST" && bash "$root/docker.sh" <<<"") >/dev/null 2>&1
radio() { curl -s --noproxy '*' --max-time 5 -o /dev/null -w '%{http_code}' "http://127.0.0.1:$1/api/nowplaying/1"; }
for _ in $(seq 30); do [ "$(radio 80 || true)" = 200 ] && break; sleep 1; done
if setup --config "$root/reponses" --yes; then echo "AzuraCast modifié sans accord" >&2; exit 1; fi
grep -q -- "--existing-azuracast" "$root/out"
[ ! -e "$AZP_ETC" ]
is "toujours sur le port 80" "$(radio 80)" 200

begin "bascule ratée : AzuraCast revient sur ses ports"
if AZP_TLS=ceci_n_existe_pas setup --config "$root/reponses" --existing-azuracast --yes; then
  echo "la bascule aurait dû échouer" >&2
  exit 1
fi
grep -q "remis sur ses ports" "$root/out"
answering() { for _ in $(seq 30); do [ "$(radio "$1" || true)" = 200 ] && return 0; sleep 1; done; return 1; }
answering 80
[ ! -e "$AZP_AZURACAST/docker-compose.override.yml" ] && [ ! -e "$AZP_AZURACAST/.env" ]

begin "ajout à un AzuraCast existant"
setup --config "$root/reponses" --existing-azuracast --yes || { cat "$root/out" >&2; exit 1; }
is "AzuraCast déplacé" "$(radio 8080)" 200
is "HTTPS devant" "$(https radio.test /api/nowplaying/1)" 200
is "réglages" "$(setting_of history_keep_days) $(setting_of ip_source) $(setting_of always_use_ssl)" "60 xff 0"
saved=$(find "$AZP_BACKUPS" -name azuracast.zip | sort | tail -n 1)
grep -q "history_keep_days 14" "$saved" # sauvegarde d'AzuraCast faite avant tout changement
before="$(docker ps -q --no-trunc --filter name=azura | sort)"
setup --yes || { cat "$root/out" >&2; exit 1; }
is "deuxième passage sans effet" "$(docker ps -q --no-trunc --filter name=azura | sort)" "$before"

echo "Tout est vert en ${SECONDS}s."

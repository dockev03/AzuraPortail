#!/usr/bin/env bash
# Essai complet d'azuraportail.sh avec de vrais conteneurs : sauvegarde, sinistre, restauration, mise à jour.
#   sudo deploy/tests/scenario.sh <image déjà construite>
# Crée puis EFFACE le projet Docker « azuraportail » : refuse de démarrer s'il existe déjà.
set -Eeuo pipefail

base_image=${1:?image du portail attendue}
here=$(cd "$(dirname "$0")/.." && pwd)
if [ -n "$(docker volume ls -q --filter name='^azuraportail_')" ]; then
  echo "Un portail existe sur cette machine : essai refusé." >&2
  exit 1
fi

root=$(mktemp -d)
export AZP_HOME=$root/home AZP_ETC=$root/etc AZP_BACKUPS=$root/backups
export PORTAL_IMAGE=azuraportail-scenario PORTAL_PORT=${PORTAL_PORT:-18090} PORTAL_ENV_FILE=$AZP_ETC/azuraportail.env
mkdir -p "$AZP_HOME" "$AZP_ETC"
cp "$here/azuraportail.sh" "$here/compose.yml" "$AZP_HOME/"
step=préparation

compose() { docker compose --progress quiet --project-directory "$AZP_HOME" -f "$AZP_HOME/compose.yml" "$@"; }
finish() {
  local code=$?
  if [ "$code" -ne 0 ]; then
    echo "ÉCHEC pendant : $step" >&2
    tail -n 30 "$root/out" >&2 || true
    compose logs --tail 20 api worker >&2 || true
  fi
  PORTAL_VERSION=1.0.0 compose down -v --remove-orphans >/dev/null 2>&1 || true
  docker rmi -f "$PORTAL_IMAGE":{1.0.0,1.1.0,1.2.0} >/dev/null 2>&1 || true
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

docker tag "$base_image" "$PORTAL_IMAGE:1.0.0"
docker tag "$base_image" "$PORTAL_IMAGE:1.1.0"
# Version cassée : ses commandes marchent, son API ne démarre pas.
docker build -q -t "$PORTAL_IMAGE:1.2.0" - >/dev/null <<DOCKER
FROM $base_image
USER root
RUN printf '#!/bin/bash\n[ "\$*" != AzuraPortail.Api.dll ] || exit 1\nexec /usr/bin/dotnet "\$@"\n' >/usr/local/bin/dotnet && chmod 755 /usr/local/bin/dotnet
USER 1654
DOCKER

begin "installation"
secret=$(head -c 32 /dev/urandom | base64)
# shellcheck disable=SC2016 # un « $ » littéral, exprès
password='mot$de{passe}#1'
cat >"$PORTAL_ENV_FILE" <<ENV
POSTGRES_PASSWORD=$password
ConnectionStrings__Portal=Host=postgres;Username=azuraportail;Password=$password;Database=azuraportail
Portal__PublicUrl=https://portail.example
Portal__SecretKey=$secret
ENV
echo PORTAL_VERSION=1.0.0 >"$AZP_HOME/.env"
compose up -d --wait postgres
compose run --rm --no-deps -T api dotnet AzuraPortail.Api.dll migrate >/dev/null
compose run --rm --no-deps -T api dotnet AzuraPortail.Api.dll create-admin admin@example.test \
  --name Admin --station-name Essai --time-zone Europe/Paris >/dev/null 2>&1
compose up -d api worker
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
printf 'X' | dd of="$damaged" bs=1 seek=$(($(stat -c %s "$damaged") / 2)) conv=notrunc status=none
refused "sauvegarde illisible" restore "$damaged" --yes
stored=$(find "$AZP_BACKUPS/sounds" -name '*.age')
mv "$stored" "$root/son.age"
refused "1 son(s) en défaut" verify "$backup"
mv "$root/son.age" "$stored"
is "base intacte" "$(station)" Après

begin "mise à jour refusée pendant un direct"
sql "INSERT INTO live_session (id, station_id, started_at, source, created_at, updated_at)
     SELECT gen_random_uuid(), id, now(), 'studio', now(), now() FROM station"
refused "Un direct est en cours" update --version 1.1.0 --yes
refused "Confirmation impossible" update --version 1.1.0 --yes --force
is "version" "$(version)" 1.0.0
sql "DELETE FROM live_session"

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

echo "Tout est vert en ${SECONDS}s."

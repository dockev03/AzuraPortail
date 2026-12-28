#!/usr/bin/env bash
# SC1091 : /etc/os-release. SC2153 : les réponses de l'installation sont posées par leur nom.
# shellcheck disable=SC1091,SC2153
# Installation et exploitation du portail (INS-03, INS-04, INS-06).
# Mode d'emploi : docs/INSTALLATION.md. Sur un serveur neuf, ce seul fichier suffit pour commencer.
set -Eeuo pipefail
umask 077

home=${AZP_HOME:-/opt/azuraportail}
etc=${AZP_ETC:-/etc/azuraportail}
backups=${AZP_BACKUPS:-/var/backups/azuraportail}
env_file=$etc/azuraportail.env
key_file=$etc/backup.key
secret_file=$etc/secret.env # posé par import-keys, repris par restore sur une machine neuve
state_file=$home/rollback.env
sounds=$backups/sounds
database=azuraportail
keep_days=7
keep_weeks=4
export PORTAL_ENV_FILE=$env_file
logs=${AZP_LOGS:-/var/log/azuraportail}
azuracast=${AZP_AZURACAST:-/var/azuracast}
units=${AZP_SYSTEMD:-/etc/systemd/system}
docker_sh_url=${AZP_DOCKER_SH_URL:-https://raw.githubusercontent.com/AzuraCast/AzuraCast/stable/docker.sh}
docker_key=9DC858229FC7DD38854AE2D88D81803C0EBFCD88 # empreinte publiée par Docker
portal_port=${PORTAL_PORT:-8081}
plugin_path=/var/azuracast/www/plugins/azuraportail
radio_port=8080
radio_https=8443
answers_names="PORTAL_DOMAIN RADIO_DOMAIN ACME_EMAIL STATION_NAME ADMIN_EMAIL ADMIN_NAME TIME_ZONE \
SMTP_HOST SMTP_PORT SMTP_SECURITY SMTP_USER SMTP_FROM"

trial=azuraportail-essai-$$
reserve=$((2 * 1024 * 1024 * 1024)) # laissés libres : le disque est partagé avec AzuraCast
work=
undo=
yes=false
force=false
new_secret=false
version=
config=
image_file=
dry_run=false
purge=false
existing=false
log=
admin_link=

say() { printf '%s\n' "$*"; }
warn() { printf 'Attention : %s\n' "$*" >&2; }
die() {
  printf 'Erreur : %s\n' "$*" >&2
  if [ -n "$log" ]; then
    printf 'Erreur : %s\n' "$*" >>"$log"
    printf 'Journal : %s. Relancer la même commande pour reprendre.\n' "$log" >&2
  fi
  exit 1
}

usage() {
  cat <<'USAGE'
Usage : azuraportail.sh <commande> [options]
  install --version X.Y.Z     installe AzuraCast et le portail sur un serveur Debian neuf
  link                        relie le portail à la station, avec la clé d'API d'AzuraCast
  plugin                      met le plugin AzuraCast à la version du portail (coupe l'antenne)
  status                      versions, santé, certificats, disque, sauvegarde
  admin-link <e-mail>         nouveau lien pour un admin existant
  reset-otp <e-mail>          dernier recours : retire la double authentification d'un compte
  uninstall [--purge]         désinstalle le portail, garde les données sauf --purge
  backup                      sauvegarde chiffrée : base, sons, réglages
  verify [fichier]            essaie de restaurer une sauvegarde à part (la dernière par défaut)
  restore <fichier>           remet le portail dans l'état d'une sauvegarde
  update --version X.Y.Z      met à jour le portail, refusé pendant un direct
  rollback                    revient à la version d'avant la dernière mise à jour
  export-keys <fichier>       clés à garder hors du serveur, protégées par une phrase secrète
  import-keys <fichier>       les remet en place sur une machine neuve
  alert <backup|verify>       prévient les admins d'un échec (appelé par systemd)
  firewall                    ferme 8080 et 8443 à l'extérieur (appelé par systemd)
Options : --yes (sans question), --force (malgré un direct, demande confirmation),
          --new-secret-key (restore : la clé Portal__SecretKey d'origine est perdue)
          install : --config <fichier> (réponses, NOM=valeur), --dry-run, --image-file <fichier>,
                    --existing-azuracast (ajoute le portail à un AzuraCast déjà en place)
          link    : --config <fichier> (AZURACAST_STATION_ID, AZURACAST_API_KEY)
USAGE
}

# --- Outils -----------------------------------------------------------------

compose() { docker compose --progress quiet --project-directory "$home" -f "$home/compose.yml" "$@"; }
# Une commande du portail, dans un conteneur jetable de la version en place.
portal() { compose run --rm --no-deps -T --quiet-pull api dotnet AzuraPortail.Api.dll "$@" </dev/null; }
sql() { compose exec -T postgres psql -X -q -At -v ON_ERROR_STOP=1 -U azuraportail -d "${2:-$database}" -c "$1" </dev/null; }
stamp() { date -u +%Y%m%dT%H%M%SZ; }
setting() { [ ! -f "$2" ] || sed -n "s/^$1=//p" "$2" | tail -n 1; }
free_bytes() { df -B1 --output=avail "$1" | tail -n 1; }
room_for() { # <octets> <dossier>
  [ "$(free_bytes "$2")" -gt $(($1 + reserve)) ] ||
    die "espace insuffisant dans $2 : $(($1 / 1048576)) Mo à écrire, et 2 Go doivent rester libres."
}
current_version() { setting PORTAL_VERSION "$home/.env"; }
# Le nom du réglage ne tient pas compte de la casse : la clé ne doit passer sous aucune forme.
without_secret() { grep -ivE '^[[:space:]]*(export[[:space:]]+)?Portal__SecretKey[[:space:]]*=' "$1" || true; }
secret_of() { [ ! -f "$1" ] || sed -n 's/^Portal__SecretKey=//Ip' "$1" | tail -n 1; }
# Reconnaît la clé sans la révéler : 32 octets aléatoires ne se retrouvent pas depuis leur empreinte.
secret_print() { printf 'azuraportail:%s' "$1" | sha256sum | cut -d' ' -f1; }

confirm() { # <question> <mot attendu>
  $yes && return 0
  [ -t 0 ] || die "$1 Confirmation impossible sans terminal : ajouter --yes."
  local answer
  read -r -p "$1 Taper « $2 » pour continuer : " answer
  [ "$answer" = "$2" ] || die "abandon, rien n'a été changé."
}

need() {
  [ "$(id -u)" -eq 0 ] || die "à lancer en root."
  local tool
  for tool in docker age age-keygen flock tar sha256sum; do
    command -v "$tool" >/dev/null || die "« $tool » est absent."
  done
  [ -f "$home/compose.yml" ] || die "$home/compose.yml est absent."
}

# Une seule opération à la fois. Le verrou tombe avec le script, même tué.
lock() {
  mkdir -p "$backups" "$sounds"
  exec 9>"$backups/.lock"
  flock -n 9 || die "une autre sauvegarde, restauration ou mise à jour est en cours."
  work=$(mktemp -d "$backups/.work.XXXXXX")
}

finish() {
  local code=$?
  trap - EXIT ERR
  set +e
  if [ -n "$undo" ]; then
    warn "échec, retour à l'état d'avant."
    "$undo"
  fi
  docker rm -fv "$trial" >/dev/null 2>&1
  [ -z "$work" ] || rm -rf -- "$work"
  exit "$code"
}
trap finish EXIT
trap 'warn "commande en échec, ligne $LINENO."' ERR
trap 'exit 129' HUP
trap 'exit 130' INT
trap 'exit 143' TERM

audio_dir() {
  local id
  id=$(docker volume inspect -f '{{.Mountpoint}}' azuraportail_audio 2>/dev/null) || die "volume azuraportail_audio absent."
  [ -d "$id" ] || die "dossier des sons illisible : $id."
  printf '%s' "$id"
}

# Répond « 200 » au chemin demandé ? L'image n'a ni curl ni wget.
answers() { # <conteneur> <chemin>
  # shellcheck disable=SC2016 # développé dans le conteneur
  docker exec "$1" bash -c '
    exec 3<>/dev/tcp/127.0.0.1/8080 && printf "GET %s HTTP/1.0\r\nHost: localhost\r\n\r\n" "$1" >&3 &&
    read -r -t 10 _ status _ <&3 && [ "$status" = 200 ]' _ "$2" >/dev/null 2>&1
}

wait_for() { # <conteneur> <chemin> <secondes>
  local end=$((SECONDS + $3))
  until answers "$1" "$2"; do
    # Arrêté pour de bon : inutile d'attendre, chaque seconde est une seconde d'arrêt du portail.
    [ "$SECONDS" -lt "$end" ] && [ "$(docker inspect -f '{{.State.Status}}' "$1" 2>/dev/null)" != exited ] || return 1
    sleep 2
  done
}

opened() {
  compose up -d --no-deps api worker >/dev/null || return 1
  local api
  api=$(compose ps -q api)
  wait_for "$api" /health 90 || { warn "l'API ne répond pas."; return 1; }
  wait_for "$api" /health/worker 120 || { warn "les tâches de fond ne répondent pas."; return 1; }
}

has_database() { [ "$(sql "SELECT count(*) FROM pg_database WHERE datname = '$1'" postgres)" = 1 ]; }

# Échange de noms, en une transaction : la base en place est mise de côté, jamais effacée.
swap_database() { # <nouvelle> <nom donné à l'ancienne>
  sql "SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity
       WHERE datname IN ('$database', '$1') AND pid <> pg_backend_pid()" postgres >/dev/null
  sql "BEGIN; ALTER DATABASE $database RENAME TO $2; ALTER DATABASE $1 RENAME TO $database; COMMIT" postgres
}

live_check() {
  local reason
  reason=$(portal update-check 2>&1) && return 0
  reason=$(tail -n 1 <<<"$reason")
  $force || die "refusé. ${reason:-Le portail ne répond pas.} --force passe outre, après confirmation."
  warn "${reason:-Le portail ne répond pas.}"
  yes=false confirm "Le portail va s'arrêter malgré tout." "PENDANT LE DIRECT"
}

# --- Sauvegarde -------------------------------------------------------------

recipient() {
  if [ ! -f "$key_file" ]; then
    # Une nouvelle clé ne lirait pas les anciens sons : on ne mélange jamais deux clés.
    ! compgen -G "$backups/portail-*.age" >/dev/null ||
      die "$key_file est absent alors que des sauvegardes existent. Le remettre avec import-keys."
    mkdir -p "$etc"
    age-keygen -o "$key_file" 2>/dev/null
    warn "clé de sauvegarde créée. Lancer « export-keys » et garder le fichier hors du serveur : sans lui, une panne du serveur rend les sauvegardes illisibles."
  fi
  age-keygen -y "$key_file"
}

dump_database() { # <dossier>
  room_for "$(sql "SELECT pg_database_size('$database')")" "$1"
  # L'export et les comptages voient le même instant, grâce au même instantané.
  compose exec -T postgres rm -f /var/lib/postgresql/portail.dump </dev/null
  compose exec -T postgres psql -X -q -At -F ' ' -v ON_ERROR_STOP=1 -U azuraportail -d "$database" >"$1/counts" <<'SQL'
BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;
SELECT pg_export_snapshot() AS snapshot \gset
\setenv SNAPSHOT :snapshot
\! pg_dump -U azuraportail -d azuraportail --snapshot="$SNAPSHOT" -Fc -f /var/lib/postgresql/portail.part && mv /var/lib/postgresql/portail.part /var/lib/postgresql/portail.dump
SELECT format('SELECT %L, count(*) FROM %I.%I', relname, nspname, relname)
FROM pg_class c JOIN pg_namespace n ON n.oid = relnamespace
WHERE relkind = 'r' AND nspname = 'public' ORDER BY relname \gexec
COMMIT;
SQL
  compose exec -T postgres cat /var/lib/postgresql/portail.dump </dev/null >"$1/db.dump" || die "l'export de la base a échoué."
  compose exec -T postgres rm -f /var/lib/postgresql/portail.dump </dev/null
  [ -s "$1/counts" ] || die "comptage de la base vide."
}

# Un son est chiffré une seule fois, rangé sous l'empreinte de son contenu. La liste : « empreinte taille chemin ».
store_sounds() { # <destinataire> <liste>
  local root index id path size mtime sha known folder
  root=$(audio_dir)
  index=$backups/sounds.index # évite de relire chaque nuit des sons qui n'ont pas bougé
  declare -A seen=() uploading=()
  if [ -f "$index" ]; then
    while IFS=$'\t' read -r known sha; do seen[$known]=$sha; done <"$index"
  fi
  sql "SELECT replace(id::text, '-', '') FROM audio_upload" >"$work/uploads"
  while read -r id; do uploading[$id]=1; done <"$work/uploads"
  : >"$2"
  : >"$work/index"
  # Aperçus, formes d'onde et copies de la bibliothèque se refont : seuls ces deux dossiers comptent.
  for folder in originals corrected; do
    [ -d "$root/$folder" ] || continue
    find "$root/$folder" -maxdepth 1 -type f ! -name '*.part' ! -name '*.avant-*' -print0 >"$work/files"
    while IFS= read -r -d '' path; do
      id=${path##*/}
      [ -z "${uploading[$id]:-}" ] || continue
      # Effacé entre-temps par le portail : rien à garder.
      read -r size mtime < <(stat -c '%s %.9Y' "$path" 2>/dev/null) || continue
      known=$folder/$id:$size:$mtime
      sha=${seen[$known]:-}
      if [ -z "$sha" ] || [ ! -f "$sounds/$sha.age" ]; then
        room_for "$size" "$backups"
        sha=$(sha256sum <"$path") || die "son illisible : $path"
        sha=${sha%% *}
        if [ ! -f "$sounds/$sha.age" ]; then
          age -r "$1" -o "$work/sound.age" "$path"
          # Relu aussitôt : une copie n'est rangée que si elle redonne exactement le son.
          [ "$(unlock "$work/sound.age" | sha256sum)" = "$sha  -" ] ||
            die "$folder/$id a changé pendant la sauvegarde. La relancer."
          mv "$work/sound.age" "$sounds/$sha.age"
        fi
      fi
      printf '%s\t%s\n' "$known" "$sha" >>"$work/index"
      printf '%s %s %s\n' "$sha" "$size" "$folder/$id" >>"$2"
    done <"$work/files"
  done
  mv "$work/index" "$index"
}

unlock() { age -d -i "$key_file" "$1"; }

make_backup() { # [suffixe], renseigne backup_file
  local to name dir=$work/new
  to=$(recipient)
  name=portail-$(stamp)${1:-}
  mkdir "$dir"
  say "Sauvegarde : base..."
  dump_database "$dir"
  say "Sauvegarde : sons..."
  store_sounds "$to" "$dir/sounds.list"
  without_secret "$env_file" >"$dir/settings.env"
  {
    printf 'format=1\nversion=%s\n' "$(current_version)"
    printf 'db_bytes=%s\n' "$(sql "SELECT pg_database_size('$database')")"
    printf 'secret_print=%s\n' "$(secret_print "$(secret_of "$env_file")")"
  } >"$dir/manifest"
  tar -C "$dir" -c manifest counts sounds.list settings.env db.dump | age -r "$to" -o "$work/backup.age"
  unlock "$work/backup.age" | tar -t >/dev/null
  # Liste en clair des seules empreintes : le ménage sait quels sons servent encore sans rien déchiffrer.
  cut -d' ' -f1 "$dir/sounds.list" | sort -u >"$backups/$name.sounds"
  mv "$work/backup.age" "$backups/$name.age"
  rm -rf -- "$dir"
  sync "$backups/$name.age" "$backups/$name.sounds"
  backup_file=$backups/$name.age
  say "Sauvegarde terminée : $backup_file"
}

# Garde 7 jours et 4 semaines (la plus récente de chaque), les dernières 24 h, et celle du retour arrière.
prune() {
  local file name day week age_hours protected sha
  local -A days=() weeks=() used=()
  protected=$(setting BACKUP "$state_file")
  while IFS= read -r file; do
    name=${file##*/portail-}
    day=${name:0:8}
    week=$(date -u -d "$day" +%G%V)
    age_hours=$((($(date -u +%s) - $(date -u -d "$day ${name:9:2}:${name:11:2}:${name:13:2}" +%s)) / 3600))
    local keep=false
    if [ -z "${days[$day]:-}" ] && [ "${#days[@]}" -lt "$keep_days" ]; then days[$day]=1; keep=true; fi
    if [ -z "${weeks[$week]:-}" ] && [ "${#weeks[@]}" -lt "$keep_weeks" ]; then weeks[$week]=1; keep=true; fi
    if $keep || [ "$age_hours" -lt 24 ] || [ "$file" = "$protected" ]; then continue; fi
    rm -f -- "$file" "${file%.age}.sounds"
    say "Ancienne sauvegarde effacée : ${file##*/}"
  done < <(list_backups)

  while IFS= read -r file; do
    if [ ! -f "${file%.age}.sounds" ]; then
      warn "${file##*/} n'a plus sa liste de sons : aucun son n'est effacé."
      return 0
    fi
    while read -r sha; do used[$sha]=1; done <"${file%.age}.sounds"
  done < <(list_backups)
  while IFS= read -r -d '' file; do
    sha=${file##*/}
    [ -n "${used[${sha%.age}]:-}" ] || rm -f -- "$file"
  done < <(find "$sounds" -maxdepth 1 -type f -name '*.age' -print0)
}

list_backups() { # de la plus récente à la plus ancienne
  find "$backups" -maxdepth 1 -type f -regextype posix-extended \
    -regex '.*/portail-[0-9]{8}T[0-9]{6}Z(-avant-maj)?\.age' | sort -r
}

cmd_backup() {
  need
  lock
  make_backup
  prune
}

# --- Contrôle et restauration -----------------------------------------------

unpack() { # <fichier>, vers $work/old
  [ -f "$1" ] || die "$1 est introuvable."
  [ -f "$key_file" ] || die "$key_file est absent : le remettre avec import-keys."
  mkdir "$work/old"
  unlock "$1" | tar -C "$work/old" -x --no-same-owner manifest counts sounds.list settings.env db.dump ||
    die "sauvegarde illisible : fichier abîmé, ou clé d'une autre installation."
  [ "$(setting format "$work/old/manifest")" = 1 ] || die "format de sauvegarde inconnu : portail plus récent ?"
  ! grep -qvE '^[0-9a-f]{64} [0-9]+ (originals/[0-9a-f]{32}|corrected/[0-9a-f]{32}\.flac)$' "$work/old/sounds.list" ||
    die "liste des sons invalide."
}

# Restaure pour de vrai, dans un PostgreSQL jetable et sans réseau, puis compare.
test_restore() {
  local end=$((SECONDS + 90)) tables
  say "Essai : base..."
  room_for "$(setting db_bytes "$work/old/manifest")" "$backups"
  docker run -d --rm --name "$trial" --network none --memory 1g --cpus 1 \
    -e POSTGRES_USER=azuraportail -e POSTGRES_HOST_AUTH_METHOD=trust \
    "$(compose config --images postgres)" >/dev/null
  until docker exec "$trial" pg_isready -q -h 127.0.0.1 -U azuraportail; do
    [ "$SECONDS" -lt "$end" ] || die "le PostgreSQL d'essai ne démarre pas."
    sleep 1
  done
  docker exec -i "$trial" pg_restore -U azuraportail -d azuraportail --exit-on-error <"$work/old/db.dump" ||
    die "la base de cette sauvegarde ne se restaure pas."
  trial_sql "$(sed -E "s/^([a-zA-Z0-9_]+) [0-9]+$/SELECT '\1', count(*) FROM \"\1\";/" "$work/old/counts")" >"$work/counts"
  cmp -s "$work/old/counts" "$work/counts" || die "le nombre de lignes diffère après restauration."
  tables=$(wc -l <"$work/counts")
  [ "$tables" -gt 0 ] || die "sauvegarde sans table."

  say "Essai : sons..."
  : >"$work/faults"
  while read -r sha _ path; do
    [ -f "$sounds/$sha.age" ] && [ "$(unlock "$sounds/$sha.age" 2>/dev/null | sha256sum)" = "$sha  -" ] ||
      echo "$path : absent ou abîmé dans la sauvegarde" >>"$work/faults"
  done <"$work/old/sounds.list"
  # Les sons que la base annonce prêts doivent être là. Même règle que AudioStorage.SourcePath.
  trial_sql "SELECT CASE WHEN v.origin IN ('correction', 'edit')
      THEN 'corrected/' || replace(v.file_id::text, '-', '') || '.flac'
      ELSE 'originals/' || replace(v.file_id::text, '-', '') END
    FROM audio_version v JOIN audio_asset a ON a.id = v.asset_id
    WHERE a.status = 'ready' AND a.deleted_at IS NULL AND v.deleted_at IS NULL;" | sort -u >"$work/expected"
  cut -d' ' -f3 "$work/old/sounds.list" | sort -u | comm -23 "$work/expected" - |
    sed 's/$/ : connu de la base, absent du disque au moment de la sauvegarde/' >>"$work/faults"
  docker rm -fv "$trial" >/dev/null
  say "Essai : $tables tables et $(wc -l <"$work/old/sounds.list") son(s) contrôlés."
}

trial_sql() { docker exec -i "$trial" psql -X -q -At -F ' ' -v ON_ERROR_STOP=1 -U azuraportail -d azuraportail <<<"$1"; }

show_faults() { head -n 20 "$work/faults" >&2; }

cmd_verify() {
  local file=${1:-}
  need
  lock
  [ -n "$file" ] || file=$(list_backups | sed -n 1p)
  [ -n "$file" ] || die "aucune sauvegarde dans $backups."
  say "Contrôle de ${file##*/}"
  unpack "$file"
  test_restore
  if [ -s "$work/faults" ]; then
    show_faults
    die "$(wc -l <"$work/faults") son(s) en défaut dans ${file##*/}."
  fi
  say "Sauvegarde utilisable : ${file##*/}"
}

check_secret() {
  local secret
  if [ ! -f "$env_file" ]; then
    # Machine neuve : réglages de la sauvegarde, plus la clé gardée à part.
    secret=$(secret_of "$secret_file")
    if [ -z "$secret" ]; then
      $new_secret || die "Portal__SecretKey manque : lancer import-keys, ou --new-secret-key si elle est perdue."
      secret=$(head -c 32 /dev/urandom | base64)
    fi
    { cat "$work/old/settings.env"; printf 'Portal__SecretKey=%s\n' "$secret"; } >"$work/env"
  else
    secret=$(secret_of "$env_file")
  fi
  if [ "$(secret_print "$secret")" != "$(setting secret_print "$work/old/manifest")" ]; then
    $new_secret || die "Portal__SecretKey n'est pas celle de cette sauvegarde : les codes OTP ne marcheraient plus. Remettre la bonne clé (export-keys), ou ajouter --new-secret-key si elle est perdue."
    warn "autre clé Portal__SecretKey : codes OTP inutilisables, prévoir les codes de secours ou reset-otp."
  fi
}

write_sounds() {
  local root owner sha size path target
  root=$(audio_dir)
  owner=$(stat -c '%u:%g' "$root")
  while read -r sha size path; do
    target=$root/$path
    if [ -f "$target" ] && [ "$(sha256sum <"$target")" = "$sha  -" ]; then continue; fi
    [ -f "$sounds/$sha.age" ] || continue # déjà signalé, et accepté
    room_for "$size" "$root"
    [ -d "${target%/*}" ] || install -d -m 755 -o "${owner%:*}" -g "${owner#*:}" "${target%/*}"
    unlock "$sounds/$sha.age" >"$target.part" || { rm -f "$target.part"; continue; }
    chown "$owner" "$target.part"
    chmod 644 "$target.part"
    [ ! -f "$target" ] || mv "$target" "$target.avant-$now"
    mv "$target.part" "$target"
  done <"$work/old/sounds.list"
}

swapped=false
undo_restore() {
  compose stop api worker >/dev/null
  if $swapped; then swap_database "$aside" azuraportail_restauration; fi
  sql "DROP DATABASE IF EXISTS azuraportail_restauration" postgres
  opened && warn "le portail tourne à nouveau sur la base d'avant."
}

leftovers() {
  local name
  while read -r name; do
    say "Base gardée de côté : $name. À effacer une fois sûr :"
    say "  docker compose -f $home/compose.yml exec postgres dropdb -U azuraportail $name"
  done < <(sql "SELECT datname FROM pg_database WHERE datname LIKE 'azuraportail\_%' ORDER BY 1" postgres)
}

cmd_restore() {
  local file=${1:-} fresh=false
  [ -n "$file" ] || { usage >&2; exit 2; }
  need
  lock
  now=$(stamp)
  now=${now,,}
  aside=azuraportail_avant_$now
  unpack "$file"
  check_secret
  if [ -f "$work/env" ]; then
    fresh=true
    mkdir -p "$etc"
    install -m 600 "$work/env" "$env_file"
    say "Réglages repris de la sauvegarde : $env_file"
  fi
  [ -n "$(current_version)" ] || printf 'PORTAL_VERSION=%s\n' "$(setting version "$work/old/manifest")" >>"$home/.env"
  compose up -d --wait postgres >/dev/null
  compose up --no-start --no-deps api >/dev/null # crée les volumes
  test_restore
  if [ -s "$work/faults" ]; then
    show_faults
    confirm "$(wc -l <"$work/faults") son(s) ne pourront pas être remis." SANS
  fi
  $fresh || live_check
  confirm "Le portail va revenir à l'état de ${file##*/}. Tout ce qui a été fait depuis sera mis de côté." RESTAURER

  write_sounds
  sql "DROP DATABASE IF EXISTS azuraportail_restauration" postgres
  sql "CREATE DATABASE azuraportail_restauration" postgres
  compose exec -T postgres pg_restore -U azuraportail -d azuraportail_restauration --exit-on-error <"$work/old/db.dump"

  undo=undo_restore
  compose stop api worker >/dev/null
  swap_database azuraportail_restauration "$aside"
  swapped=true
  portal schema-check || die "cette sauvegarde vient d'une version plus récente du portail."
  portal migrate
  portal after-restore
  opened || die "le portail restauré ne répond pas."
  undo=
  rm -f "$secret_file"
  say "Portail restauré."
  warn "à refaire à la main si besoin : comptes, appareils du studio et clés d'API révoqués depuis cette sauvegarde sont de nouveau valables."
  leftovers
}

# --- Mise à jour et retour arrière ------------------------------------------

set_version() {
  { grep -v '^PORTAL_VERSION=' "$home/.env" || true; printf 'PORTAL_VERSION=%s\n' "$1"; } >"$work/dotenv"
  install -m 644 "$work/dotenv" "$home/.env"
}

fetch() { # <version> : une version publiée ne change pas, présente elle suffit
  local image
  image=$(PORTAL_VERSION=$1 compose config --images api | grep ":${1//./\\.}\$") # sans celle de la base
  docker image inspect "$image" >/dev/null 2>&1 || PORTAL_VERSION=$1 compose pull -q api ||
    die "version $1 introuvable."
}

# Les fichiers d'installation de la nouvelle version, s'ils sont dans l'image.
new_files() { # <version>
  local image
  image=$(PORTAL_VERSION=$1 compose config --images api | grep ":${1//./\\.}\$")
  docker run --rm --network none --entrypoint test "$image" -f /app/deploy/compose.yml || return 0
  extract "$image" "$work/image"
}

restore_compose() { [ ! -f "$1" ] || place "$1" "$home/compose.yml" 644; }

# Une fois la mise à jour acquise : script, tâches planifiées et Caddy. Le compose d'avant sert au retour arrière.
apply_files() {
  local from=$work/image/deploy
  [ -d "$from" ] || return 0
  [ ! -f "$work/compose.yml" ] || install -m 644 "$work/compose.yml" "$home/compose.previous.yml"
  place "$from/azuraportail.sh" "$home/azuraportail.sh" 755
  ! plugin_differs "$work/image/plugin" ||
    warn "le plugin AzuraCast a changé. Hors antenne : azuraportail.sh plugin"
  install_units "$from"
  [ -f "$etc/proxy.env" ] || return 0
  export PROXY_ENV_FILE=$etc/proxy.env
  if ! cmp -s "$from/Caddyfile" "$home/Caddyfile"; then
    place "$from/Caddyfile" "$home/Caddyfile" 644
    proxy exec -T caddy caddy reload --config /etc/caddy/Caddyfile --address unix//config/admin.sock >/dev/null 2>&1 ||
      warn "Caddy garde son ancienne configuration : voir « docker logs azuraportail-proxy-caddy-1 »."
  fi
  if ! cmp -s "$from/proxy.yml" "$home/proxy.yml"; then
    place "$from/proxy.yml" "$home/proxy.yml" 644
    warn "Caddy a changé. L'appliquer coupe les auditeurs quelques secondes : docker compose -p azuraportail-proxy -f $home/proxy.yml up -d"
  fi
}

# L'essai se fait avant d'ouvrir : le studio n'a encore rien pu envoyer, la copie de la base est exacte.
undo_update() {
  docker rm -fv "$trial" >/dev/null 2>&1
  if has_database "$aside"; then
    sql "SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity
         WHERE datname = '$database' AND pid <> pg_backend_pid()" postgres >/dev/null
    sql "ALTER DATABASE $database RENAME TO azuraportail_echec" postgres &&
      sql "ALTER DATABASE $aside RENAME TO $database" postgres &&
      sql "DROP DATABASE azuraportail_echec" postgres
  fi
  set_version "$previous"
  restore_compose "$work/compose.yml"
  opened && warn "retour à la version $previous, aucune donnée perdue."
}

cmd_update() {
  local old_copy
  [[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.]+)?$ ]] || { usage >&2; exit 2; }
  need
  previous=$(current_version)
  [ -n "$previous" ] || die "version en place inconnue dans $home/.env."
  [ "$version" != "$previous" ] || { say "Version $version déjà en place."; return 0; }
  lock
  now=$(stamp)
  now=${now,,}
  aside=azuraportail_avant_$now
  live_check
  fetch "$version"
  new_files "$version"
  PORTAL_VERSION=$version portal schema-check || die "la version $version ne convient pas à cette base. Pour revenir en arrière : rollback."
  confirm "Mise à jour de $previous vers $version. Le portail s'arrête quelques minutes, l'antenne continue." OUI
  make_backup -avant-maj
  room_for "$(sql "SELECT pg_database_size('$database')")" "$backups"
  live_check # la sauvegarde a pu durer

  undo=undo_update
  [ ! -f "$work/image/deploy/compose.yml" ] || {
    cp "$home/compose.yml" "$work/compose.yml"
    place "$work/image/deploy/compose.yml" "$home/compose.yml" 644
  }
  compose stop api worker >/dev/null
  sql "SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname = '$database'" postgres >/dev/null
  sql "CREATE DATABASE $aside TEMPLATE $database" postgres
  PORTAL_VERSION=$version portal migrate
  PORTAL_VERSION=$version compose run -d --no-deps --name "$trial" api >/dev/null
  wait_for "$trial" /health 90 || die "la version $version ne répond pas."
  answers "$trial" / || die "la version $version ne sert pas le site."
  docker rm -fv "$trial" >/dev/null

  old_copy=$(setting DATABASE "$state_file")
  printf 'VERSION=%s\nDATABASE=%s\nBACKUP=%s\n' "$previous" "$aside" "$backup_file" >"$work/state"
  set_version "$version"
  mv "$work/state" "$state_file"
  undo=
  apply_files
  if [ -n "$old_copy" ] && [ "$old_copy" != "$aside" ]; then
    sql "DROP DATABASE IF EXISTS $old_copy" postgres # remplacée par la nouvelle copie
  fi
  opened || die "la version $version est ouverte mais répond mal. Voir « docker compose -f $home/compose.yml logs », puis au besoin : azuraportail.sh rollback"
  prune
  say "Portail en version $version. Pour revenir à la $previous : azuraportail.sh rollback"
}

undo_rollback() {
  if $swapped; then swap_database "$after" "$aside"; fi
  set_version "$newer"
  opened && warn "le portail reste en version $newer."
}

cmd_rollback() {
  local code=0
  need
  [ -f "$state_file" ] || die "aucune mise à jour à annuler."
  lock
  previous=$(setting VERSION "$state_file")
  aside=$(setting DATABASE "$state_file")
  newer=$(current_version)
  after=$(stamp)
  after=azuraportail_apres_${after,,}
  live_check
  fetch "$previous"
  PORTAL_VERSION=$previous portal schema-check 2>/dev/null || code=$?
  [ "$code" -le 1 ] || die "la version $previous ne sait pas lire la base."
  if [ "$code" -eq 0 ]; then
    confirm "Retour de $newer à $previous. La base ne change pas." OUI
    undo=undo_rollback
    compose stop api worker >/dev/null
  else
    has_database "$aside" || die "la copie $aside a disparu. Reste : restore $(setting BACKUP "$state_file")"
    confirm "Retour de $newer à $previous, avec la base d'avant la mise à jour. Ce qui a été fait depuis, passages du studio compris, sera mis de côté dans $after." REVENIR
    undo=undo_rollback
    compose stop api worker >/dev/null
    swap_database "$aside" "$after"
    swapped=true
    PORTAL_VERSION=$previous portal after-restore
  fi
  set_version "$previous"
  restore_compose "$home/compose.previous.yml"
  opened || die "la version $previous ne répond pas."
  undo=
  rm -f "$state_file"
  say "Portail revenu en version $previous."
  leftovers
}

# --- Clés -------------------------------------------------------------------

cmd_export_keys() {
  local secret
  [ -n "${1:-}" ] || { usage >&2; exit 2; }
  need
  [ ! -e "$1" ] || die "$1 existe déjà."
  [ -f "$key_file" ] || die "aucune clé : lancer d'abord une sauvegarde."
  secret=$(secret_of "$env_file")
  [ -n "$secret" ] || die "Portal__SecretKey absente de $env_file."
  { grep '^AGE-SECRET-KEY-' "$key_file"; printf 'Portal__SecretKey=%s\n' "$secret"; } | age -p -o "$1"
  say "À garder hors du serveur, avec la phrase secrète dans un autre endroit : $1"
}

cmd_import_keys() {
  [ -f "${1:-}" ] || die "fichier de clés introuvable."
  # Sur une machine neuve, les clés se posent avant l'installation : ni Docker ni portail ici.
  [ "$(id -u)" -eq 0 ] || die "à lancer en root."
  if ! command -v age >/dev/null || ! command -v age-keygen >/dev/null; then
    die "« age » est absent : apt-get install age"
  fi
  lock
  age -d "$1" >"$work/keys"
  grep '^AGE-SECRET-KEY-' "$work/keys" >"$work/key" || die "ce fichier ne vient pas d'export-keys."
  if [ -f "$key_file" ] && [ "$(age-keygen -y "$key_file")" != "$(age-keygen -y "$work/key")" ]; then
    die "$key_file contient déjà une autre clé. Le mettre de côté avant de recommencer."
  fi
  mkdir -p "$etc"
  install -m 600 "$work/key" "$key_file"
  if [ ! -f "$env_file" ]; then
    grep '^Portal__SecretKey=' "$work/keys" >"$work/secret"
    install -m 600 "$work/secret" "$secret_file"
  fi
  say "Clés en place. Suite : azuraportail.sh restore <fichier>"
}

cmd_alert() {
  case "${1:-}" in backup | verify) ;; *) usage >&2; exit 2 ;; esac
  need
  portal backup-alert "$1"
}

# --- Installation (INS-06) --------------------------------------------------

# Tout ce qui s'affiche pendant l'installation va aussi au journal. Aucun secret n'y passe :
# ils ne sont ni affichés, ni donnés en argument d'une commande.
open_log() {
  mkdir -p "$logs"
  log=$logs/install-$(stamp).log
  : >"$log"
  say "Journal : $log"
}
step() { say "== $*"; [ -z "$log" ] || printf '== %s\n' "$*" >>"$log"; }
# Une commande bavarde : sa sortie va au journal seulement.
quiet() {
  "$@" >>"${log:-/dev/null}" 2>&1 || die "échec de « $1 ${2:-} »."
}

# Essais automatiques seulement : ni paquets, ni systemd, ni pare-feu, ni contrôle de la machine.
skip_system() { [ "${AZP_TEST_SYSTEM:-}" = skip ]; }

# Lit NOM=valeur sans jamais exécuter le fichier.
load_config() { # <fichier> [noms acceptés]
  local line name allowed=${2:-$answers_names SMTP_PASSWORD}
  [ -f "$1" ] || die "$1 est introuvable."
  while IFS= read -r line || [ -n "$line" ]; do
    case "$line" in '' | '#'*) continue ;; esac
    name=${line%%=*}
    [[ "$line" == *=* && " $allowed " == *" $name "* ]] || die "$1 : ligne inconnue « ${name:0:40} »."
    printf -v "$name" '%s' "${line#*=}"
  done <"$1"
}

ask() { # <variable> <question> [défaut]
  local answer
  [ -z "${!1:-}" ] || return 0
  if [ -t 0 ] && ! $yes; then
    read -r -p "$2${3:+ [$3]} : " answer
  else
    answer=
  fi
  printf -v "$1" '%s' "${answer:-${3:-}}"
}

domain_ok() { [[ "$1" =~ ^([a-z0-9]([a-z0-9-]*[a-z0-9])?\.)+[a-z]{2,}$ ]]; }
email_ok() { [[ "$1" =~ ^[^@[:space:]]+@[^@[:space:]]+\.[^@[:space:]]+$ ]]; }

questions() {
  ask PORTAL_DOMAIN "Nom de domaine du portail (par exemple portail.mondomaine.fr)"
  ask RADIO_DOMAIN "Nom de domaine d'AzuraCast (par exemple radio.mondomaine.fr)"
  ask ACME_EMAIL "E-mail pour les certificats HTTPS"
  ask STATION_NAME "Nom de la station"
  ask ADMIN_EMAIL "E-mail du premier admin" "${ACME_EMAIL:-}"
  ask ADMIN_NAME "Nom du premier admin" "${ADMIN_EMAIL:-}"
  ask TIME_ZONE "Fuseau horaire de la station" Europe/Paris
  ask SMTP_HOST "Serveur SMTP (vide : à régler plus tard)"
  if [ -n "$SMTP_HOST" ]; then
    ask SMTP_PORT "Port SMTP" 587
    ask SMTP_SECURITY "Chiffrement SMTP (StartTls ou Tls)" StartTls
    ask SMTP_USER "Identifiant SMTP (vide : aucun)"
    ask SMTP_FROM "Adresse d'expéditeur" "$ADMIN_EMAIL"
    if [ -n "$SMTP_USER" ] && [ -z "${SMTP_PASSWORD:-}" ] && [ ! -f "$env_file" ] && [ -t 0 ] && ! $yes; then
      read -r -s -p "Mot de passe SMTP (saisie masquée) : " SMTP_PASSWORD
      echo
    fi
  fi

  local problems=()
  domain_ok "$PORTAL_DOMAIN" || problems+=("nom de domaine du portail absent ou invalide")
  domain_ok "$RADIO_DOMAIN" || problems+=("nom de domaine d'AzuraCast absent ou invalide")
  [ "$PORTAL_DOMAIN" != "$RADIO_DOMAIN" ] || problems+=("il faut deux noms de domaine différents")
  email_ok "$ACME_EMAIL" || problems+=("e-mail des certificats absent ou invalide")
  email_ok "$ADMIN_EMAIL" || problems+=("e-mail du premier admin absent ou invalide")
  [ -n "$STATION_NAME" ] || problems+=("nom de la station absent")
  report "${problems[@]}"
}

report() { # <problème...> : tous à la fois, puis arrêt
  [ $# -gt 0 ] || return 0
  printf 'Problème : %s\n' "$@" >&2
  die "rien n'a été modifié."
}

# Le port est-il pris par autre chose que ce que ce script a installé ?
port_taken() {
  [ -n "$(ss -Hltn "sport = :$1" 2>/dev/null)" ]
}

running() { [ "$(docker inspect -f '{{.State.Running}}' "$1" 2>/dev/null)" = true ]; }

check_machine() {
  local problems=() os arch memory free port
  [ "$(id -u)" -eq 0 ] || die "à lancer en root."
  if skip_system; then return 0; fi
  os=$(. /etc/os-release && echo "$ID $VERSION_ID")
  case "$os" in 'debian 12' | 'debian 13') ;; *) problems+=("système « $os » : Debian 12 ou 13 attendu") ;; esac
  arch=$(dpkg --print-architecture)
  case "$arch" in
    amd64) ;;
    arm64) warn "arm64 n'a pas été essayé." ;;
    *) problems+=("architecture $arch non prise en charge") ;;
  esac
  memory=$(($(sed -n 's/^MemTotal: *\([0-9]*\) kB/\1/p' /proc/meminfo) / 1024))
  [ "$memory" -ge 3700 ] || problems+=("mémoire : $memory Mo, 4 Go au minimum")
  [ "$memory" -ge 7400 ] || warn "mémoire : $memory Mo, 8 Go conseillés."
  free=$(($(free_bytes /var) / 1073741824))
  [ "$free" -ge 20 ] || problems+=("disque : $free Go libres dans /var, 20 Go au minimum")
  [ "$free" -ge 40 ] || warn "disque : $free Go libres, 40 Go conseillés, plus la musique et l'archive."
  [ "$(timedatectl show -p NTPSynchronized --value 2>/dev/null)" = yes ] ||
    warn "l'heure de la machine n'est pas synchronisée : activer systemd-timesyncd, la grille en dépend."
  for port in 80 443; do
    ! port_taken "$port" || running azuraportail-proxy-caddy-1 || { $existing && azuracast_holds "$port"; } ||
      problems+=("le port $port est déjà pris")
  done
  for port in "$radio_port" "$radio_https"; do
    ! port_taken "$port" || running azuracast || problems+=("le port $port est déjà pris")
  done
  ! port_taken "$portal_port" || running azuraportail-api-1 || problems+=("le port $portal_port est déjà pris")
  report "${problems[@]}"
}

check_domains() {
  local problems=() domain address mine
  if skip_system || [ -n "${AZP_TLS:-}" ]; then return 0; fi
  mine=$(ip -o addr show scope global | awk '{print $4}' | cut -d/ -f1)
  for domain in "$PORTAL_DOMAIN" "$RADIO_DOMAIN"; do
    address=$(getent ahosts "$domain" | awk '{print $1}' | sort -u)
    if [ -z "$address" ]; then
      problems+=("$domain n'existe pas dans le DNS : sans lui, pas de certificat HTTPS")
    elif ! grep -qxFf <(printf '%s\n' "$mine") <<<"$address"; then
      warn "$domain pointe vers ${address//$'\n'/, }, qui n'est pas une adresse de cette machine. Correct derrière une box ou une translation d'adresse, avec les ports 80 et 443 renvoyés ici."
    fi
  done
  report "${problems[@]}"
}

# AzuraCast publie-t-il ce port de la machine ?
azuracast_holds() { docker port azuracast 2>/dev/null | grep -q -- ":$1\$"; }

# Un AzuraCast que ce script n'a pas installé n'est jamais modifié d'office.
check_existing_azuracast() {
  if [ -f "$etc/azuracast.installed" ] || [ -f "$etc/azuracast.pending" ]; then
    existing=false # le nôtre
    return 0
  fi
  if [ -f "$etc/azuracast.existing" ]; then
    existing=true
  elif [ ! -f "$azuracast/docker-compose.yml" ] && ! docker inspect azuracast >/dev/null 2>&1; then
    ! $existing || die "aucun AzuraCast dans $azuracast : retirer --existing-azuracast."
    return 0
  elif ! $existing; then
    die "un AzuraCast est déjà présent : rien n'a été modifié. Pour lui ajouter le portail : --existing-azuracast."
  fi
  [ -f "$azuracast/docker-compose.yml" ] || die "$azuracast/docker-compose.yml est absent : installation d'AzuraCast non reconnue."
  running azuracast || die "le conteneur « azuracast » ne tourne pas : le démarrer avant."
  local override=$azuracast/docker-compose.override.yml
  if [ -f "$override" ] && ! grep -qF "$plugin_path" "$override"; then
    die "$override existe : le script ne le réécrit pas. Ajouter sous « services, web, volumes » la ligne
  - $home/plugin/azuraportail:$plugin_path:ro
puis relancer. Rien n'a été modifié."
  fi
}

# Les ports d'AzuraCast : ceux de l'installation, ou ceux qu'il a, sauf 80 et 443 que Caddy doit prendre.
plan_ports() {
  local http https
  if [ -f "$etc/proxy.env" ]; then
    http=$(setting AZURACAST_PORT "$etc/proxy.env")
    https=$(setting AZURACAST_HTTPS_PORT "$etc/proxy.env")
    radio_port=${http:-$radio_port}
    radio_https=${https:-$radio_https}
  elif $existing; then
    http=$(setting AZURACAST_HTTP_PORT "$azuracast/.env")
    https=$(setting AZURACAST_HTTPS_PORT "$azuracast/.env")
    radio_port=${http:-80}
    radio_https=${https:-443}
    if [ "$radio_port" = 80 ] || [ "$radio_port" = 443 ]; then radio_port=8080; fi
    if [ "$radio_https" = 80 ] || [ "$radio_https" = 443 ]; then radio_https=8443; fi
  fi
}

install_packages() {
  skip_system && return 0
  step "Paquets : Docker (dépôt officiel), age"
  export DEBIAN_FRONTEND=noninteractive
  quiet apt-get update
  quiet apt-get install -y --no-install-recommends ca-certificates curl gpg age iproute2 iptables openssl
  if ! command -v docker >/dev/null || ! docker compose version >/dev/null 2>&1; then
    local key=/etc/apt/keyrings/docker.asc found
    install -d -m 755 /etc/apt/keyrings
    quiet curl -fsSL --proto '=https' -o "$key" https://download.docker.com/linux/debian/gpg
    found=$(gpg --show-keys --with-colons "$key" 2>/dev/null | awk -F: '$1 == "fpr" { print $10; exit }')
    [ "$found" = "$docker_key" ] || { rm -f "$key"; die "la clé du dépôt Docker n'est pas celle attendue."; }
    chmod 644 "$key"
    printf 'deb [arch=%s signed-by=%s] https://download.docker.com/linux/debian %s stable\n' \
      "$(dpkg --print-architecture)" "$key" "$(. /etc/os-release && echo "$VERSION_CODENAME")" \
      >/etc/apt/sources.list.d/docker.list
    chmod 644 /etc/apt/sources.list.d/docker.list
    quiet apt-get update
    quiet apt-get install -y docker-ce docker-ce-cli containerd.io docker-compose-plugin
    quiet systemctl enable --now docker
  fi
}

# L'image du dépôt privé : déjà là, chargée d'un fichier, ou téléchargée avec un jeton de lecture.
get_image() {
  local image=${PORTAL_IMAGE:-ghcr.io/dockev03/azuraportail} user token
  step "Image du portail, version $version"
  if [ -n "$image_file" ]; then
    quiet docker load -i "$image_file"
  fi
  docker image inspect "$image:$version" >/dev/null 2>&1 && return 0
  [ -z "$image_file" ] || die "$image_file ne contient pas $image:$version."
  docker pull -q "$image:$version" >>"$log" 2>&1 && return 0
  { [ -t 0 ] && ! $yes; } ||
    die "image $image:$version inaccessible. Lancer « docker login ghcr.io » avec un jeton « read:packages », ou --image-file."
  say "L'image est privée : il faut un jeton GitHub limité à « read:packages »."
  read -r -p "Compte GitHub : " user
  read -r -s -p "Jeton (saisie masquée) : " token
  echo
  printf '%s' "$token" | docker login "${image%%/*}" -u "$user" --password-stdin >>"$log" 2>&1 ||
    die "connexion au registre refusée."
  token=
  quiet docker pull -q "$image:$version"
}

# Fichiers d'installation et plugin contenus dans l'image : la même version que le portail.
extract() { # <image> <dossier>
  local id
  id=$(docker create "$1") || die "image $1 illisible."
  mkdir -p "$2"
  if ! { docker cp "$id:/app/deploy" "$2/" && docker cp "$id:/app/plugin" "$2/"; } >/dev/null; then
    docker rm "$id" >/dev/null
    die "l'image $1 ne contient pas les fichiers d'installation."
  fi
  docker rm "$id" >/dev/null
}

install_units() { # <dossier deploy>
  skip_system && return 0
  install -m 644 "$1"/systemd/* "$units/"
  quiet systemctl daemon-reload
}

# Remplacé par renommage : le script en cours d'exécution n'est pas modifié sous ses pieds.
place() { # <source> <destination> <droits>
  cmp -s "$1" "$2" && return 0
  install -m "$3" "$1" "$2.new"
  mv "$2.new" "$2"
}

install_files() {
  local from=$work/image
  step "Fichiers dans $home"
  extract "${PORTAL_IMAGE:-ghcr.io/dockev03/azuraportail}:$version" "$from"
  install -d -m 755 "$home" "$home/plugin"
  place "$from/deploy/azuraportail.sh" "$home/azuraportail.sh" 755
  place "$from/deploy/compose.yml" "$home/compose.yml" 644
  place "$from/deploy/proxy.yml" "$home/proxy.yml" 644
  place "$from/deploy/Caddyfile" "$home/Caddyfile" 644
  install_plugin "$from/plugin"
  install_units "$from/deploy"
}

# Lu par les conteneurs d'AzuraCast, donc lisible par tous.
install_plugin() { # <dossier plugin de l'image>
  [ ! -d "$home/plugin/azuraportail" ] || return 0 # sa mise à jour redémarre AzuraCast : jamais ici
  cp -r "$1/azuraportail" "$home/plugin/"
  chmod -R u=rwX,go=rX "$home/plugin"
}

write_dotenv() {
  [ -f "$home/.env" ] && [ -n "$(current_version)" ] && return 0
  printf 'PORTAL_VERSION=%s\nPORTAL_PORT=%s\n' "$version" "$portal_port" >"$home/.env"
  chmod 644 "$home/.env"
}

# Secrets tirés au hasard, écrits une seule fois et jamais remplacés.
write_settings() {
  step "Réglages : $env_file"
  install -d -m 700 "$etc"
  local name password secret
  for name in $answers_names; do printf '%s=%s\n' "$name" "${!name:-}"; done >"$work/install.conf"
  install -m 600 "$work/install.conf" "$etc/install.conf"
  {
    printf 'PORTAL_DOMAIN=%s\nRADIO_DOMAIN=%s\nACME_EMAIL=%s\n' "$PORTAL_DOMAIN" "$RADIO_DOMAIN" "$ACME_EMAIL"
    printf 'PORTAL_PORT=%s\nAZURACAST_PORT=%s\nAZURACAST_HTTPS_PORT=%s\n' "$portal_port" "$radio_port" "$radio_https"
    printf 'AZP_TLS=%s\n' "${AZP_TLS:-}"
  } >"$work/proxy.env"
  place "$work/proxy.env" "$etc/proxy.env" 600
  [ ! -f "$env_file" ] || return 0

  password=$(head -c 32 /dev/urandom | sha256sum | cut -c1-48)
  secret=$(secret_of "$secret_file") # posé par import-keys sur une machine qui reprend des sauvegardes
  [ -n "$secret" ] || secret=$(head -c 32 /dev/urandom | base64)
  {
    printf 'POSTGRES_PASSWORD=%s\n' "$password"
    printf 'ConnectionStrings__Portal=Host=postgres;Username=azuraportail;Password=%s;Database=azuraportail\n' "$password"
    printf 'Portal__PublicUrl=https://%s\n' "$PORTAL_DOMAIN"
    printf 'Portal__SecretKey=%s\n' "$secret"
    printf 'Portal__TrustedProxies__0=%s\n' 172.31.250.1/32
    printf 'AzuraCast__BaseUrl=http://host.docker.internal:%s\n' "$radio_port"
    if [ -n "$SMTP_HOST" ]; then
      printf 'Smtp__Host=%s\nSmtp__Port=%s\nSmtp__Security=%s\nSmtp__From=%s\n' \
        "$SMTP_HOST" "$SMTP_PORT" "$SMTP_SECURITY" "$SMTP_FROM"
      [ -z "$SMTP_USER" ] || printf 'Smtp__User=%s\nSmtp__Password=%s\n' "$SMTP_USER" "${SMTP_PASSWORD:-}"
    fi
  } >"$work/env"
  install -m 600 "$work/env" "$env_file"
  [ -n "$SMTP_HOST" ] || warn "aucun SMTP : aucun e-mail ne partira. Ajouter les lignes Smtp__ dans $env_file."
}

# Installation officielle d'AzuraCast. Ses questions reçoivent la réponse par défaut.
install_azuracast() {
  if [ ! -f "$etc/azuracast.installed" ]; then
    step "AzuraCast, canal stable (plusieurs minutes)"
    : >"$etc/azuracast.pending" # une coupure reprend ici, sans prendre cet AzuraCast pour un autre
    install -d -m 755 "$azuracast"
    quiet curl -fsSL -o "$azuracast/docker.sh.new" "$docker_sh_url"
    mv "$azuracast/docker.sh.new" "$azuracast/docker.sh"
    chmod 755 "$azuracast/docker.sh"
    printf 'Empreinte de docker.sh : %s\n' "$(sha256sum <"$azuracast/docker.sh")" >>"$log"
    # Caddy occupe 80 et 443.
    if [ ! -f "$azuracast/.env" ]; then
      printf 'AZURACAST_VERSION=stable\nAZURACAST_HTTP_PORT=%s\nAZURACAST_HTTPS_PORT=8443\n' "$radio_port" \
        >"$azuracast/.env"
      chmod 644 "$azuracast/.env"
    fi
    # Ses fichiers gardent les droits habituels, pas ceux, fermés, de ce script.
    (cd "$azuracast" && umask 022 && ./docker.sh install < <(yes '')) >>"$log" 2>&1 ||
      die "l'installation d'AzuraCast a échoué. La relancer reprend où elle s'est arrêtée."
    mv "$etc/azuracast.pending" "$etc/azuracast.installed"
  fi
  connect_plugin
}

azuracast_compose() { (cd "$azuracast" && docker compose "$@"); }

write_override() { # échoue (1) si le plugin y est déjà
  local override=$azuracast/docker-compose.override.yml
  if [ -f "$override" ]; then
    grep -qF "$plugin_path" "$override" || die "$override existe sans le plugin : voir docs/INSTALLATION.md."
    return 1
  fi
  printf '# AzuraPortail : le plugin, en lecture seule.\nservices:\n  web:\n    volumes:\n      - %s:%s:ro\n' \
    "$home/plugin/azuraportail" "$plugin_path" >"$work/override"
  install -m 644 "$work/override" "$override"
}

wait_azuracast() { # <secondes>
  local end=$((SECONDS + $1))
  until docker exec azuracast azuracast_cli azuracast:settings:list >/dev/null 2>&1; do
    [ "$SECONDS" -lt "$end" ] || return 1
    sleep 5
  done
}

configure() { "$home/plugin/azuraportail/configure.sh" --behind-proxy "$@"; }

# Un fichier à part, qu'AzuraCast ne gère pas. Recréer son conteneur coupe l'antenne : seulement s'il manque.
connect_plugin() {
  if write_override; then
    step "Plugin AzuraCast"
    quiet azuracast_compose up -d
  elif ! running azuracast; then
    quiet azuracast_compose up -d
  fi
  [ ! -f "$etc/azuracast.configured" ] || return 0
  wait_azuracast 300 || { warn "AzuraCast ne répond pas encore : la commande « link » terminera."; return 0; }
  if configure --apply >>"$log" 2>&1; then
    : >"$etc/azuracast.configured"
  else
    warn "réglage d'AzuraCast incomplet (voir le journal) : la commande « link » terminera."
  fi
}

# --- AzuraCast déjà à l'antenne ---

# Sa propre sauvegarde (les médias ne sont pas touchés), et les fichiers que l'on change.
save_azuracast() {
  local dir inside
  dir=$backups/azuracast-avant-$(stamp)
  inside=/var/azuracast/backups/avant-azuraportail.zip
  step "Sauvegarde d'AzuraCast : $dir"
  install -d -m 700 "$dir"
  [ ! -f "$azuracast/.env" ] || cp -p "$azuracast/.env" "$dir/env"
  [ ! -f "$azuracast/docker-compose.override.yml" ] || cp -p "$azuracast/docker-compose.override.yml" "$dir/"
  quiet docker exec azuracast azuracast_cli azuracast:backup "$inside" --exclude-media
  quiet docker cp "azuracast:$inside" "$dir/azuracast.zip"
}

set_env_line() { # <fichier> <nom> <valeur>
  { grep -v "^$2=" "$1" || true; printf '%s=%s\n' "$2" "$3"; } >"$work/line"
  cat "$work/line" >"$1" # sur place : droits et propriétaire gardés
}

radio_answers() {
  local options=()
  [ -z "${AZP_TLS:-}" ] || options=(-k)
  for _ in $(seq 45); do
    curl -s "${options[@]}" -o /dev/null --noproxy '*' --max-time 5 \
      --resolve "$RADIO_DOMAIN:443:127.0.0.1" "https://$RADIO_DOMAIN/" && return 0
    sleep 2
  done
  return 1
}

undo_switch() {
  proxy down >>"$log" 2>&1
  if [ -f "$work/radio.env" ]; then cat "$work/radio.env" >"$azuracast/.env"; else rm -f "$azuracast/.env"; fi
  [ ! -f "$work/override.added" ] || rm -f "$azuracast/docker-compose.override.yml"
  azuracast_compose up -d >>"$log" 2>&1
  wait_azuracast 300 || warn "AzuraCast ne répond pas encore : vérifier à l'oreille et « docker compose -f $azuracast/docker-compose.yml logs »."
  warn "AzuraCast est remis sur ses ports d'avant."
}

# Le seul moment où l'antenne coupe : AzuraCast change de ports, reçoit le plugin, et Caddy prend sa place.
switch_azuracast() {
  save_azuracast
  step "AzuraCast : ports, plugin et Caddy (l'antenne coupe quelques instants)"
  [ ! -f "$azuracast/.env" ] || cp -p "$azuracast/.env" "$work/radio.env"
  export PROXY_ENV_FILE=$etc/proxy.env
  quiet proxy pull -q # avant la coupure
  undo=undo_switch
  [ -f "$azuracast/.env" ] || install -m 644 /dev/null "$azuracast/.env"
  set_env_line "$azuracast/.env" AZURACAST_HTTP_PORT "$radio_port"
  set_env_line "$azuracast/.env" AZURACAST_HTTPS_PORT "$radio_https"
  if write_override; then : >"$work/override.added"; fi
  quiet azuracast_compose up -d
  quiet proxy up -d
  wait_azuracast 300 || die "AzuraCast ne répond pas après le changement."
  radio_answers || die "https://$RADIO_DOMAIN ne répond pas : certificat ou DNS à vérifier."
  undo=
}

# Ce qui manque est montré avant d'être changé.
adjust_azuracast() {
  [ ! -f "$etc/azuracast.configured" ] || return 0
  step "Réglages d'AzuraCast"
  local missing=0 forced
  configure >"$work/missing" 2>&1 || missing=$?
  grep -v '^Relancer' "$work/missing" || true
  cat "$work/missing" >>"$log"
  # Derrière Caddy, AzuraCast est joint en HTTP : sa propre redirection forcée bouclerait.
  forced=$(docker exec azuracast azuracast_cli azuracast:settings:list 2>/dev/null |
    awk '$1 == "always_use_ssl" { print $2 }')
  case "$forced" in 1 | true) say "- always_use_ssl : à désactiver, Caddy force déjà HTTPS" ;; *) forced= ;; esac
  if [ "$missing" -ne 0 ] || [ -n "$forced" ]; then
    confirm "Appliquer à AzuraCast ? Garder les écoutes, c'est garder les adresses IP des auditeurs." OUI
    [ -z "$forced" ] || quiet docker exec azuracast azuracast_cli azuracast:settings:set always_use_ssl 0
    quiet configure --apply
  fi
  : >"$etc/azuracast.configured"
}

install_portal() {
  step "Portail : base, migrations, premier admin"
  quiet compose up -d --wait postgres
  quiet compose run --rm --no-deps -T api dotnet AzuraPortail.Api.dll migrate
  # Le lien est la seule ligne de la sortie standard : il ne va pas au journal.
  admin_link=$(portal create-admin "$ADMIN_EMAIL" --name "$ADMIN_NAME" --station-name "$STATION_NAME" \
    --time-zone "$TIME_ZONE" 2>>"$log") || die "création du premier admin refusée (voir le journal)."
  opened || die "le portail ne répond pas. « docker compose -f $home/compose.yml logs » dit pourquoi."
}

proxy() {
  docker compose --progress quiet -p azuraportail-proxy --project-directory "$home" -f "$home/proxy.yml" "$@"
}

install_proxy() {
  step "Caddy : HTTPS"
  export PROXY_ENV_FILE=$etc/proxy.env
  quiet proxy up -d
}

install_system() {
  skip_system && return 0
  step "Pare-feu et tâches planifiées"
  quiet systemctl enable --now azuraportail-firewall.service
  quiet systemctl enable --now azuraportail-backup.timer azuraportail-verify.timer
}

# 8080 et 8443 acceptent une adresse d'auditeur forgée : ils ne répondent qu'à la machine et aux conteneurs.
# SSH et les autres ports ne sont pas touchés, et aucun pare-feu n'est activé.
cmd_firewall() {
  local tables name inside chain
  [ "$(id -u)" -eq 0 ] || die "à lancer en root."
  plan_ports
  for tables in iptables ip6tables; do
    command -v "$tables" >/dev/null || die "« $tables » est absent."
    name=AZURAPORTAIL
    "$tables" -w -N $name 2>/dev/null || "$tables" -w -F $name
    for inside in lo docker+ br-+; do "$tables" -w -A $name -i "$inside" -j RETURN; done
    for chain in "tcp $radio_port" "tcp $radio_https" "udp $radio_https"; do
      "$tables" -w -A $name -p "${chain% *}" -m conntrack --ctorigdstport "${chain#* }" --ctdir ORIGINAL -j DROP
    done
    # DOCKER-USER : les ports publiés par Docker. INPUT : quand Docker les sert par son relais (IPv6).
    for chain in DOCKER-USER INPUT; do
      "$tables" -w -nL $chain >/dev/null 2>&1 || continue
      "$tables" -w -C $chain -j $name 2>/dev/null || "$tables" -w -I $chain -j $name
    done
  done
}

summary() {
  cat <<SUMMARY

Installation prévue :
  portail        https://$PORTAL_DOMAIN (version $version)
  AzuraCast      https://$RADIO_DOMAIN ($($existing && echo "déjà en place" || echo "canal stable"))
  station        $STATION_NAME, fuseau $TIME_ZONE
  premier admin  $ADMIN_NAME <$ADMIN_EMAIL>
  e-mails        ${SMTP_HOST:-à régler plus tard}

Seront modifiés : paquets Docker et age, $home, $etc, $azuracast, ports 80 et 443 (Caddy),
pare-feu ($radio_port et $radio_https fermés à l'extérieur), minuteurs de sauvegarde.
SUMMARY
  $existing || return 0
  cat <<SUMMARY

AzuraCast est déjà en place. Sa sauvegarde est faite d'abord, puis :
  - ses ports web passent à $radio_port et $radio_https, Caddy prenant 80 et 443 ;
  - le plugin est ajouté par docker-compose.override.yml ;
  - ses réglages manquants sont montrés, puis changés après un second accord.
Médias, playlists et stations ne sont pas touchés. L'ANTENNE COUPE pendant le changement.
SUMMARY
}

cmd_install() {
  local name
  [[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.]+)?$ ]] ||
    die "indiquer la version à installer : install --version X.Y.Z"
  [ -z "$image_file" ] || [ -f "$image_file" ] || die "$image_file est introuvable."
  for name in $answers_names SMTP_PASSWORD; do printf -v "$name" '%s' ""; done
  # Les réponses d'un premier passage sont reprises, celles de --config passent devant.
  [ ! -f "$etc/install.conf" ] || load_config "$etc/install.conf"
  if [ -n "$config" ]; then
    load_config "$config"
    [ -z "${SMTP_PASSWORD:-}" ] || [ "$(($(stat -c %a "$config") % 100))" -eq 0 ] ||
      warn "$config porte un mot de passe et d'autres comptes peuvent le lire : chmod 600."
  fi
  [ -z "$(current_version)" ] || [ "$(current_version)" = "$version" ] ||
    die "la version $(current_version) est déjà installée. Pour en changer : update --version $version"

  [ "$(id -u)" -eq 0 ] || die "à lancer en root."
  check_existing_azuracast
  plan_ports
  check_machine
  questions
  check_domains
  summary
  if $dry_run; then
    say "Essai à blanc : rien n'a été modifié."
    return 0
  fi
  if $existing && [ ! -f "$etc/azuracast.existing" ]; then
    confirm "Installer, avec une coupure de l'antenne ?" "COUPER L'ANTENNE"
  else
    confirm "Installer ?" OUI
  fi

  open_log
  install_packages
  lock
  check_existing_azuracast
  get_image
  install_files
  write_dotenv
  write_settings
  if $existing; then
    # Le portail d'abord, qui ne touche à rien ; la coupure d'AzuraCast ensuite, la plus courte possible.
    install_portal
    if running azuraportail-proxy-caddy-1 && grep -qsF "$plugin_path" "$azuracast/docker-compose.override.yml"; then
      install_proxy
    else
      switch_azuracast
    fi
    : >"$etc/azuracast.existing"
    adjust_azuracast
  else
    install_azuracast
    install_portal
    install_proxy
  fi
  install_system
  rm -f "$secret_file"

  say ""
  say "Installation terminée."
  if $existing; then
    say "1. Vérifier à l'oreille que la station diffuse, puis relier le portail : azuraportail.sh link"
  else
    say "1. Ouvrir https://$RADIO_DOMAIN : créer l'administrateur d'AzuraCast et la station, puis : azuraportail.sh link"
  fi
  if [ -n "$admin_link" ]; then
    say "2. Premier admin du portail (mot de passe, puis double authentification), lien valable 48 h :"
    printf '   %s\n' "$admin_link" # à l'écran seulement, jamais au journal
  else
    say "2. Le portail a déjà un admin : https://$PORTAL_DOMAIN"
  fi
  say "3. Sauvegarder, puis garder les clés hors du serveur : azuraportail.sh backup, puis export-keys."
}

# --- État, comptes, désinstallation -----------------------------------------

state() { # <libellé> <commande...>
  local label=$1
  shift
  if "$@" >/dev/null 2>&1; then
    printf '  %-28s en état\n' "$label"
  else
    printf '  %-28s EN DÉFAUT\n' "$label"
    faults=$((faults + 1))
  fi
}

certificate() { # <domaine>
  local end
  end=$(openssl s_client -connect 127.0.0.1:443 -servername "$1" </dev/null 2>/dev/null |
    openssl x509 -noout -enddate 2>/dev/null) || true
  if [ -n "$end" ]; then
    printf '  %-28s jusqu'\''au %s\n' "$1" "${end#notAfter=}"
  else
    printf '  %-28s AUCUN CERTIFICAT\n' "$1"
    faults=$((faults + 1))
  fi
}

cmd_status() {
  local api last domain
  faults=0
  need
  say "Portail $(current_version)"
  api=$(compose ps -q api 2>/dev/null)
  state "base" sql "SELECT 1"
  state "API" answers "${api:-absent}" /health
  state "tâches de fond" answers "${api:-absent}" /health/worker
  say "AzuraCast"
  state "conteneur" running azuracast
  state "réglages et plugin" "$home/plugin/azuraportail/configure.sh" --behind-proxy
  say "HTTPS"
  if [ -f "$etc/proxy.env" ]; then
    state "Caddy" running azuraportail-proxy-caddy-1
    for domain in "$(setting PORTAL_DOMAIN "$etc/proxy.env")" "$(setting RADIO_DOMAIN "$etc/proxy.env")"; do
      certificate "$domain"
    done
  fi
  say "Machine"
  printf '  %-28s %s Go\n' "disque libre" "$(($(free_bytes "$home") / 1073741824))"
  if ! skip_system; then
    state "pare-feu 8080 et 8443" iptables -w -C DOCKER-USER -j AZURAPORTAIL
    state "sauvegarde chaque nuit" systemctl is-active azuraportail-backup.timer
  fi
  last=$(list_backups 2>/dev/null | sed -n 1p)
  printf '  %-28s %s\n' "dernière sauvegarde" "${last:-AUCUNE}"
  [ "$faults" -eq 0 ] || die "$faults point(s) en défaut."
}

# Seulement pour un admin qui existe : avant le premier mot de passe, le portail en créerait un autre.
cmd_admin_link() {
  local email=${1:-} known link
  email_ok "$email" || { usage >&2; exit 2; }
  need
  known=$(compose exec -T postgres psql -X -q -At -v ON_ERROR_STOP=1 -v "email=${email,,}" \
    -U azuraportail -d "$database" <<'SQL'
SELECT count(*) FROM app_user u JOIN role_grant g ON g.user_id = u.id AND g.role = 'admin' AND g.deleted_at IS NULL
WHERE u.email = :'email' AND u.is_active AND u.deleted_at IS NULL;
SQL
  ) || die "la base ne répond pas."
  [ "$known" != 0 ] || die "$email n'est pas un admin actif du portail."
  link=$(portal create-admin "$email" --new-link) || die "lien refusé."
  [ -n "$link" ] || die "aucun lien produit."
  say "Lien à usage unique, valable 48 h :"
  printf '%s\n' "$link"
}

cmd_reset_otp() {
  local email=${1:-}
  email_ok "$email" || { usage >&2; exit 2; }
  need
  confirm "La double authentification de $email sera retirée et ses sessions fermées." OUI
  portal reset-otp "$email" || die "réinitialisation refusée."
}

# --- Liaison et plugin ------------------------------------------------------

undo_link() {
  cat "$work/env.before" >"$env_file"
  compose up -d --no-deps api worker >/dev/null
  warn "les réglages d'avant sont remis."
}

cmd_link() {
  local AZURACAST_STATION_ID='' AZURACAST_API_KEY='' missing=0
  need
  [ -z "$config" ] || load_config "$config" "AZURACAST_STATION_ID AZURACAST_API_KEY"
  ask AZURACAST_STATION_ID "Numéro de la station dans AzuraCast (visible dans l'adresse de sa page)" 1
  if [ -z "$AZURACAST_API_KEY" ]; then
    [ -t 0 ] || die "clé d'API absente : --config avec AZURACAST_API_KEY."
    say "Clé d'API d'un compte réservé au portail, limité à la station (droits : médias, suppression des médias,"
    say "rapports et « Manage Portail Playout »)."
    read -r -s -p "Clé d'API (saisie masquée) : " AZURACAST_API_KEY
    echo
  fi
  [[ "$AZURACAST_STATION_ID" =~ ^[1-9][0-9]*$ ]] || die "numéro de station invalide."
  [[ "$AZURACAST_API_KEY" =~ ^[^[:space:]]+$ ]] || die "clé d'API absente ou invalide."
  lock

  say "AzuraCast :"
  configure || missing=$?
  if [ "$missing" -ne 0 ]; then
    confirm "Appliquer ce qui manque à AzuraCast ?" OUI
    configure --apply || die "AzuraCast n'est pas prêt : voir ci-dessus."
    configure >/dev/null || die "AzuraCast n'est pas prêt."
  fi
  live_check

  cp "$env_file" "$work/env.before"
  undo=undo_link
  set_env_line "$env_file" AzuraCast__StationId "$AZURACAST_STATION_ID"
  # Par printf, commande interne : la clé ne paraît dans aucune liste de processus.
  set_env_line "$env_file" AzuraCast__ApiKey "$AZURACAST_API_KEY"
  AZURACAST_API_KEY=
  portal link-check ||
    die "liaison refusée. media : clé ou droit « médias » ; plugin : droit « Manage Portail Playout » ou plugin absent ; admin : la clé a trop de droits."
  opened || die "le portail ne répond pas avec ces réglages."
  undo=
  say "Portail relié à la station $AZURACAST_STATION_ID."
  say "Reste un essai à l'antenne, depuis le portail : envoyer un son, le placer dans 15 minutes, le valider,"
  say "puis vérifier qu'il passe et qu'il est marqué « Diffusée »."
}

# Contenu remplacé sur place : le dossier est monté dans AzuraCast, le renommer détacherait le montage.
copy_plugin() { # <dossier source>
  find "$home/plugin/azuraportail" -mindepth 1 -delete
  cp -r "$1/." "$home/plugin/azuraportail/"
  chmod -R u=rwX,go=rX "$home/plugin"
}

reload_plugin() {
  docker restart azuracast >/dev/null && wait_azuracast 300 && configure --apply &&
    docker exec azuracast azuracast_cli azuracast:radio:restart >/dev/null
}

undo_plugin() {
  copy_plugin "$work/plugin.before"
  reload_plugin >/dev/null && warn "ancien plugin remis."
}

plugin_differs() { # <dossier des plugins de l'image>
  [ -d "$home/plugin/azuraportail" ] && ! diff -rq "$1/azuraportail" "$home/plugin/azuraportail" >/dev/null 2>&1
}

cmd_plugin() {
  need
  lock
  extract "${PORTAL_IMAGE:-ghcr.io/dockev03/azuraportail}:$(current_version)" "$work/image"
  if ! plugin_differs "$work/image/plugin"; then
    say "Plugin déjà à la version du portail ($(current_version))."
    return 0
  fi
  running azuracast || die "le conteneur « azuracast » ne tourne pas."
  live_check
  confirm "AzuraCast redémarre, puis les stations : L'ANTENNE COUPE, H24 compris." "COUPER L'ANTENNE"
  cp -r "$home/plugin/azuraportail" "$work/plugin.before"
  undo=undo_plugin
  copy_plugin "$work/image/plugin/azuraportail"
  reload_plugin || die "AzuraCast ne prend pas le nouveau plugin."
  undo=
  say "Plugin mis à jour. Vérifier à l'oreille que la station diffuse."
}

# L'antenne d'abord : AzuraCast, son plugin, Caddy (le flux public y passe) et le pare-feu restent.
cmd_uninstall() {
  need
  lock
  live_check
  if $purge; then
    yes=false confirm "La base, les sons et l'archive d'antenne seront EFFACÉS pour de bon." "EFFACER LES DONNEES"
  else
    confirm "Le portail va être désinstallé, ses données gardées." OUI
  fi
  if ! skip_system; then
    systemctl disable --now azuraportail-backup.timer azuraportail-verify.timer >/dev/null 2>&1 || true
  fi
  if $purge; then
    compose down -v --remove-orphans
    rm -f -- "$env_file" "$etc/install.conf" "$state_file"
    say "Données effacées. Les sauvegardes restent dans $backups, avec leur clé $key_file."
  else
    compose down --remove-orphans
    say "Portail désinstallé. Base, sons, archive, réglages et sauvegardes sont gardés : « install » les reprend."
  fi
  say "Restent en place : AzuraCast et son plugin, Caddy et le pare-feu, pour ne pas couper l'antenne."
}

# --- Lancement --------------------------------------------------------------

arguments=()
while [ $# -gt 0 ]; do
  case "$1" in
    --yes) yes=true ;;
    --force) force=true ;;
    --new-secret-key) new_secret=true ;;
    --version) version=${2:-}; [ $# -lt 2 ] || shift ;;
    --config) config=${2:-}; [ $# -lt 2 ] || shift ;;
    --image-file) image_file=${2:-}; [ $# -lt 2 ] || shift ;;
    --dry-run) dry_run=true ;;
    --purge) purge=true ;;
    --existing-azuracast) existing=true ;;
    -h | --help) usage; exit 0 ;;
    -*) printf 'Option inconnue : %s\n' "$1" >&2; exit 2 ;;
    *) arguments+=("$1") ;;
  esac
  shift
done
[ "${#arguments[@]}" -le 2 ] || { usage >&2; exit 2; }
target=${arguments[1]:-}
case "${arguments[0]:-}" in
  backup) cmd_backup ;;
  verify) cmd_verify "$target" ;;
  restore) cmd_restore "$target" ;;
  update) cmd_update ;;
  rollback) cmd_rollback ;;
  export-keys) cmd_export_keys "$target" ;;
  import-keys) cmd_import_keys "$target" ;;
  alert) cmd_alert "$target" ;;
  install) cmd_install ;;
  link) cmd_link ;;
  plugin) cmd_plugin ;;
  status) cmd_status ;;
  admin-link) cmd_admin_link "$target" ;;
  reset-otp) cmd_reset_otp "$target" ;;
  uninstall) cmd_uninstall ;;
  firewall) cmd_firewall ;;
  *) usage >&2; exit 2 ;;
esac

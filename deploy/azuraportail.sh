#!/usr/bin/env bash
# Exploitation du portail : sauvegarde, restauration, mise à jour, retour arrière (INS-03, INS-04).
# Mode d'emploi : docs/INSTALLATION.md. L'installation elle-même arrive à l'étape 12e.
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

trial=azuraportail-essai-$$
reserve=$((2 * 1024 * 1024 * 1024)) # laissés libres : le disque est partagé avec AzuraCast
work=
undo=
yes=false
force=false
new_secret=false
version=

say() { printf '%s\n' "$*"; }
warn() { printf 'Attention : %s\n' "$*" >&2; }
die() { printf 'Erreur : %s\n' "$*" >&2; exit 1; }

usage() {
  cat <<'USAGE'
Usage : azuraportail.sh <commande> [options]
  backup                      sauvegarde chiffrée : base, sons, réglages
  verify [fichier]            essaie de restaurer une sauvegarde à part (la dernière par défaut)
  restore <fichier>           remet le portail dans l'état d'une sauvegarde
  update --version X.Y.Z      met à jour le portail, refusé pendant un direct
  rollback                    revient à la version d'avant la dernière mise à jour
  export-keys <fichier>       clés à garder hors du serveur, protégées par une phrase secrète
  import-keys <fichier>       les remet en place sur une machine neuve
  alert <backup|verify>       prévient les admins d'un échec (appelé par systemd)
Options : --yes (sans question), --force (malgré un direct, demande confirmation),
          --new-secret-key (restore : la clé Portal__SecretKey d'origine est perdue)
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
  compose exec -T postgres rm -f /tmp/portail.dump </dev/null
  compose exec -T postgres psql -X -q -At -F ' ' -v ON_ERROR_STOP=1 -U azuraportail -d "$database" >"$1/counts" <<'SQL'
BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;
SELECT pg_export_snapshot() AS snapshot \gset
\setenv SNAPSHOT :snapshot
\! pg_dump -U azuraportail -d azuraportail --snapshot="$SNAPSHOT" -Fc -f /tmp/portail.part && mv /tmp/portail.part /tmp/portail.dump
SELECT format('SELECT %L, count(*) FROM %I.%I', relname, nspname, relname)
FROM pg_class c JOIN pg_namespace n ON n.oid = relnamespace
WHERE relkind = 'r' AND nspname = 'public' ORDER BY relname \gexec
COMMIT;
SQL
  compose exec -T postgres cat /tmp/portail.dump </dev/null >"$1/db.dump" || die "l'export de la base a échoué."
  compose exec -T postgres rm -f /tmp/portail.dump </dev/null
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
  PORTAL_VERSION=$version portal schema-check || die "la version $version ne convient pas à cette base. Pour revenir en arrière : rollback."
  confirm "Mise à jour de $previous vers $version. Le portail s'arrête quelques minutes, l'antenne continue." OUI
  make_backup -avant-maj
  room_for "$(sql "SELECT pg_database_size('$database')")" "$backups"
  live_check # la sauvegarde a pu durer

  undo=undo_update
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
  if [ -n "$old_copy" ] && [ "$old_copy" != "$aside" ]; then
    sql "DROP DATABASE IF EXISTS $old_copy" postgres # remplacée par la nouvelle copie
  fi
  opened || die "la version $version est ouverte mais répond mal. Voir « docker compose -f $home/compose.yml logs », puis au besoin : azuraportail.sh rollback"
  prune
  say "Portail en version $version. Pour revenir à la $previous : azuraportail.sh rollback"
  say "Vérifier aussi la version du plugin AzuraCast (docs/INSTALLATION.md) : ce script n'y touche pas."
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
  need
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

# --- Lancement --------------------------------------------------------------

arguments=()
while [ $# -gt 0 ]; do
  case "$1" in
    --yes) yes=true ;;
    --force) force=true ;;
    --new-secret-key) new_secret=true ;;
    --version) version=${2:-}; [ $# -lt 2 ] || shift ;;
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
  *) usage >&2; exit 2 ;;
esac

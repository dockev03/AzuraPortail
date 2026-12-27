#!/usr/bin/env bash
# Prépare AzuraCast pour le portail : réglages des statistiques, migrations et routes du plugin.
#   ./configure.sh [--apply] [--behind-proxy] [conteneur]
# Sans --apply : dit ce qui manque et ne change rien (code 1 s'il manque quelque chose).
# --behind-proxy : AzuraCast est derrière un reverse proxy qui fixe X-Forwarded-For (docs/INSTALLATION.md).
# Relançable. À lancer après l'installation d'AzuraCast et à chaque mise à jour du plugin.
set -Eeuo pipefail

min_keep_days=60
apply=false
proxy=false
container=azuracast
for argument in "$@"; do
  case "$argument" in
    --apply) apply=true ;;
    --behind-proxy) proxy=true ;;
    -*) echo "Option inconnue : $argument" >&2; exit 2 ;;
    *) container="$argument" ;;
  esac
done

cli() { docker exec "$container" azuracast_cli "$@"; }
settings=$(cli azuracast:settings:list) || { echo "AzuraCast ne répond pas dans le conteneur « $container »." >&2; exit 2; }
value() { awk -v key="$1" '$1 == key { print $2 }' <<<"$settings"; }

missing=0
want() { # <réglage> <valeur voulue> <raison>
  echo "- $1 : « $(value "$1") », attendu « $2 » ($3)"
  if $apply; then
    cli azuracast:settings:set "$1" "$2" >/dev/null
    echo "  corrigé"
  else
    missing=1
  fi
}

# Vide : jamais réglé, AzuraCast applique « all ». On l'écrit quand même, pour ne pas dépendre de ce défaut.
[ "$(value analytics)" = all ] || want analytics all "sinon AzuraCast efface les écoutes chaque heure"

keep=$(value history_keep_days)
if ! [[ "$keep" =~ ^[0-9]+$ ]] || { [ "$keep" -ne 0 ] && [ "$keep" -lt "$min_keep_days" ]; }; then
  want history_keep_days "$min_keep_days" "un mois entier, plus le temps de rattraper une panne"
fi

if $proxy && [ "$(value ip_source)" != xff ]; then
  want ip_source xff "adresse des visiteurs de l'interface d'AzuraCast"
fi

if ! docker exec "$container" test -f /var/azuracast/www/plugins/azuraportail/events.php; then
  echo "- plugin absent de /var/azuracast/www/plugins/azuraportail"
  missing=1
elif $apply; then
  cli azuracast:setup:migrate >/dev/null
  # Les routes sont en cache : sans ce redémarrage, celles du plugin restent inconnues.
  docker exec "$container" sh -c 'rm -f /var/azuracast/www_tmp/app_routes.cache.php && supervisorctl restart php-fpm' >/dev/null
  echo "- plugin : migrations passées, routes rechargées"
fi

if [ "$missing" -ne 0 ]; then
  $apply || echo "Relancer avec --apply pour corriger les réglages."
  exit 1
fi
echo "AzuraCast est prêt pour le portail."

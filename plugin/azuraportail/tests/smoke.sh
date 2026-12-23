#!/usr/bin/env bash
# Contrôle sur une instance AzuraCast réelle : ./smoke.sh <url> <station_id> <clé API>
set -euo pipefail
base="${1:?url}"; station="${2:?station}"; key="${3:?clé}"
url="$base/api/station/$station/portail/health"

body=$(curl -fsS -H "X-API-Key: $key" -H 'Accept: application/json' "$url")
echo "$body" | python3 -c 'import json,sys; d=json.load(sys.stdin); assert set(d)=={"pluginVersion","azuracastVersion","planRevision","capabilities"}, d; assert isinstance(d["planRevision"],int)'
for h in "X-Foo: 1" "X-API-Key: faux:faux"; do
  code=$(curl -s -o /dev/null -w '%{http_code}' -H "$h" "$url")
  [ "$code" = 403 ] || { echo "attendu 403 pour [$h], reçu $code"; exit 1; }
done
plays=$(curl -fsS -H "X-API-Key: $key" -H 'Accept: application/json' "$base/api/station/$station/portail/plays?limit=2")
echo "$plays" | python3 -c 'import json,sys; d=json.load(sys.stdin); assert isinstance(d["cursor"],str) and len(d["plays"])<=2; [ (_ for _ in ()).throw(AssertionError(p)) for p in d["plays"] if p["endedAt"] is None or set(p)!={"historyId","planItemId","mediaPosition","mediaId","startedAt","endedAt","listeners","live"} ]'
code=$(curl -s -o /dev/null -w '%{http_code}' -H "X-API-Key: $key" "$base/api/station/$station/portail/plays?after=abc")
[ "$code" = 400 ] || { echo "attendu 400 pour un curseur invalide, reçu $code"; exit 1; }
echo "health et plays OK : $body"

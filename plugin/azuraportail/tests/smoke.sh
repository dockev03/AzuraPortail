#!/usr/bin/env bash
# Contrôle sur une instance AzuraCast réelle : ./smoke.sh <url> <station_id> <clé API> [--plan]
# --plan REMPLACE le plan de la station : instance d'essai seulement.
set -euo pipefail
base="${1:?url}"; station="${2:?station}"; key="${3:?clé}"
url="$base/api/station/$station/portail/health"

body=$(curl -fsS -H "X-API-Key: $key" -H 'Accept: application/json' "$url")
echo "$body" | python3 -c 'import json,sys; d=json.load(sys.stdin); assert set(d)=={"pluginVersion","azuracastVersion","planRevision","capabilities","autoCue","audience","shows"}, d; assert all(set(s)=={"itemId","state"} for s in d["shows"]); assert set(d["audience"])=={"level","keepDays"}, d; assert isinstance(d["autoCue"],bool); assert isinstance(d["planRevision"],int)'
for h in "X-Foo: 1" "X-API-Key: faux:faux"; do
  code=$(curl -s -o /dev/null -w '%{http_code}' -H "$h" "$url")
  [ "$code" = 403 ] || { echo "attendu 403 pour [$h], reçu $code"; exit 1; }
done
plays=$(curl -fsS -H "X-API-Key: $key" -H 'Accept: application/json' "$base/api/station/$station/portail/plays?limit=2")
echo "$plays" | python3 -c 'import json,sys; d=json.load(sys.stdin); assert isinstance(d["cursor"],str) and len(d["plays"])<=2; [ (_ for _ in ()).throw(AssertionError(p)) for p in d["plays"] if p["endedAt"] is None or set(p)!={"historyId","planItemId","mediaPosition","mediaId","startedAt","endedAt","listeners","live"} ]'
code=$(curl -s -o /dev/null -w '%{http_code}' -H "X-API-Key: $key" "$base/api/station/$station/portail/plays?after=abc")
[ "$code" = 400 ] || { echo "attendu 400 pour un curseur invalide, reçu $code"; exit 1; }
queue=$(curl -fsS -H "X-API-Key: $key" -H 'Accept: application/json' "$base/api/station/$station/portail/queue")
echo "$queue" | python3 -c 'import json,sys; d=json.load(sys.stdin); assert len(d["items"])<=10; assert all(set(i)=={"title","artist","expectedAt","durationSeconds","planItemId"} for i in d["items"]), d'
audience() { curl -s -w '\n%{http_code}' -X POST -H "X-API-Key: $key" -H 'Content-Type: application/json' "$base/api/station/$station/portail/audience" -d "$1"; }
out=$(audience "{\"windows\":[{\"from\":\"$(date -u -d '-1 day' +%FT%TZ)\",\"to\":\"$(date -u +%FT%TZ)\"}]}")
[ "${out##*$'\n'}" = 200 ] || { echo "audience : attendu 200, reçu : $out"; exit 1; }
echo "${out%$'\n'*}" | python3 -c 'import json,sys; d=json.load(sys.stdin); assert set(d)=={"keepDays","since","totals","bots","breakdown"}, d; assert all(set(l)=={"dimension","country","region","value","listeners","connections","seconds"} for l in d["breakdown"]), d'
out=$(audience '{"windows":[]}')
[ "${out##*$'\n'}" = 400 ] && [[ "$out" == *invalid_windows* ]] || { echo "audience : attendu 400 invalid_windows, reçu : $out"; exit 1; }
echo "health, plays, file et audience OK : $body"
[ "${4:-}" = "--plan" ] || exit 0

revision=$(echo "$body" | python3 -c 'import json,sys; print(json.load(sys.stdin)["planRevision"]+1)')
put() { # <statut attendu> <code attendu> <révision> <éléments>
  local out
  out=$(curl -s -w '\n%{http_code}' -X PUT -H "X-API-Key: $key" -H 'Content-Type: application/json' "$base/api/station/$station/portail/plan" \
    -d "{\"version\":1,\"revision\":$3,\"from\":\"2099-01-01T00:00:00Z\",\"to\":\"2099-01-02T00:00:00Z\",\"items\":[$4]}")
  [ "${out##*$'\n'}" = "$1" ] && [[ "$out" == *"$2"* ]] || { echo "attendu $1 $2, reçu : $out"; exit 1; }
}
item() { echo "{\"id\":\"0194f3c2-7b1e-7c4a-9d57-1f0f6f1b2a10\",\"kind\":\"ad_break\",\"dueAt\":\"2099-01-01T06:20:00Z\",\"windowEnd\":\"2099-01-01T06:35:00Z\",\"mode\":\"$1\",\"priority\":80,\"media\":[\"$2\"]}"; }
media=$(curl -fsS -H "X-API-Key: $key" "$base/api/station/$station/files" | python3 -c 'import json,sys; print(json.load(sys.stdin)[0]["unique_id"])')
put 422 unknown_media "$revision" "$(item soft inconnu)"
put 204 "" "$revision" "$(item soft "$media")"
put 204 "" "$revision" "$(item soft "$media")"
put 409 stale_revision "$revision" ""
one() { # <statut attendu> <code attendu> <méthode> <id> [corps]
  local out
  out=$(curl -s -w '\n%{http_code}' -X "$3" -H "X-API-Key: $key" -H 'Content-Type: application/json' "$base/api/station/$station/portail/plan/items/$4" -d "${5:-}")
  [ "${out##*$'\n'}" = "$1" ] && [[ "$out" == *"$2"* ]] || { echo "$3 : attendu $1 $2, reçu : $out"; exit 1; }
}
id=0194f3c2-7b1e-7c4a-9d57-1f0f6f1b2a10
one 204 "" PUT "$id" "$(item strict "$media")"
one 204 "" PUT "$id" "$(item strict "$media")"
one 422 unknown_media PUT "$id" "$(item strict inconnu)"
one 400 invalid_plan PUT "${id/0194/0195}" "$(item strict "$media")"
one 204 "" DELETE "$id"
one 404 not_found DELETE "$id"
put 204 "" "$((revision + 1))" ""
echo "plan OK, révision $((revision + 1))"

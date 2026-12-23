# Contrat : studio vers portail, version 1

HTTPS public, toujours à l'initiative du studio. Préfixe `/api/studio/v1`. En-tête `Authorization: Bearer <jeton d'appareil>`. Erreurs `ProblemDetails` avec `code`. Le fichier [`studio-v1.openapi.json`](studio-v1.openapi.json) fait foi ; ce document l'explique. Étape 02c : `pair` et `hello` sont servies, les autres routes sont marquées `planned` et répondent 404.

| Route | Appareil | Rythme | Rôle |
|---|---|---|---|
| `POST /pair` | tous | une fois | Échange un code contre un jeton (sans authentification, limité) |
| `GET /hello` | tous | au démarrage | Version, heure du serveur, nom de la station |
| `GET /plan?hours=48` | AntennaLive | 15 s, `ETag` | Écrans, chroniques, sons de secours |
| `GET /media/{id}` | AntennaLive | au besoin | Son, reprise par `Range` |
| `GET /rundowns/{date}` | AntennaLive | 60 s, `ETag` | Conducteurs du jour |
| `GET /inbox?after=` | AntennaLive | 5 s en direct, 30 s sinon | Alertes et messages modérés |
| `POST /inbox/{id}/seen` | AntennaLive | | Accusé « Vu » |
| `PUT /state` | AntennaLive | au changement, 15 s au plus | Direct, micro, titre, révision du plan appliquée |
| `PUT /plays/{eventId}` | AntennaLive | à la fin du son | Passage réel |
| `PUT /events/{eventId}` | AntennaLive | | Marqueur, incident, micro |
| `PUT /encoder/state` | encodeur | 15 s | État de l'encodeur |

## Association
1. Un admin ajoute l'appareil dans le portail (nom, type) et obtient un code `XXXX-XXXX`, à usage unique, valable 10 minutes.
2. L'appareil envoie `POST /pair` avec `{ "code": "…", "version": "…" }` (`version` facultative).
3. Réponse : `{ "token", "deviceId", "name", "kind" }`, `kind` valant `antenna_live` ou `encoder`. Le jeton n'est montré qu'une fois : l'appareil le garde chiffré.
4. `401 unauthenticated` plus tard : appareil révoqué, il faut l'associer à nouveau.

`GET /hello` renvoie `{ "version", "serverTime", "stationName" }`.

## `GET /plan`
```json
{
  "version": 1,
  "revision": 1842,
  "items": [
    {
      "id": "0194f3c2-7b1e-7c4a-9d57-1f0f6f1b2a10",
      "kind": "ad_break",
      "label": "Écran 7h20",
      "dueAt": "2027-01-11T06:20:00Z",
      "windowEnd": "2027-01-11T06:35:00Z",
      "mode": "soft",
      "locked": true,
      "intro": null,
      "media": [
        { "id": "0194f3c2-0001-7000-8000-000000000001", "role": "jingle", "title": "Ouverture pub", "durationMs": 4000, "sha256": "…" },
        { "id": "0194f3c2-0002-7000-8000-000000000002", "role": "spot", "title": "Boulangerie Martin, version A", "durationMs": 30000, "sha256": "…" }
      ]
    }
  ]
}
```
- `kind` comme dans le contrat du plugin, sans `clock`. `intro` : texte de lancement d'une chronique.
- Un son n'est utilisable qu'après contrôle du `sha256`.
- Un élément absent de la réponse n'est plus à jouer. Une lecture en cours va à son terme.

## `PUT /plays/{eventId}`
```json
{
  "startedAt": "2027-01-11T06:20:03.120Z",
  "endedAt": "2027-01-11T06:20:33.140Z",
  "planItemId": "0194f3c2-7b1e-7c4a-9d57-1f0f6f1b2a10",
  "mediaId": "0194f3c2-0002-7000-8000-000000000002",
  "title": null,
  "artist": null,
  "isrc": null,
  "source": "deck_a"
}
```
- Mêmes principes que `plays` d'OnAir-Desk : UUID créé par AntennaLive, renvoi sans risque. Même corps : 204. Corps différent : 409 `event_conflict`.
- Titre musical : `planItemId` et `mediaId` nuls, `title` et `artist` obligatoires.
- Passages gardés au studio jusqu'à l'accusé, 30 jours au moins. Une répétition hors antenne n'envoie rien.
- `startedAt` à plus de 5 min dans le futur : 422 `clock_skew`, et alerte de supervision.

## `PUT /state`
```json
{ "live": true, "micOpen": false, "planRevision": 1842, "missingMedia": 0,
  "nowPlaying": { "title": "Été Indien", "artist": "Joe Dassin", "startedAt": "2027-01-11T06:18:00Z" } }
```
`live` fait foi pendant 45 s. Au-delà, le portail se fie à AzuraCast.

## `PUT /encoder/state`
```json
{ "streaming": true, "silence": false, "clipping": false, "lufs": -16.2, "recording": true, "standby": false, "version": "2.0.0" }
```

## Évolution
Ajouter un champ facultatif : même version. Changer un sens ou retirer un champ : `/v2`, avec `/v1` maintenue pendant une version majeure. Un client ignore les champs qu'il ne connaît pas.

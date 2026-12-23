# Contrat : plugin AzuraCast `azuraportail`

Version 1. Le portail appelle le plugin, jamais l'inverse. Préfixe : `/api/station/{station_id}/portail`. Authentification `X-API-Key` d'AzuraCast, permission ajoutée par le plugin : `manage portail playout`.

| Route | Rôle |
|---|---|
| `GET /health` | Version du plugin et d'AzuraCast, révision du plan, capacités |
| `PUT /plan` | Remplace le plan de la fenêtre indiquée |
| `PUT /plan/items/{id}` | Ajoute ou remplace un élément (urgence) |
| `DELETE /plan/items/{id}` | Annule un élément non commencé |
| `GET /plays?after={cursor}&limit=500` | Passages réels, y compris non visibles |

## `PUT /plan`
```json
{
  "version": 1,
  "revision": 1842,
  "from": "2027-01-11T05:00:00Z",
  "to": "2027-01-13T05:00:00Z",
  "items": [
    {
      "id": "0194f3c2-7b1e-7c4a-9d57-1f0f6f1b2a10",
      "kind": "ad_break",
      "dueAt": "2027-01-11T06:20:00Z",
      "windowEnd": "2027-01-11T06:35:00Z",
      "mode": "soft",
      "priority": 80,
      "media": ["a1b2c3d4e5f6a7b8c9d0e1f2", "b2c3d4e5f6a7b8c9d0e1f2a3"]
    }
  ]
}
```
- `kind` : `ad_break`, `segment`, `fallback`, `clock`. `mode` : `soft`, `strict`.
- `media` : identifiants uniques AzuraCast (`unique_id`), dans l'ordre.
- Une révision plus ancienne ou égale avec un contenu différent : 409 `stale_revision`.
- Média inconnu : 422 `unknown_media` avec la liste. **Le plan entier est refusé**, l'ancien reste actif.
- Un élément déjà commencé n'est jamais modifié : 409 `item_started`.

## `GET /plays`
```json
{
  "cursor": "918233",
  "plays": [
    {
      "historyId": 918233,
      "planItemId": "0194f3c2-7b1e-7c4a-9d57-1f0f6f1b2a10",
      "mediaPosition": 1,
      "mediaId": "b2c3d4e5f6a7b8c9d0e1f2a3",
      "startedAt": "2027-01-11T06:21:14Z",
      "endedAt": "2027-01-11T06:21:44Z",
      "listeners": 37,
      "live": false
    }
  ]
}
```
`planItemId` est nul pour un titre choisi par l'AutoDJ. Un passage en cours a `endedAt` nul : il n'est livré qu'une fois terminé.

## Fonctionnement attendu
1. Écouteur `BuildQueue` de priorité supérieure à celui d'AzuraCast.
2. File normale : si l'heure de passage attendue atteint `dueAt` d'un élément souple non consommé, dans sa fenêtre, rendre tous ses médias en une fois.
3. File d'interruption (`isInterrupting()`) : même règle pour les éléments stricts.
4. Aucun élément dû : ne rien faire, AzuraCast continue normalement.
5. **Toute exception est interceptée et journalisée.** Le plugin ne peut pas empêcher l'AutoDJ de choisir un titre.
6. Tables propres au plugin, préfixe `portail_`, migrations par `BuildMigrationConfigurationArray`. Aucune table d'AzuraCast modifiée.

## ⚠️ À vérifier aux étapes 02a à 03b, sur une vraie instance
- Rattachement d'une ligne d'historique à l'élément du plan : l'historique ne garde pas l'identifiant de la file. Prévoir une table de correspondance (file, média, heure prévue) et un test avec deux passages proches du même son.
- Effet de la longueur de file de l'AutoDJ : la file est construite à l'avance, un élément tardif peut arriver après le choix des titres suivants. Mesurer le délai minimal réel.
- Élément mis en file mais non joué à cause d'un direct : remis à disposition ou perdu.
- Playlist technique exigée pour l'heure stricte (voir `INTEGRATIONS.md`).
- Fondu enchaîné entre les spots d'un même écran.

## Versions
Le plugin déclare les versions d'AzuraCast testées. Version inconnue : fonctionnement maintenu, avertissement en supervision. La CI teste la version stable et la version de développement.

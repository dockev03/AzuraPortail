# Contrat : plugin AzuraCast `azuraportail`

Version 1. Le portail appelle le plugin, jamais l'inverse. Préfixe : `/api/station/{station_id}/portail`. Authentification `X-API-Key` d'AzuraCast, permission ajoutée par le plugin : `manage portail playout`.

| Route | Rôle |
|---|---|
| `GET /health` | Version du plugin et d'AzuraCast, révision du plan, capacités |
| `PUT /plan` | Remplace le plan de la fenêtre indiquée |
| `PUT /plan/items/{id}` | Ajoute ou remplace un élément (urgence) |
| `DELETE /plan/items/{id}` | Annule un élément non commencé |
| `GET /plays?after={cursor}&limit=500` | Passages réels, y compris non visibles |

## Réponses et erreurs
- `GET /health` : `{ "pluginVersion": "1.0.0", "azuracastVersion": "0.24.3", "planRevision": 1842, "capabilities": ["plan", "plays"] }`.
- `PUT` et `DELETE` réussis : statut 2xx, corps ignoré.
- Refus : `{ "code": "unknown_media", "message": "...", "media": ["..."] }`. `code` est un texte stable, `media` ne sert qu'à `unknown_media`.

## `PUT /plan/items/{id}` et `DELETE`
Le corps du `PUT` est un élément de `items`, avec le même `id` que l'adresse. Ces deux routes ne changent pas la révision du plan. Annuler un élément inconnu : 404.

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
- Même révision et même contenu : succès sans effet.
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
`planItemId` et `mediaPosition` sont nuls pour un titre choisi par l'AutoDJ. `mediaPosition` commence à 0. `cursor` est celui à renvoyer dans `after` ; sans nouveau passage, il ne change pas. Un passage en cours a `endedAt` nul : il n'est livré qu'une fois terminé.

## Fonctionnement attendu
1. Écouteur `BuildQueue` de priorité supérieure à celui d'AzuraCast.
2. File normale : si l'heure de passage attendue atteint `dueAt` d'un élément souple non consommé, dans sa fenêtre, rendre tous ses médias en une fois.
3. File d'interruption (`isInterrupting()`) : même règle pour les éléments stricts.
4. Aucun élément dû : ne rien faire, AzuraCast continue normalement.
5. **Toute exception est interceptée et journalisée.** Le plugin ne peut pas empêcher l'AutoDJ de choisir un titre.
6. Tables propres au plugin, préfixe `portail_`, migrations par `BuildMigrationConfigurationArray`. Aucune table d'AzuraCast modifiée.

## Constats sur une vraie instance (0.24.3, étape 02a-1)
- Un plugin est un dossier de `plugins/` avec un `events.php` ; l'espace de noms `Plugin\` n'est pas chargé par AzuraCast, le plugin porte son chargeur.
- **Les routes sont mises en cache** (`app_routes.cache.php`, en production) : un gestionnaire de route doit être une **classe**, jamais une fonction anonyme, et la fonction de groupe ne doit pas être `static`. Vider ce cache et redémarrer `php-fpm` à l'installation et à la mise à jour du plugin.
- Il faut ajouter à la main `InjectSession`, `ApiAuth`, `Module\Api`, `GetStation`, `RequireStation` et `Permissions` sur le groupe de routes.
- Clé absente ou fausse : **403**, comme l'API native.
- Les migrations du plugin passent avec celles d'AzuraCast (`azuracast:setup:migrate`), dans la table `app_migrations`.

### Constats sur `plays` (0.24.3, étape 02a-2)
- Source : table `song_history`. Dates en UTC avec microsecondes (le contrat n'expose que les secondes). Média : `media_id` vers `station_media.unique_id` ; nul si le fichier a été supprimé.
- Les titres de playlist en mode jingle sont dans l'historique avec `is_visible = 0` : ils sont livrés.
- Un passage se referme quand le suivant commence : `endedAt` n'est pas `startedAt` plus la durée du son.
- **Ligne jamais refermée** : après un redémarrage de la station, une ligne est restée sans fin alors que d'autres ont suivi. Seule la dernière ligne de la station peut être « en cours » ; une ligne plus ancienne sans fin est écartée (jamais livrée, jamais devinée) et ne bloque pas le curseur.
- `listeners` : `unique_listeners`, à défaut `listeners_start`, à défaut nul. `live` : `streamer_id` non nul.
- `limit` : 500 par défaut et au plus ; `after` illisible : 400 `invalid_cursor`.
- `planItemId` et `mediaPosition` sont toujours nuls tant que `PUT /plan` n'existe pas (étape 03a).
- **Non vérifié** : un vrai direct (connexion DJ refusée par le client de test, voir `INTEGRATIONS.md`). La colonne `streamer_id` est supposée, de même que l'absence de passage relevé pendant un direct.

## ⚠️ À vérifier aux étapes 02a-2 à 03b, sur une vraie instance
- Rattachement d'une ligne d'historique à l'élément du plan : l'historique ne garde pas l'identifiant de la file. Prévoir une table de correspondance (file, média, heure prévue) et un test avec deux passages proches du même son.
- Effet de la longueur de file de l'AutoDJ : la file est construite à l'avance, un élément tardif peut arriver après le choix des titres suivants. Mesurer le délai minimal réel.
- Élément mis en file mais non joué à cause d'un direct : remis à disposition ou perdu.
- Playlist technique exigée pour l'heure stricte (voir `INTEGRATIONS.md`).
- Fondu enchaîné entre les spots d'un même écran.

## Versions
Le plugin déclare les versions d'AzuraCast testées. Version inconnue : fonctionnement maintenu, avertissement en supervision. La CI teste la version stable et la version de développement.

# API de facturation, version 1

Lecture des campagnes closes par un outil externe (PUB-10, ADR-50). Le portail dit **ce qui a été diffusé**, l'outil **ce qui est dû**. Aucun prix, aucune TVA, aucune facture.

## Authentification
`Authorization: Bearer azp_...`, clé créée par un admin (menu « Clés d'API ») et montrée une seule fois. Clé absente, fausse ou révoquée : `401`, code `unauthenticated`. HTTPS obligatoire.

## Routes
| Route | Réponse |
|---|---|
| `GET /api/billing/v1/closures` | liste des clôtures, de la plus ancienne à la plus récente |
| `GET /api/billing/v1/closures/{closureId}` | un bilan complet ; `404`, code `not_found`, s'il n'existe pas |

Une campagne non close n'apparaît nulle part. Il n'y a ni écriture, ni pagination, ni webhook.

### Liste
```json
[{ "closureId": "…", "closedAt": "2026-07-02T10:00:00+02:00", "campaignId": "…", "campaign": "Été",
   "campaignRef": null, "advertiser": "Fournil", "advertiserRef": "C042",
   "adjustments": 0, "airedAfterAdjustments": 1 }]
```

### Bilan
```json
{
  "closureId": "…",
  "closedAt": "2026-07-02T10:00:00+02:00",
  "closure": {
    "station": "…", "slogan": null, "timeZone": "Europe/Paris",
    "campaign": { "id": "…", "name": "Été", "externalRef": null, "startDate": "2026-06-01",
                  "endDate": "2026-06-30", "plannedAirings": 10, "isCancelled": false },
    "advertiser": { "id": "…", "name": "Fournil", "externalRef": "C042" },
    "airings": [{ "id": "…", "at": "2026-06-10T07:00:00+02:00", "endedAt": "2026-06-10T07:00:30+02:00",
                  "durationMs": 30000, "spot": "Pain chaud", "mode": "h24", "listeners": 11, "onStream": true }],
    "missedIds": [], "madeGoodIds": []
  },
  "adjustments": [],
  "airedAfterAdjustments": 1
}
```

- `closure` est figé : il ne change plus jamais, quel que soit ce qui arrive ensuite.
- `mode` : `h24`, `live`, ou `null` si le journal ne le dit plus. `at`, `endedAt`, `listeners` peuvent être `null` (non disponible).
- `listeners` : connectés au flux au moment du passage, **pas une audience mesurée**.
- `durationMs` : durée du spot. `onStream` : usage interne (extraits), à ignorer.
- `missedIds`, `madeGoodIds` : passages manqués et manqués puis rattrapés à la clôture.

## Ajustements
```json
{ "number": 1, "kind": "late_proof", "at": "2026-07-03T08:12:00+02:00", "airing": { "id": "…" }, "reason": null }
```
`late_proof` ajoute le passage, `withdrawal` le retire (avec `reason`). `airing` a la forme d'un passage de `closure.airings`. Les numéros se suivent et un ajustement ne change plus. Passages retenus : ceux du bilan, plus les ajouts, moins les retraits (`airedAfterAdjustments`).

## Règles pour l'outil
- Se repérer sur `closureId` : une facture par clôture, jamais deux.
- Relire la liste : un `adjustments` qui augmente demande une correction (avoir ou complément).
- `externalRef` de l'annonceur et de la campagne sont ceux **du jour de la clôture** : les saisir avant de clore.
- Des champs peuvent être ajoutés ; un retrait ou un changement de sens fera une version 2.

## Exemple
```bash
curl -H "Authorization: Bearer $CLE" https://portail.example/api/billing/v1/closures
```

## Export à la main
Sans clé, depuis le portail : CSV ou JSON sur la fiche d'une campagne close, ou pour toutes depuis la liste des campagnes. Le JSON reprend la forme ci-dessus. Le CSV a une ligne par passage, avec son état (retenu, ajouté, retiré).

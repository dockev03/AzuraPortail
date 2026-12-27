# Prompt : envoyer l'état de l'encodeur au portail (étape 11c)

À coller dans une session sur le dépôt `radio-encoder-recoder`, avec deux fichiers joints : `docs/api/studio-v1.openapi.json` et `docs/api/studio-v1.md`. Le portail sert ces routes depuis l'étape 11c.

---
Tu travailles sur `radio-encoder-recoder`. Lis `AGENTS.md` et applique sa méthode : proposition d'abord, puis attends mon accord. Fais en sorte que le service `RadioEncoder.Service` envoie son état au portail AzuraPortail toutes les 15 s (STU-08).

**Contrat.** L'OpenAPI joint fait foi (`POST /pair`, `GET /hello`, `PUT /encoder/state`). Signale toute incohérence au lieu de l'interpréter.

**Réglages**
- Section `Portal` : `Url` (vide : fonction éteinte, rien ne change) et `TokenFile`.
- HTTPS obligatoire. Aucun port ouvert : c'est l'encodeur qui appelle le portail.
- Association : l'admin crée dans le portail un appareil de type « Encodeur » et obtient un code `XXXX-XXXX` valable 10 min. L'assistant (`RadioEncoder.Setup`) demande l'adresse et le code, appelle `POST /pair` avec `{ "code", "version" }` et écrit le jeton dans un fichier secret, à côté des autres. Le jeton n'est jamais journalisé ni affiché.

**Envoi** : `PUT /api/studio/v1/encoder/state`, `Authorization: Bearer <jeton>`, toutes les 15 s, tous les champs obligatoires.

| Champ | Source |
|---|---|
| `streaming` | `EncoderStatus.Stream.State == StreamState.Live` |
| `silence` | alerte `AudioAlerts.Silence`, ou `MeterStatus.Receiving` à faux |
| `clipping` | `LeftClipping` ou `RightClipping` |
| `lufs` | LUFS court terme de l'antenne, `null` s'il n'est pas mesurable |
| `recording` | `LegalStatus.Recording` |
| `standby` | `StandbyOptions.Enabled` : ce PC est le secours |
| `version` | version du service, 50 caractères au plus |

- `lufs` hors de -100 à 20, ou non fini : envoyer `null`.
- Deux PC (principal et secours) : chacun est associé comme un appareil distinct et envoie son propre état.
- Portail injoignable : on abandonne cet envoi, aucune file, aucune rafale au retour. Seul le dernier état compte.
- `401` : jeton révoqué ou inconnu. Arrêter d'envoyer, le dire une fois sur le dashboard (« à associer de nouveau »).

**Contraintes**
- Le portail en panne ou lent ne doit jamais gêner la diffusion ni la capture : tâche à part, délai de 5 s, aucune exception ne sort de la tâche (même principe que `AlertWorker`).
- Aucun paquet NuGet sans accord.

**Critères d'acceptation**
- Encodeur en diffusion : le portail l'affiche « En diffusion » avec ses LUFS en moins de 30 s.
- Portail coupé pendant 10 min puis rétabli : la diffusion n'a pas bougé, l'envoi reprend seul.
- `Portal:Url` vide : aucun appel, aucun message.
- Tests avec un faux `HttpMessageHandler` : charge utile, 401, délai dépassé.
- README et assistant d'installation à jour.

**À la fin**, donne-moi : ce qui est fait, ce qui reste, et toute question sur le contrat à reporter côté portail.

# Prompt : écrans publicitaires pendant les directs dans AntennaLive (étape 07e)

À coller dans une session sur le dépôt AntennaLive, avec deux fichiers joints : `docs/api/studio-v1.openapi.json` et `docs/api/studio-v1.md`. Le portail sert ce contrat depuis l'étape 07e.

---
Tu travailles sur AntennaLive. Lis `AGENTS.md` et applique sa méthode : plan court d'abord, puis attends mon accord. La liaison AzuraPortail existe : plan, copies locales, passages, état, urgences. Les écrans pub du portail entrent déjà dans le conducteur. Il reste à garantir qu'un écran passe **soit** au studio, **soit** en H24, jamais les deux, même pendant une coupure Internet.

**Contrat.** Les fichiers joints remplacent la copie de `docs/api/`. L'OpenAPI fait foi. Nouveauté : `air` sur les éléments du plan, et la section « Écrans publicitaires en direct ». Vérifie d'abord ce que le code fait déjà, puis ne change que le nécessaire. Signale toute incohérence au lieu de l'interpréter.

**1. À qui est l'écran**
- `air: "studio"` : l'écran est au studio, il le passe. `air: "h24"` : AzuraCast le passera. Le montrer grisé « Diffusé en H24 », non lançable, même à la main.
- `air` nul ou absent sur un `ad_break` : non lançable. Sur une chronique ou un secours, `air` est toujours nul et rien ne change.
- La valeur qui compte est celle du dernier plan reçu, gardée sur disque : elle vaut pendant toute une coupure, redémarrage compris.
- Prise d'antenne : envoyer `PUT /state` avec `live: true`, puis relire le plan toutes les 5 s pendant 1 min, ensuite toutes les 15 s. Les écrans des 4 h à venir passent alors à `studio`.
- Antenne rendue : tous les écrans gardés redeviennent non lançables tout de suite, sans attendre le portail. À la prise suivante, il faut un plan reçu **après** l'accusé (204) du premier `live: true`.
- Un direct commencé sans Internet n'a donc aucun écran à passer : le dire à l'animateur.

**2. Écran entier et verrouillé**
- Départ entre `dueAt` et `windowEnd`, jamais avant `dueAt`, jamais après `windowEnd`, même à la main.
- Il part entier ou pas du tout : au moment du départ, chaque son a une copie contrôlée (`sha256`) et n'est pas périmé (`expiresAt`). Sinon, l'écran ne part pas et l'animateur voit pourquoi.
- Sons enchaînés dans l'ordre de `position`, à vitesse normale et en entier. Rien ne s'insère entre deux sons, aucun son ne se retire, ne se déplace ni ne se saute. L'écran se déplace en bloc dans le conducteur, dans sa fenêtre.
- L'arrêt d'urgence reste possible : l'antenne d'abord. Les sons coupés remontent avec la durée réellement entendue, les suivants ne remontent pas. L'écran ne repart pas une seconde fois.
- Un écran déjà lancé ne se relance jamais, redémarrage compris : l'écrire sur disque au départ.
- Sons copiés dès leur entrée au plan, 48 h à l'avance, sans attendre `air: "studio"`.

**3. Preuves**
- Un passage par son, jingles compris, avec `planItemId`, `mediaId` et `mediaPosition`. Le corps envoyé désigne ce qui a vraiment été joué, même si le plan a changé depuis.
- Rendu d'antenne ou fermeture : terminer ou arrêter l'écran en cours, envoyer ses passages, puis seulement `live: false`. S'il en reste, `pendingPlays` le dit. **Ne jamais envoyer `live: false` avec `pendingPlays: 0` si un écran a commencé sans que tous ses passages soient accusés** : le portail le rendrait au H24. Passage refusé par 400 ou 409 : règle existante, il ne compte pas dans `pendingPlays`.
- Au redémarrage après un arrêt brutal, reprendre les passages interrompus avant le premier état.

**Contraintes**
- Rien sur le thread audio. Portail injoignable : voyant, aucun effet sur l'antenne.
- Une répétition n'envoie ni passage, ni `live: true`, et ne consomme aucun écran.
- Aucun paquet NuGet sans accord. Textes en `.resx`.

**Critères d'acceptation**
- Internet coupé 2 h en plein direct : les écrans `studio` passent à leur heure, puis chaque passage remonte une seule fois, avec le même `eventId` et le même corps à chaque renvoi.
- Même essai avec l'application tuée et relancée pendant la coupure : aucun écran rejoué, aucun passage perdu ni doublé.
- Écran `h24` : impossible à lancer, à la main comme en Auto.
- Écran passé de `h24` à `studio` après la prise d'antenne : il part à son heure.
- Un seul son manquant, faux ou périmé : l'écran entier ne part pas, avec le motif.
- Antenne rendue puis reprise hors ligne : aucun écran ne part.
- Antenne rendue pendant un écran : les passages partent avant `live: false`.
- Faux portail (`FakePortal.cs`) complété : `air`, prise d'antenne, coupure.

**À la fin**, donne-moi : ce qui est fait, ce qui reste, et toute question sur le contrat à reporter côté portail.
---

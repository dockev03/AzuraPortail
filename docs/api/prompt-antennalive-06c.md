# Prompt : chroniques et conducteurs dans AntennaLive (étape 06c)

À coller dans une session sur le dépôt AntennaLive, avec deux fichiers joints : `docs/api/studio-v1.openapi.json` et `docs/api/studio-v1.md`. Le portail sert ces routes depuis l'étape 06c.

---
Tu travailles sur AntennaLive. Lis `AGENTS.md` et applique sa méthode : plan court d'abord, puis attends mon accord. La liaison AzuraPortail existe (POR-01 à POR-06, ADR-84 à ADR-86). Ajoute les chroniques et les conducteurs du portail. Si l'étape dépasse 3 fonctionnalités ou une session, propose un découpage (par exemple 29d chroniques, 29e conducteurs).

**Contrat.** Les fichiers joints remplacent la copie de `docs/api/`. L'OpenAPI fait foi. Nouveautés : `media[].expiresAt` dans le plan, `GET /rundowns/{date}`, et `GET /media/{id}` qui sert aussi les sons libres des conducteurs. Signale toute incohérence au lieu de l'interpréter.

**1. Chroniques dans la médiathèque**
- Lire aussi les éléments `segment` et `fallback` du plan (aujourd'hui ignorés par `PortalPlan.Parse`), avec `intro`. Sons copiés et contrôlés comme ceux des écrans.
- Les présenter dans la médiathèque, catégorie **Chroniques**, avec heure prévue, texte de lancement et validité (`expiresAt`). Un secours (`fallback`) est signalé comme tel.
- Élément disparu du plan (retiré, périmé, déjà passé en H24, fenêtre finie) : grisé et non lançable à la synchronisation suivante, sans jamais couper une lecture en cours. Plan injoignable : rien ne change.
- Un même `id` d'élément peut changer de son et de `kind` (secours remplacé par la chronique attendue) : suivre le dernier plan, sauf pendant la lecture.
- Passé `expiresAt`, le son n'est plus lançable, même portail injoignable.
- Pas de départ automatique : c'est l'animateur qui la place. Aucun départ après `windowEnd`, même à la main. En `strict`, signaler l'heure stricte.
- Une chronique lancée, d'où qu'elle vienne (médiathèque, conducteur, cart wall), garde son origine (`planItemId`, `mediaId`, `mediaPosition`) et remonte par `PUT /plays` pendant une prise d'antenne, comme un écran.
- Jouée en entier et à vitesse normale, comme tout son du plan.
- Les chroniques du plan comptent dans `missingMedia`.

**2. Conducteurs**
- `GET /rundowns/{date}` pour aujourd'hui et hier (émission commencée avant minuit), toutes les 60 s avec `If-None-Match`, dernier reçu gardé sur disque pour les coupures.
- **Chargement à la demande** de l'animateur : « Charger le conducteur du portail », avec le choix de l'émission. Jamais de chargement ni de remplacement automatique.
- Suivre un conducteur par son `id`, une ligne par son `id`, un écran par son `planItemId`. Changement au portail après le chargement : le signaler et proposer de recharger. Ne jamais écraser un travail fait au studio sans confirmation, et garder les lignes déjà jouées. Le rechargement s'annule (CON-24).
- Correspondance des lignes :
  - `sound` avec `planItemId` : son de la chronique, avec son origine ;
  - `sound` avec `sound` : son libre copié et contrôlé, sans origine, jamais envoyé en passage sauf s'il entre dans la règle existante des titres ;
  - `sound` sans les deux : ligne Note « son indisponible » avec le libellé ;
  - `mic` : ligne Micro avec sa durée ; `note` : ligne Note ;
  - `title` : ligne Note avec titre, artiste et durée, sans recherche automatique dans la médiathèque ;
  - `ad_break` : l'écran du plan à cette place (`planItemId`), sans doublon avec l'entrée automatique de l'ADR-85. Il garde son verrou et son heure fixe. Écran absent du plan : ligne Note.
- `fixedAt` : heure fixe Souple. `toCut` : marque « à couper » (CON-19). `orphan` : avertir que le créneau a changé.
- Une modification faite au studio ne remonte pas au portail.

**Contraintes**
- Rien sur le thread audio. Portail injoignable = voyant et dernier état gardé.
- Les copies servent tant que le plan gardé, un conducteur gardé ou un conducteur chargé les utilise ; jamais purgées pendant leur lecture.
- Aucune répétition n'envoie de passage.
- Aucun paquet NuGet sans accord. Textes en `.resx`.

**Critères d'acceptation**
- Chronique validée et programmée au portail : visible en médiathèque avec lancement et validité.
- Retirée au portail pendant sa lecture : elle va à son terme, puis se grise.
- Chronique jouée depuis la médiathèque, antenne prise : un seul passage, avec son origine.
- Internet coupé 2 h : chroniques et conducteur déjà copiés restent utilisables, sauf sons périmés.
- Conducteur rechargé après une modification au portail : rien de joué n'est perdu, aucun écran en double.
- Son libre dont l'empreinte est fausse : jamais jouable, signalé.
- Faux portail (`FakePortal.cs`) complété : `rundowns`, 304, son libre, élément retiré.

**À la fin**, donne-moi : ce qui est fait, ce qui reste, et toute question sur le contrat à reporter côté portail.
---

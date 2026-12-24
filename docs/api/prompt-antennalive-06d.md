# Prompt : urgences et marqueurs dans AntennaLive (étape 06d)

À coller dans une session sur le dépôt AntennaLive, avec deux fichiers joints : `docs/api/studio-v1.openapi.json` et `docs/api/studio-v1.md`. Le portail sert ces routes depuis l'étape 06d.

---
Tu travailles sur AntennaLive. Lis `AGENTS.md` et applique sa méthode : plan court d'abord, puis attends mon accord. La liaison AzuraPortail existe (POR-01 à POR-12, ADR-84 à ADR-88). Ajoute les changements de dernière minute et les marqueurs.

**Contrat.** Les fichiers joints remplacent la copie de `docs/api/`. L'OpenAPI fait foi. Nouveautés : `GET /inbox`, `POST /inbox/{id}/seen`, `PUT /events/{eventId}`, et le sens donné à `planRevision` et `missingMedia` de `PUT /state`. Le paramètre `after` de `/inbox`, qui n'a jamais été servi, est retiré. Signale toute incohérence au lieu de l'interpréter.

**1. Alertes de dernière minute**
- `GET /inbox` toutes les 5 s antenne prise, 30 s sinon, avec `If-None-Match`.
- Un message `plan_change` dont l'`id` est nouveau : alerte visible sans bloquer (bandeau), avec le libellé, l'heure prévue et la nature (ajouté, remplacé, retiré), et un bouton **Vu**. Aucune fenêtre modale, aucun son à l'antenne.
- Si `revision` dépasse la révision du plan connue, relire le plan tout de suite.
- **Vu** : `POST /inbox/{id}/seen`, sur action de l'animateur seulement, réessayé après une coupure, abandonné sur 404.
- `seenAt` non nul, ou `windowEnd` passée : l'alerte disparaît. Un redémarrage ne réaffiche pas un message déjà vu.
- Le message n'agit jamais sur le conducteur : seul le plan le fait, avec les règles existantes (ADR-85, ADR-87), sans couper une lecture.
- `type` inconnu : ignoré. `change` inconnu : alerte générique « modifié ».

**2. Révision appliquée**
- `PUT /state` n'annonce une `planRevision` qu'une fois ce plan réellement appliqué (conducteur et médiathèque à jour). Vérifie le code actuel : s'il annonce la révision dès la lecture, corrige.
- `missingMedia` reste le nombre de sons du plan sans copie valide (ou illisible), et doit être calculé sur cette même révision. En répétition, la révision n'avance pas.
- `keptItems` : les `planItemId` dont le studio garde l'ancienne version parce qu'ils ont commencé, dès le premier état qui annonce la nouvelle révision.

**3. Marqueurs**
- Un bouton **Marqueur** et un raccourci clavier configurable : un clic note l'instant, libellé facultatif saisi après, sans rien bloquer. L'instant est celui du clic, pas de la validation du libellé.
- Envoyé par `PUT /events/{eventId}` une fois le libellé validé ou abandonné, avec un UUID créé au clic. File sur disque comme les passages : survit à une coupure et à un redémarrage, renvoi identique, 400 et 409 gardés comme refusés.
- Seulement antenne prise, jamais en répétition. Portail non associé : bouton masqué.
- Réutilise la main courante (ANI-11) si elle convient, et dis-le.

**Contraintes**
- Rien sur le thread audio. Portail injoignable : voyant, dernier état gardé, aucun effet sur l'antenne.
- Aucun paquet NuGet sans accord. Textes en `.resx`.

**Critères d'acceptation**
- Chronique remplacée au portail 20 min avant son heure : alerte au studio en moins de 10 s en direct, portail « Studio : appliqué » seulement après copie du nouveau son.
- Vu pendant une coupure Internet : envoyé au retour.
- Marqueur posé hors ligne puis application relancée : envoyé une seule fois.
- Aucune alerte ni marqueur ne change une lecture en cours.
- Faux portail (`FakePortal.cs`) complété : `inbox`, 304, `seen`, `events`, 409.

**À la fin**, donne-moi : ce qui est fait, ce qui reste, et toute question sur le contrat à reporter côté portail.

# Prompt : liaison AntennaLive (étape 06b)

À coller dans une session sur le dépôt AntennaLive, avec deux fichiers joints : `docs/api/studio-v1.openapi.json` et `docs/api/studio-v1.md`. Le portail sert ces routes depuis l'étape 06b.

---
Tu travailles sur AntennaLive. Lis `AGENTS.md` et applique sa méthode : plan court d'abord, puis attends mon accord.

**Objectif.** Relier AntennaLive à AzuraPortail, hébergé à distance. AntennaLive est le client : HTTPS sortant, aucun port ouvert au studio.

**Contrat.** Le fichier OpenAPI joint fait foi, `studio-v1.md` l'explique. Signale toute incohérence au lieu de l'interpréter. Routes à utiliser ici : `pair`, `hello`, `plan`, `media`, `state`, `plays`. Celles marquées `x-status: planned` répondent 404 : ne les appelle pas.

**Périmètre**
1. Réglage **Outils → Intégrations → Portail** : adresse, code d'association, état, dernière synchronisation, dissociation. Le jeton n'est montré qu'une fois par le portail : le protéger par DPAPI, comme les autres. `401 unauthenticated` : appareil révoqué, demander une nouvelle association sans effacer les copies ni les passages en attente.
2. Plan : `GET /plan` toutes les 15 s avec `If-None-Match`. `304` : rien à faire. Le dernier plan reçu est gardé sur disque et sert pendant une coupure, redémarrage compris.
3. Sons : `GET /media/{id}` avec reprise par `Range`. Formats possibles : MP3, WAV, FLAC, AAC, Ogg (`Content-Type`). Un son n'est jouable qu'après contrôle du `sha256`. Écrire dans un fichier temporaire, contrôler, puis renommer. Un même `id` désigne toujours le même fichier : ne pas le télécharger deux fois. Une copie sert tant qu'un élément du plan gardé l'utilise ; la purger ensuite, jamais pendant sa lecture.
4. Écrans pub (`kind: ad_break`) proposés dans le conducteur à leur heure, groupés et verrouillés, avec les heures fixes existantes (CON-14, CON-18). `dueAt` : heure prévue. `windowEnd` : dernier instant pour commencer, quel que soit le mode. `mode` : `strict` = heure fixe Dure, `soft` = heure fixe Souple. Sons joués en entier et à vitesse normale : ni varispeed, ni master tempo, ni enchaînement calé, ni cues ajoutés, ni fondu qui écourte la fin. Le gain à la lecture est permis. `segment` et `fallback` arrivent à l'étape 06c : les ignorer sans erreur, comme tout `kind` ou champ inconnu.
5. Passages : `PUT /plays/{eventId}` à la fin de chaque son passé à l'antenne, écrans et musique.
   - `eventId` : UUID créé une seule fois, écrit dans la même transaction que `play_log`, comme OAD-10. Garder le corps exact : un renvoi avec un corps différent est refusé.
   - Son du plan : `planItemId`, `mediaId` et `mediaPosition` (le champ `position` du plan). Un même son peut être deux fois dans un écran : la position les distingue.
   - Titre musical : `title` et `artist`, sans ces trois champs. Artiste inconnu : chaîne vide. `isrc` si AntennaLive le connaît, 15 caractères au plus.
   - `startedAt` et `endedAt` : ce qui a vraiment été entendu, `endedAt` = `startedAt` + durée entendue, pauses non comptées. Un son coupé donne une fin plus tôt, jamais la durée prévue.
   - Réponses : `204`, accusé. `409 event_conflict` ou `400` : définitif, ne plus renvoyer, garder 30 jours et signaler clairement. `422 clock_skew` : garder, prévenir que l'heure du PC avance, réessayer plus tard. `401`, `429`, `5xx` ou réseau coupé : garder et réessayer avec une attente croissante.
   - Application tuée pendant un son : `eventId`, `startedAt` et le son sont écrits au départ, puis la position toutes les 5 s au plus, hors du thread audio. Au redémarrage, `endedAt` = dernière position écrite, jamais la durée prévue. Aucune position écrite : ne rien envoyer.
   - Nouvelle association après un `401` : renvoyer les passages en attente avec les mêmes `eventId` et les mêmes corps. Si l'adresse du portail a changé, demander confirmation d'abord.
   - Conservation : jusqu'à l'accusé, 30 jours au moins.
6. État : `PUT /state` au changement et toutes les 15 s, **même hors direct**.
   - `live` : vrai seulement si le studio est réellement à l'antenne.
   - `pendingPlays` : passages terminés qui seront encore renvoyés, sans ceux refusés par `400` ou `409`. Au redémarrage, reprendre les passages interrompus avant le premier état. **Ne jamais envoyer 0 s'il en reste** : le portail en déduit que son journal est complet et déclare manqué ce qui n'est pas prouvé.
   - `planRevision` : `revision` du plan appliqué. `missingMedia` : sons du plan sans copie valide.
   - En rendant l'antenne ou en fermant l'application, envoyer d'abord les passages, puis un dernier état avec `live: false`. Quelques secondes au plus, sans bloquer la fermeture.

**Contraintes**
- Connecteur distinct de celui d'OnAir-Desk, qui n'accepte que des adresses privées. Ne pas assouplir cette règle existante.
- HTTPS obligatoire. Certificat validé normalement, aucune option pour l'ignorer.
- Rien sur le thread audio. Portail injoignable = voyant et mode dégradé, aucun effet sur l'antenne.
- Un élément absent du plan n'est plus proposé. S'il est en cours de lecture, il va à son terme. Un plan injoignable n'est pas un plan vide.
- Une répétition (CON-26) n'envoie ni passage, ni `live: true`.
- Jeton et code d'association jamais écrits dans les journaux.
- Un seul AntennaLive associé et actif par station : le dernier état reçu l'emporte.
- Aucun paquet NuGet sans accord.

**Critères d'acceptation**
- Internet coupé 2 h : les écrans déjà copiés passent, puis les passages remontent une seule fois.
- Application tuée entre la fin d'un son et son envoi : le passage part au redémarrage, avec le même `eventId`.
- Son dont l'empreinte est fausse : jamais jouable, signalé, compté dans `missingMedia`.
- Élément retiré du plan pendant sa lecture : la lecture va à son terme.
- Écran avec le même jingle au début et à la fin : deux passages, positions différentes.
- Application tuée pendant un son : le passage part au redémarrage avec la dernière position écrite.
- Spot de 30 s mis en pause puis arrêté à 10 s : passage de 10 s, quelle que soit la durée de la pause.
- Varispeed réglé sur le lecteur : un son du plan part quand même à vitesse normale.
- Horloge du PC décalée, en avance comme en retard : avertissement à partir de 30 s, alerte forte à partir de 5 min ou sur `422 clock_skew`. Comparer `hello.serverTime` au milieu de l'aller-retour, au démarrage, toutes les heures et après un `422`. Ne jamais corriger les heures des passages.
- Il n'existe pas de simulateur du portail à installer : écris dans tes tests un faux portail d'après l'OpenAPI (304, `Range`, 401, 409, 422, coupure).

**À la fin**, donne-moi : ce qui est fait, ce qui reste, et toute question sur le contrat à reporter côté portail.
---

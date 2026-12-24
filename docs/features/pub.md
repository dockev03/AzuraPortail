# PUB : publicité

La facturation reste externe. Aucun prix, aucune TVA, aucune facture ici.

- **PUB-01** (Cx 3) **Annonceurs et campagnes** : période, nombre de passages, jours, tranches, priorité, `external_ref`. Avancement prévu / diffusé / manqué (diffusé et manqué à partir de 07d).
- **PUB-02** (Cx 2) **Spots** : plusieurs versions par campagne, rotation pondérée, validité, validation avant antenne, contrôle audio de CHR-06.
- **PUB-03** (Cx 3) **Écrans types** : heures dans la grille, durée maximale, tolérance, jingle d'ouverture et de fermeture **obligatoires**.
  - ✅ Un écran sans spot n'est pas diffusé, jingles compris (appliqué par le placement, 07c).
  - Écran : nom, jours, heure locale, départ souple ou strict, retard toléré, durée maximale **jingles compris**, deux jingles de station. Deux écrans actifs ne se chevauchent pas. Indépendant de la grille publiée.
  - Jingles : envoyés au portail (contrôle de CHR-06), gérés avec les écrans. Un jingle utilisé par un écran ne se supprime pas. L'envoi vers AzuraCast vient en 07d.
  - ✅ Avertissement dès la saisie d'une campagne si le nombre de passages ne tient pas dans les écrans disponibles (critère de PUB-01, qui demande les écrans).
  - Capacité : écrans encore utilisables d'ici la fin, un passage au plus par écran, selon les tranches, la règle du secteur et le spot le plus court (30 s supposées sans spot). Maximum théorique : la concurrence entre campagnes relève de 07c, et les passages déjà diffusés ne seront déduits qu'à partir de 07d.
- **PUB-04** (Cx 5) **Placement automatique** : voir l'algorithme plus bas.
- **PUB-05** (Cx 3) **Règles par secteur** : secteur obligatoire, plages interdites, mentions à confirmer. Règle « alcool » livrée d'office, à faire confirmer par la station : publicité **permise** de 0h à 17h, et de 0h à 7h le mercredi, donc interdite le reste du temps.
  - Un écran est permis si tout son passage possible (heure, retard toléré, durée maximale) évite les plages interdites, à l'heure réelle de la station.
  - L'admin peut modifier une règle avec un code récent ; toute modification est à confirmer de nouveau. Une règle non confirmée s'applique quand même.
  - Mention : valider un spot d'un secteur à mention demande de confirmer qu'elle y est. Si la mention ou le secteur change, les spots validés concernés repassent en attente.
  - ✅ Un écran souple proche de 17h est refusé si sa tolérance dépasse la limite. Vérification répétée juste avant l'antenne.
- **PUB-06** (Cx 4) **Diffusion en H24** par le plan de diffusion : l'écran part en un seul bloc.
- **PUB-07** (Cx 4) 🔗 **Diffusion en direct** : écran complet dans AntennaLive, verrouillé, sons copiés à l'avance.
  - ✅ Internet coupé 2 h au studio : les écrans passent, les preuves remontent ensuite, sans doublon.
- **PUB-08** (Cx 3) **Rattrapage** : spot manqué ou coupé replacé dans la période, même tranche si possible. Sinon, alerte au commercial.
  - Un passage compte s'il a duré 95 % du spot au moins (réglable).
- **PUB-09** (Cx 4) **Justificatif** : PDF et CSV par campagne avec date, heure, spot, H24 ou direct, auditeurs en ligne. Extrait audio de chaque passage choisi, tiré de l'archive.
  - ✅ Auditeurs présentés comme « connectés au moment du passage », jamais comme une audience mesurée. Donnée absente : « non disponible ».
- **PUB-10** (Cx 2) **Clôture et export** : bilan figé, corrections par ajustement, export CSV / JSON et API en lecture.
  - ✅ Deux lectures d'une campagne close donnent le même contenu et le même identifiant de clôture.

## Algorithme de placement
**Contraintes dures** : campagne et spot validés et en période ; tranche et secteur autorisés ; durée de l'écran ; deux concurrents jamais dans le même écran ; un même annonceur une fois par écran ; jamais deux fois le même son de suite.

**Préférences, dans l'ordre** : retard sur le rythme prévu ; priorité ; étalement dans la journée ; variété des versions ; position dans l'écran (tête et fin partagées).

**Déroulé** : traiter d'abord les campagnes les plus contraintes, noter chaque placement possible, prendre le meilleur, tenter des échanges pour les passages restants, puis expliquer ceux qui n'ont pas de place.

- Même entrée, même résultat (graine fixe) : testable et explicable.
- Un écran à moins de 30 min de son heure est gelé, sauf remplacement urgent (STU-05).
- Un placement fait à la main n'est jamais déplacé par l'automate.

## Notifications
Responsables d'antenne et admins actifs, sauf l'auteur de la saisie :
- campagne : à la création et au retour en brouillon, pas à chaque retouche ;
- spot : quand son son est prêt à écouter, au changement de version, et quand il repasse en attente.

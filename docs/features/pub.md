# PUB : publicité

La facturation reste externe. Aucun prix, aucune TVA, aucune facture ici.

- **PUB-01** (Cx 3) **Annonceurs et campagnes** : période, nombre de passages, jours, tranches, priorité, `external_ref`. Avancement prévu / diffusé / manqué (diffusé et manqué à partir de 07d).
- **PUB-02** (Cx 2) **Spots** : plusieurs versions par campagne, rotation pondérée, validité, validation avant antenne, contrôle audio de CHR-06.
- **PUB-03** (Cx 3) **Écrans types** : heures dans la grille, durée maximale, tolérance, jingle d'ouverture et de fermeture **obligatoires**.
  - ✅ Un écran sans spot n'est pas diffusé, jingles compris.
  - ✅ Avertissement dès la saisie d'une campagne si le nombre de passages ne tient pas dans les écrans disponibles (critère de PUB-01, qui demande les écrans).
- **PUB-04** (Cx 5) **Placement automatique** : voir l'algorithme plus bas.
- **PUB-05** (Cx 3) **Règles par secteur** : secteur obligatoire, plages interdites, mentions à confirmer. Règle « alcool » livrée d'office : 0h à 17h, et 0h à 7h le mercredi, à faire confirmer par la station.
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

# PUB : publicité

La facturation reste externe. Aucun prix, aucune TVA, aucune facture ici.

- **PUB-01** (Cx 3) **Annonceurs et campagnes** : période, nombre de passages, jours, tranches, priorité, `external_ref`. Avancement prévu / diffusé / manqué.
- **PUB-02** (Cx 2) **Spots** : plusieurs versions par campagne, rotation pondérée, validité, validation avant antenne, contrôle audio de CHR-06.
- **PUB-03** (Cx 3) **Écrans types** : heures dans la grille, durée maximale, tolérance, jingle d'ouverture et de fermeture **obligatoires**.
  - ✅ Un écran sans spot n'est pas diffusé, jingles compris.
  - Écran : nom, jours, heure locale, départ souple ou strict, retard toléré, durée maximale **jingles compris**, deux jingles de station. Deux écrans actifs ne se chevauchent pas. Indépendant de la grille publiée.
  - Jingles : envoyés au portail (contrôle de CHR-06), gérés avec les écrans. Un jingle utilisé par un écran ne se supprime pas.
  - ✅ Avertissement dès la saisie d'une campagne si le nombre de passages ne tient pas dans les écrans disponibles (critère de PUB-01, qui demande les écrans).
  - Capacité : écrans encore utilisables d'ici la fin, un passage au plus par écran, selon les tranches, la règle du secteur et le spot le plus court (30 s supposées sans spot). Maximum théorique : la concurrence entre campagnes relève de 07c. Les passages diffusés ou en attente de preuve s'y ajoutent, pas les manqués.
- **PUB-04** (Cx 5) **Placement automatique** : voir l'algorithme plus bas.
  - Livré (07c) : occurrences des 28 jours à venir, spots placés, passages sans place expliqués par motif, journée placée sur la page des écrans, bilan sur la campagne.
  - Livré (07c-2) : le responsable d'antenne ou l'admin place ou retire un spot dans un écran, depuis la journée placée (ADR-47).
  - Placé à la main : jamais déplacé. Il passe avant les spots automatiques, qui sont replacés ailleurs, et compte dans les passages commandés. S'il reste un manqué sans remplaçant, il le rattrape.
  - Mêmes règles dures qu'en automatique, à la saisie et à chaque calcul. Entre deux spots à la main, le premier saisi garde sa place. Un spot qui enfreint une règle est retiré et ne revient pas tout seul à la main.
  - Retiré à la main : l'automate ne remet plus la campagne dans cet écran ; seul un placement à la main l'y ramène.
  - Refusé sur un écran gelé, commencé, ou détenu par un studio muet. Un écran confié à un studio joignable reste modifiable au-delà de 30 min.
  - Écran type supprimé, désactivé ou retiré de ce jour : ses spots à la main et ses retraits disparaissent avec lui.
- **PUB-05** (Cx 3) **Règles par secteur** : secteur obligatoire, plages interdites, mentions à confirmer. Règle « alcool » livrée d'office, à faire confirmer par la station : publicité **permise** de 0h à 17h, et de 0h à 7h le mercredi, donc interdite le reste du temps.
  - Un écran est permis si tout son passage possible (heure, retard toléré, durée maximale) évite les plages interdites, à l'heure réelle de la station.
  - L'admin peut modifier une règle avec un code récent ; toute modification est à confirmer de nouveau. Une règle non confirmée s'applique quand même.
  - Mention : valider un spot d'un secteur à mention demande de confirmer qu'elle y est. Si la mention ou le secteur change, les spots validés concernés repassent en attente.
  - ✅ Un écran souple proche de 17h est refusé si sa tolérance dépasse la limite. Vérification répétée juste avant l'antenne.
- **PUB-06** (Cx 4) **Diffusion en H24** par le plan de diffusion : l'écran part en un seul bloc.
  - Livré (07d) : un élément du plan par écran, jingle, spots, jingle, publié 48 h à l'avance et corrigé tant qu'il n'a pas commencé. Campagne, spot, fichier et règle du secteur sont revérifiés à chaque passage (15 s), jusqu'au bout du retard toléré.
  - Un spot perd son droit de passer : l'écran est refait sans lui. Plus aucun spot, écran type supprimé : élément annulé. Déjà commencé : écran figé, et le portail garde ce qui passe vraiment.
  - États d'un spot : prévu, diffusé, manqué, retiré, retiré à la main. Un manqué ne compte plus comme placé : l'automate lui cherche une autre place. Une preuve tardive corrige, et retire le remplaçant s'il n'est pas gelé.
  - Écran jamais envoyé (AzuraCast en panne) : manqué 15 min après la fin de sa fenêtre.
  - Rattrapage (07d-2) : l'automate replace chaque manqué dans la période, d'abord dans la même tranche, au plus tôt, un par jour avant d'en mettre deux. Il s'ajoute au rythme normal sans passer devant les autres campagnes. Le manqué devient « rattrapé » quand son remplaçant est prouvé ; un remplaçant manqué est rejoué pour le même original.
  - Plus de place avant la fin de la campagne : une alerte, une seule par passage, à qui l'a saisie (parti : aux commerciaux, à défaut aux responsables).
  - Limites : pendant un direct, AzuraCast ne joue pas l'écran ; sans preuve du studio, il est manqué. Un spot déjà remis à Liquidsoap avant un direct passe après lui, parfois hors de sa plage autorisée : les responsables sont prévenus.
  - Livré (14d) : carte « Publicité » de l’accueil, `GET /api/campaigns/activity` (droit de lecture des campagnes) : semaine en cours à la station, par jour. Diffusé = prouvé ; prévu = à venir ou en attente de preuve ; manqué = manqué ou rattrapé (le remplaçant compte le jour où il passe) ; les retraits sont exclus.
- **PUB-07** (Cx 4) 🔗 **Diffusion en direct** : écran complet dans AntennaLive, verrouillé, sons copiés à l'avance.
  - ✅ Internet coupé 2 h au studio : les écrans passent, les preuves remontent ensuite, sans doublon.
  - Livré côté portail (07e) : un écran est au studio **ou** au H24 (ADR-46). Pendant un direct, les écrans des 4 h à venir sont confiés au studio, qui les garde même muet.
  - Aucun écran confié n'est jugé manqué, donc rattrapé, avant que le studio ait tout renvoyé, ou 24 h.
  - Studio muet : l'automate gèle les écrans confiés, au lieu des seules 30 prochaines minutes.
  - Reste : appliquer [le prompt AntennaLive](../api/prompt-antennalive-07e.md), puis l'essai de coupure sur le vrai studio.
  - Limites : un écran prévu dans les premières minutes d'un direct (deux ou trois titres) peut déjà être chez Liquidsoap, il passe alors après le direct. Un direct commencé sans Internet n'a aucun écran. Appareil révoqué pendant une coupure : ses écrans reviennent au H24, même si le studio les joue encore.
- **PUB-08** (Cx 3) **Rattrapage** : spot manqué ou coupé replacé dans la période, même tranche si possible. Sinon, alerte au commercial.
  - Un passage compte s'il a duré 95 % du spot au moins (réglable dans les réglages de la station, à 1 s près : AzuraCast arrondit à la seconde, ADR-44).
- **PUB-09** (Cx 4) **Justificatif** : PDF et CSV par campagne avec date, heure, spot, H24 ou direct, auditeurs en ligne. Extrait audio de chaque passage choisi, tiré de l'archive.
  - ✅ Auditeurs présentés comme « connectés au moment du passage », jamais comme une audience mesurée. Donnée absente : « non disponible ».
  - Livré (08b, ADR-49) : sur la fiche de la campagne, les passages prouvés, le PDF et le CSV, marqués « provisoire » tant que la campagne n'est pas terminée et jugée. Extrait d'un passage : le spot et 10 s de chaque côté.
  - Extraits : responsable d'antenne, admin, et le commercial qui a **créé** la campagne. PDF et CSV : tous ceux qui voient les campagnes.
  - Auditeurs : l'enregistreur de l'archive est retiré du compte. En H24 comme en direct, le portail prend son relevé des connectés (toutes les 30 s), à une minute au plus du passage, jamais le chiffre de l'historique d'AzuraCast (ADR-59). Sans relevé : auditeurs « non disponibles ». En direct sans direct vu par AzuraCast à ce moment (studio coupé d'Internet) : extrait « non disponible » aussi.
  - Pas de son (trou, ou archive purgée après la durée réglée) : « extrait non disponible ».
- **PUB-10** (Cx 2) **Clôture et export** : bilan figé, corrections par ajustement, export CSV / JSON et API en lecture.
  - ✅ Deux lectures d'une campagne close donnent le même contenu et le même identifiant de clôture.
  - Livré (08c, ADR-50) : clôture à la main par le responsable d'antenne ou l'admin, sur une campagne validée au moins une fois, terminée (ou annulée) et sans passage à juger. Définitive : la campagne passe à « close » et rien ne la modifie plus.
  - Le bilan est celui du justificatif (PUB-09), figé : noms, références, passages, H24 ou direct, connectés, manqués. La purge de l'archive n'en retire que les extraits.
  - Ajustements numérotés, ajoutés à côté du bilan : preuve tardive (automatique), retrait d'un passage avec motif (à la main). Aucun ajout à la main.
  - Export CSV et JSON, par campagne ou toutes, pour qui voit les campagnes. API en lecture : [contrat](../api/facturation-v1.md). Aucun webhook ni connecteur en V1.

## Algorithme de placement
**Contraintes dures** : campagne et spot validés et en période ; tranche et secteur autorisés ; durée de l'écran ; deux concurrents jamais dans le même écran ; un même annonceur une fois par écran, donc jamais deux fois le même son de suite dans un écran.

**Concurrents** : même secteur, sauf `other`, qui ne dit rien du métier (ADR-43). Deux vrais concurrents classés « autre » ne sont pas détectés.

**Préférences, dans l'ordre** : retard sur le rythme prévu ; priorité ; étalement dans la journée ; variété des versions ; position dans l'écran (tête et fin partagées).

**Déroulé** : traiter d'abord les campagnes les plus contraintes, noter chaque placement possible, prendre le meilleur, tenter des échanges pour les passages restants, puis expliquer ceux qui n'ont pas de place.

**Précisions (07c)** :
- **Ordre des campagnes**, un passage à la fois : contrainte (trois niveaux : la demande atteint ou dépasse les écrans possibles, en prend au moins la moitié, ou moins), puis retard en dixièmes de ce qui est faisable, puis priorité. La priorité ne départage donc que des campagnes aussi contraintes et aussi en retard ; elle ne donne pas de passe-droit.
- **Rythme** : une campagne plus longue que l'horizon y reçoit sa part, au prorata de ses écrans possibles et du poids de ses tranches. Chaque passage vise une heure dans sa part de période, puis prend l'écran libre le plus proche.
- **Versions** : rotation selon leur poids, aussi alternée que possible. Celle dont c'est le tour ne tient pas ou n'est pas valable : la suivante.
- **Tête et fin d'écran** : l'ordre tourne d'un écran à l'autre et d'un jour à l'autre.
- **Échanges** : un seul déplacement par passage, 5 000 essais au plus par calcul.
- **Motifs** : un par écran de la période. `used` (déjà dans l'écran), `full`, `competitor`, `advertiser`, `too_long`, `no_spot`, `sector`, `window`, `jingle`, `overlap`, `frozen`.
- **Changement d'heure** : deux écrans poussés au même instant par l'heure sautée ne passent pas tous les deux, le second est écarté (`overlap`).

- Même entrée, même résultat (aucun hasard, départage par identifiant) : testable et explicable. L'instant du calcul fait partie de l'entrée.
- Un écran à moins de 30 min de son heure est gelé, sauf remplacement urgent (STU-05) : rien n'y est ajouté, déplacé ni remplacé, même si l'écran type change. Seul un spot qui n'a plus le droit de passer en sort (campagne en pause, annulée ou en brouillon, spot refusé, règle du secteur), sans remplaçant.
- Un écran type passe une fois par date : le déplacer plus tard le jour même, après son passage, ne le fait pas repasser.
- Un placement fait à la main n'est jamais déplacé par l'automate, et les échanges ne le touchent pas.

## Notifications
Responsables d'antenne et admins actifs, sauf l'auteur de la saisie :
- campagne : à la création et au retour en brouillon, pas à chaque retouche ;
- spot : quand son son est prêt à écouter, au changement de version, et quand il repasse en attente.

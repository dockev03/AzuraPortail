# PAD : émissions enregistrées au studio

Une émission enregistrée hors antenne dans AntennaLive (ou montée ailleurs), en parties, diffusée en H24 sur un créneau « enregistré » de la grille. Différente de l'émission voice-trackée (VT-06 à VT-08), préparée dans le portail titre par titre sur un créneau « musique ». Contrat studio : [studio-v1.md](../api/studio-v1.md#émissions-enregistrées). Ajouté le 28/12/2026.

- **PAD-01** (Cx 4) **Dépôt d'une émission** : sur un créneau « enregistré » avec émission, parties ordonnées (limites et formats de CHR-01), liste des titres de chaque partie, coupures pub. Depuis le portail, avec envoi par morceaux. Remplaçable tant qu'elle n'est pas figée.
  - ✅ Une partie dont l'envoi est coupé reprend sans repartir de zéro.
- **PAD-02** (Cx 3) **Contrôle** : analyse et correction de CHR-06 sur chaque partie, durée comparée au créneau, alerte si le créneau approche sans émission prête. Pas de validation (QO-16, ADR-83).
  - Livré (18a, ADR-83) : dépôt et contrôle dans le portail, écran « Émissions enregistrées », créneaux d'hier à 13 jours. Gel 1 h avant le créneau. Alerte aux animateurs et chroniqueurs à H-24, aux responsables à H-3. Durée signalée si parties et écrans pub dépassent le créneau, ou en laissent plus de 10 % vide. Les écrans ne sont connus que 48 h à l'avance.
- **PAD-03** (Cx 4) **Réception depuis le studio** : routes pour AntennaLive, état en retour.
  - Livré (18c, ADR-85) : AntennaLive trouve le créneau, déclare l'émission et ses parties, envoie les fichiers par morceaux, lit l'état jusqu'à la preuve. Mêmes contrôles et même gel qu'un dépôt fait dans le portail.
    - Créneau déjà pris : refusé. Le studio peut remplacer l'émission en la nommant, sur choix de l'animateur.
    - Émission du studio modifiée dans le portail : le changement reste, jusqu'à une nouvelle version envoyée par le studio.
    - L'équipe de l'émission et les responsables sont prévenus à la première réception, ou au remplacement.
  - ✅ Un studio associé à nouveau reprend ses envois là où ils en étaient.
- **PAD-04** (Cx 4) **Diffusion en H24** : parties lues par la source dédiée de l'ADR-80, écrans pub du créneau entre les parties, preuve de chaque partie et de chaque écran.
  - ✅ Direct en cours : rien ne part, rien n'est rattrapé (comme VT-02).
  - ✅ Partie inutilisable ou plugin muet : l'AutoDJ prend le relais, jamais de blanc.
  - ✅ Écran sans coupure prévue : signalé avant la diffusion.
  - Livré (18b, ADR-84, plugin 0.12.0) : l'émission part dans les 48 h avec ses parties prêtes, dans l'ordre. Elle suit les changements jusqu'à 5 min avant l'heure ; les parties, elles, ne changent plus à partir de 1 h avant.
    - Écran ou chronique souple : à la coupure libre la plus proche de son heure, avant ou après, dans sa tolérance. Le début et la fin de l'émission sont toujours des coupures. Un écran strict suit la même règle. Une urgence ou une chronique stricte coupe toujours à l'heure.
    - Un écran n'est jamais avancé dans une plage interdite à l'un de ses secteurs, ni la veille de sa date. Il peut par contre sortir de quelques minutes de la tranche horaire de sa campagne.
    - Émission trop longue : la partie en cours finit, les suivantes ne passent pas. L'écran les nomme à l'avance.
    - Partie pas prête au gel : sautée et signalée, le reste passe.
    - Une notification au gel dit tout ce qui ne passera pas. Une autre part si l'émission n'est pas envoyée, est arrêtée par un direct ou est passée en partie.
    - Preuve par partie : « diffusé » seulement si AzuraCast l'a jouée en entier.
- **PAD-05** (Cx 3) **Titres au journal unique** : les titres d'une partie prouvée sont journalisés avec leur heure, pour les relevés.
  - Livré (18b, ADR-84) : titres marqués « déclaré », jamais « prouvé », et rangés à part du journal. Seulement ceux commencés dans ce qui est réellement passé, à l'heure prouvée de la partie. Ils comptent au relevé, au rapport d'émission, à la part francophone et aux écarts musicaux. Durée : celle de la bibliothèque si le titre y est reconnu (ISRC, puis artiste et titre), sinon celle mesurée par le studio (18c), sinon « inconnue ». Ils ne comptent pas dans le nombre de passages affiché sur la fiche d'un titre.

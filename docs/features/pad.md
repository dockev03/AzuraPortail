# PAD : émissions enregistrées au studio

Une émission enregistrée hors antenne dans AntennaLive (ou montée ailleurs), en parties, diffusée en H24 sur un créneau « enregistré » de la grille. Différente de l'émission voice-trackée (VT-06 à VT-08), préparée dans le portail titre par titre sur un créneau « musique ». Contrat studio proposé : [proposition-studio-enregistrements.md](../api/proposition-studio-enregistrements.md). Ajouté le 28/12/2026.

- **PAD-01** (Cx 4) **Dépôt d'une émission** : sur un créneau « enregistré » avec émission, parties ordonnées (limites et formats de CHR-01), liste des titres de chaque partie, coupures pub. Depuis le portail, avec envoi par morceaux. Remplaçable tant qu'elle n'est pas figée.
  - ✅ Une partie dont l'envoi est coupé reprend sans repartir de zéro.
- **PAD-02** (Cx 3) **Contrôle** : analyse et correction de CHR-06 sur chaque partie, durée comparée au créneau, alerte si le créneau approche sans émission prête. Pas de validation (QO-16, ADR-83).
  - Livré (18a, ADR-83) : dépôt et contrôle dans le portail, écran « Émissions enregistrées », créneaux d'hier à 13 jours. Gel 1 h avant le créneau. Alerte aux animateurs et chroniqueurs à H-24, aux responsables à H-3. Durée signalée si parties et écrans pub dépassent le créneau, ou en laissent plus de 10 % vide. Les écrans ne sont connus que 48 h à l'avance. Rien n'est diffusé avant 18b.
- **PAD-03** (Cx 4) **Réception depuis le studio** : routes pour AntennaLive, état en retour.
- **PAD-04** (Cx 4) **Diffusion en H24** : parties lues par la source dédiée de l'ADR-80, écrans pub du créneau entre les parties, preuve de chaque partie et de chaque écran.
  - ✅ Direct en cours : rien ne part, rien n'est rattrapé (comme VT-02).
  - ✅ Partie inutilisable ou plugin muet : l'AutoDJ prend le relais, jamais de blanc.
  - ✅ Écran sans coupure prévue : signalé avant la diffusion.
- **PAD-05** (Cx 3) **Titres au journal unique** : les titres d'une partie prouvée sont journalisés avec leur heure, pour les relevés. Dépend de QO-15.

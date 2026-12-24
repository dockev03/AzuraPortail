# STU : liaison studio et journal unique

- **STU-01** (Cx 3) **Association des appareils** : code à usage unique, jeton par appareil, révocation, dernière activité.
- **STU-02** (choix C, Cx 4) **Journal unique** : tous les passages H24 et direct au même format. Base des justificatifs, statistiques, relevés et écarts musicaux.
  - ✅ Un passage renvoyé dix fois n'est compté qu'une fois.
  - ✅ Trou de collecte détecté et comblé depuis le dernier curseur ; ce qui manque est signalé.
  - Livré (02b) : collecte H24 toutes les 30 s (tâche `plays.collect`), curseur et passages écrits dans une même transaction. Source muette depuis 5 min : trou ouvert, comblé au retour. Curseur refusé (`invalid_cursor`) : trou `lost`, notification aux admins et responsables d'antenne, relecture depuis le début sans doublon.
  - Livré (06b) : `PUT /plays/{eventId}` du studio (origine `studio`), un renvoi ne compte qu'une fois.
- **STU-03** (Cx 4) 🔗 **Synchronisation avec AntennaLive** : 48 h de plan, sons vérifiés par empreinte, conducteurs.
  - ✅ Internet coupé 2 h pendant un direct : aucun faux manqué, passages comptés une fois au retour.
  - Livré (06b), côté portail : plan, sons, passages, état du direct (ADR-37). Côté AntennaLive : [prompt](../api/prompt-antennalive-06b.md) à dérouler dans son dépôt.
  - Reste : conducteurs (06c).
- **STU-04** (choix A, Cx 3) 🔗 **Chroniques validées dans AntennaLive** : disponibles dans la médiathèque, catégorie Chroniques, avec lancement et dates de validité.
  - ✅ Retirée au portail : grisée au studio à la synchronisation suivante, sans couper une lecture en cours.
- **STU-05** (choix B, Cx 3) 🔗 **Remplacement de dernière minute** : spot ou chronique, avec alerte au studio et accusé « Vu ».
  - ✅ Le portail affiche « appliqué » seulement après confirmation d'AntennaLive ou du plugin. Trop tard : il le dit.
- **STU-06** (choix F, Cx 2) 🔗 **Marqueurs en direct** : un bouton dans AntennaLive, libellé facultatif, visibles sur l'archive.
- **STU-07** (choix E, Cx 3) **Supervision** : portail, base, plugin, AzuraCast, AntennaLive, encodeur, espace disque. Alerte e-mail après un délai, puis au retour à la normale.
  - ✅ Studio éteint hors émission : « hors ligne », sans alerte. Pendant un direct prévu : alerte.
- **STU-08** (choix E, Cx 2) 🔗 **État de l'encodeur** : diffusion, niveaux, blanc, enregistrement, PC de secours.

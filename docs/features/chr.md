# CHR : chroniques et infos

Une **chronique** (flash info, météo, info littéraire ou diététique...) est une émission courte : une fiche avec image, animateurs et chroniqueurs, active ou non (ADR-28). Une fiche inactive ne reçoit plus de sons.

- **CHR-01** (N° 7, Cx 3) **Dépôt avec pré-écoute** : MP3, WAV, FLAC, AAC, OGG. Glisser-déposer, envoi par morceaux avec reprise, forme d'onde, utilisable au téléphone.
  - ✅ Connexion coupée à 60 % : l'envoi reprend sans repartir de zéro.
  - ✅ Un fichier renommé en `.mp3` qui n'est pas de l'audio est refusé avec un message clair.
- **CHR-02** (N° 8, Cx 4) **Placement** : date et heure libres, ou rendez-vous récurrent de l'émission. Mode souple par défaut ; le mode strict demande le droit d'un responsable d'antenne.
  - ✅ Conflit avec un écran pub ou une autre chronique signalé avant l'enregistrement, avec les heures libres proches.
  - ✅ Changements d'heure testés (voir `DATA.md`).
- **CHR-03** (N° 9, Cx 3) **Validation directe ou par un responsable** : réglage par émission, exception par personne. Refus avec motif obligatoire. Un responsable peut retirer un son déjà validé.
  - ✅ Remplacer le son après validation annule la validation, sauf en mode direct.
  - ✅ Personne ne valide son propre son en mode « responsable », admin excepté, et c'est journalisé.
- **CHR-04** (N° 10, Cx 2) **Expiration** : fin de validité par son, durée par défaut par émission. Un son périmé ne part ni en H24 ni au studio.
  - La validité est portée par le son (ADR-33). Un son de secours hérite de la validité de sa fiche : lui retirer sa date de fin s’il doit rester.
- **CHR-05** (N° 11, Cx 3) **Créneau vide et son de secours** : alerte à H-1 (réglable) à l'auteur puis au responsable. Son de secours par rendez-vous, sinon la musique continue.
  - ✅ Un son déposé après l'alerte et avant l'heure remplace le secours, si la copie est confirmée côté diffusion.
  - « Confirmée » : le fichier est reçu par AzuraCast (ADR-33).
- **CHR-06** (N° 12, Cx 4) **Contrôle et correction audio** : volume, crête, blancs au début et à la fin, saturation, canal muet, durée attendue. Correction du volume et des blancs proposée d'office.
  - ✅ Avant / après écoutable. Original toujours récupérable.
  - Correction retenue d'office (ADR-31). Durée attendue facultative sur la fiche : un écart de plus de 10 % est signalé, jamais refusé.
- **CHR-07** (N° 13, Cx 3) **Enregistrement dans le navigateur** : choix du micro, vumètre, pause, reprise après un appel. Copie locale jusqu'à l'envoi confirmé.
  - ✅ Onglet fermé par erreur : la prise est proposée à la réouverture.
  - ⚠️ Formats différents selon Safari, Chrome et Firefox : conversion côté serveur.
  - Prise en WebM, Ogg ou MP4, convertie en FLAC par le serveur ; 2 h 55 au plus (ADR-51). Vérifiée dans Chromium seulement : à essayer sur iPhone, Android et Firefox.
- **CHR-08** (N° 14, Cx 4) **Découpe simple** : début, fin, coupes internes, fondus, annuler / rétablir. Non destructif, rendu par le serveur.
  - ✅ Un son validé, envoyé ou utilisé ne change pas tant que la version découpée n'est pas choisie (ADR-52).
  - ✅ L'original reste intact, et une découpe se reprend avec ses points.
  - Aussi pour les spots et les jingles. 50 coupes au plus, 1 s gardée au moins, fondus de 30 s au plus. L'écoute dans l'éditeur est approchée : le rendu fait foi.
  - ⚠️ Vérifiée dans Chromium seulement : à essayer sur iPhone, Android et Firefox.
  - 🚫 Pas de multipiste, d'effets ni de mixage. Toute demande allant au-delà fait l'objet d'une nouvelle décision.
- **CHR-09** (N° 15, Cx 4) **Circuit de montage** : brut, consignes, monteur, échéance, commentaires placés dans le son, versions, retour pour correction.
  - ✅ Le monteur ne voit que les tâches qui lui sont confiées ou ouvertes à tous.
  - La tâche porte sur un son de chronique, placé ou non, une seule en cours par son. Le brut est toujours l'original. Elle est créée, acceptée, renvoyée (motif obligatoire), réattribuée ou annulée par qui peut choisir la version du son.
  - Statuts : ouverte à tous, confiée, rendue, à corriger, acceptée, annulée. Une tâche ouverte va au premier qui la prend, et peut être relâchée. Échéance dépassée : un seul avis au monteur et au demandeur, rien n'est bloqué.
  - Commentaires placés sur le brut ou sur un rendu, jamais recalés d'une version à l'autre. Pas de réponses.
  - Rendu par envoi d'un fichier ou par la découpe du portail, écouté en brouillon puis rendu ; volume corrigé, blancs intacts. Retenu à l'acceptation seulement (ADR-53).
  - 🚫 Pas de messagerie ni de multipiste.
  - ⚠️ Vérifié dans Chromium seulement.

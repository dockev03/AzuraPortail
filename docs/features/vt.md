# VT : voice track

Une **intervention** est une voix enregistrée qui habille la musique H24 quand personne n'est au studio. Les titres sont ceux d'AzuraCast et c'est AzuraCast qui les diffuse. Aucune validation : qui a le droit de déposer a le droit de programmer (ADR-40).

Deux niveaux : **A**, l'intervention jouée entre deux sons (VT-01, VT-02) ; **B**, la voix calée entre deux titres précis (VT-03 à VT-05).

- **VT-01** (Cx 2) **Dépôt et programmation** : envoi d'un fichier déjà enregistré (formats, reprise, contrôle et correction de CHR-01 et CHR-06), date et heure ou rendez-vous récurrent, date de fin de validité, pré-écoute.
  - ✅ Une intervention déposée et programmée part sans validation, et l'action est au journal.
  - ✅ Une intervention périmée ne part pas.
  - L'enregistrement dans le navigateur (CHR-07, étape 09a) sera proposé ici aussi. Il n'est pas requis.
- **VT-02** (Cx 3) **Uniquement en H24** : pendant un direct, rien ne part, et rien n'est rattrapé après.
  - ✅ Direct en cours à l'heure prévue : l'intervention n'est pas diffusée, ni pendant, ni après.
  - ✅ Elle n'est jamais envoyée au plan du studio (AntennaLive).
  - ✅ Placement dans un créneau « direct » de la grille : signalé avant l'enregistrement, sans blocage.
  - C'est la connexion réelle d'un animateur dans AzuraCast qui compte, pas la grille.
  - Vérifié sur AzuraCast 0.24.3 et Liquidsoap 2.4.7. Une source dédiée invalide l'intervention à la prise de direct et le plugin écarte les occurrences dont l'heure prévue recoupe un direct. Voir le [contrat du plugin](../api/plugin-azuracast.md).
- **VT-03** (Cx 4) **Enchaînement choisi** : titre précédent, voix, titre suivant, les deux titres pris dans la bibliothèque AzuraCast (MUS-01), à une heure donnée.
  - ✅ Les trois sons passent dans l'ordre, sans titre intercalé.
  - ✅ Titre retiré d'AzuraCast avant l'heure : alerte, la voix n'est pas jouée contre un autre titre.
  - ✅ Les deux titres comptent dans le journal unique comme tout passage musical.
  - Une seule date, sans récurrence. Départ à la fin du titre en cours, au plus 5 min après l'heure prévue.
  - Droits : programmer une intervention sur l'émission **et** lire la bibliothèque. Un chroniqueur seul ne peut donc pas en créer.
  - L'alerte part aux admins, aux responsables d'antenne et à l'auteur de la voix. Le plan est contrôlé toutes les 5 min : un titre retiré juste avant l'heure empêche le départ, mais l'alerte peut arriver après.
  - Un écran publicitaire pendant l'enchaînement est signalé avant l'enregistrement, sans blocage : souple, il attend la fin ; strict, il coupe l'enchaînement, qui ne reprend pas.
  - Preuve : les titres à 80 % de leur durée à l'antenne (ADR-57), la voix en entier.
- **VT-04** (Cx 4) **Repères et écoute** : fin de la partie chantée du titre précédent, fin de l'intro du titre suivant, position de la voix, niveau de la musique sous la voix. Écoute de l'enchaînement avant programmation.
  - ✅ Les repères d'un titre sont saisis une fois puis réutilisés.
  - Les deux repères sont l'outro et l'intro de MUS-06. Leurs droits ne changent pas : le programmateur musical et l'admin les saisissent, l'animateur et le responsable d'antenne s'en servent.
  - La voix part à la fin de la partie chantée, sauf avance choisie. Le titre suivant part pour que son intro finisse avec la voix, jamais avant la sortie du titre précédent. Sans repère : aucune superposition. Voix sur du chant, ou repère absent : signalé, sans blocage.
  - Musique sous la voix : -12 dB par défaut, de -24 à 0, avec 0,5 s de descente et de remontée.
  - Deux écoutes : à la suite et superposée (antenne), de 10 s avant la voix à 10 s après le départ du titre suivant ou la fin de la voix. Mixées dans le navigateur, aucun fichier mixé n'existe.
  - Vérifié dans Chromium sur des sons purs : départs tenus à 20 ms près, baisse de 12 dB mesurée, aucune requête hors du portail. Pas essayé sur Safari ni sur téléphone. Limites : les silences coupés par AutoCue ne sont pas reproduits, et une écoute de plus de 10 min est refusée.
- **VT-05** (Cx 5) **Diffusion superposée** : la voix passe par-dessus la fin et l'intro, musique baissée.
  - Mêmes départs et même courbe de volume que l'écoute, mesurés sur AzuraCast 0.24.3 et Liquidsoap 2.4.7 : à 0,1 s et 0,4 dB près. Les repères d'AzuraCast et les silences coupés par AutoCue sont respectés : la voix part par rapport à la fin réellement jouée.
  - ✅ Preuve (ADR-66) : chaque son est jugé sur sa ligne d'historique, raccourcie par la superposition.
  - Direct ou heure stricte pendant le mélange : il s'arrête et ne reprend pas.
  - Plugin 0.10.0 requis, station redémarrée après la mise à jour. Avec un plugin ou un script plus ancien : les trois sons à la suite.
  - ✅ Superposition impossible au moment de jouer : les trois sons passent à la suite, jamais de blanc.
  - 🚫 Pas de multipiste libre ni d'effets : une voix, deux titres.

## Émission voice-trackée (ajoutée le 28/12/2026, ADR-79)

Un créneau « musique » préparé à l'avance comme un conducteur : titres proposés par l'heure type (MUS-04), modifiables, voix placées entre eux, écrans pub à leur place. AzuraCast diffuse, uniquement en H24 (VT-02). ⚠️ La diffusion dépend de l'essai de l'étape 17a (QO-14) : rien n'est promis avant.

- **VT-06** (Cx 4) **Préparation** : sur un créneau « musique » qui porte une heure type, jusqu'à 7 jours à l'avance, génération de la liste de tous les titres, figée ; remplacement, déplacement, ajout et retrait de titres ; écrans pub et chroniques affichés à leur heure.
  - La liste vient de l'horloge du portail, pas des playlists d'AzuraCast. Les règles d'écart (MUS-03) s'appliquent ; un titre imposé qui les enfreint est signalé.
  - Les heures affichées sont des estimations.
  - La part francophone (MUS-05) est affichée, jamais corrigée d'office.
  - Fait en 17b (ADR-81), écran **Émissions préparées** : la préparation n'est pas diffusée, l'AutoDJ remplit le créneau comme avant. Elle se ferme au début du créneau.
  - Un titre indisponible ou interdit à l'heure prévue est refusé à l'ajout et au remplacement. S'il le devient après coup, la liste le signale sans le retirer.
  - La grille changée après la préparation est signalée sur la liste, qui reste telle quelle.
- **VT-07** (Cx 3) **Voix** : insertion d'interventions entre deux titres de la liste, repères et écoute (VT-04).
  - Droits : ceux de VT-03. Aucune validation (ADR-40).
  - Déplacer ou remplacer un titre voisin d'une voix le signale avant d'enregistrer.
  - Fait en 17b : après confirmation la voix reste à sa place, son calage est recalculé depuis les repères des nouveaux voisins et elle est marquée « à réécouter ». Une voix reste toujours entre deux titres.
- **VT-08** (Cx 5) **Diffusion** : envoi au plugin, preuve de chaque son, alertes.
  - ✅ Direct en cours : rien ne part, rien n'est rattrapé.
  - ✅ Plugin muet ou liste inutilisable : l'AutoDJ d'AzuraCast prend le relais, jamais de blanc.
  - Essai 17a, ADR-80 : les écrans pub font partie de la liste et passent entre deux sons ; une autre heure stricte suspend l'émission, qui reprend ; un redémarrage de la station la perd, sauf reprise à concevoir en 17c.

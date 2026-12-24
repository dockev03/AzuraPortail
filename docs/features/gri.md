# GRI : grille et antenne

- **GRI-01** (N° 17, Cx 5) **Grille semaine** : semaine type, exceptions par date, glisser-déposer, copie d'un jour. Brouillon puis publication, retour à une version publiée. Export JSON public de la grille publiée.
  - ✅ Un brouillon n'a aucun effet sur l'antenne.
  - ✅ La publication montre d'abord les différences et ce qu'elle touche : les chroniques et rendez-vous dont l'émission autour change, sans les déplacer (ADR-34). Les écrans s'ajoutent avec PUB-03.
  - Export : `GET /api/public/schedule`, semaine type et 14 jours détaillés, exceptions appliquées.
- **GRI-02** (N° 18, Cx 2) **Trous et chevauchements** : signalés pendant l'édition. Un chevauchement bloque la publication, un trou demande une confirmation (« la musique H24 prend le relais »). Bloquent aussi : une exception dont le créneau a disparu, une émission inactive.
- **GRI-03** (N° 19, Cx 3) **Vue « à l'antenne »** : titre en cours, 10 à venir, émission, H24 ou direct, auditeurs, supervision.
  - ✅ Donnée de plus de 60 s affichée comme ancienne, jamais comme actuelle.
  - « 10 à venir » : 10 lignes au plus, titres de la file puis éléments du plan marqués « prévu ». Aucune musique n'est supposée (ADR-35).
  - L'émission vient de la grille publiée et est affichée « prévue » : la grille ne prouve rien.
- **GRI-04** (N° 20, Cx 4) **Conducteur partagé** : préparation à plusieurs, lignes son, micro, titre, écran pub, note ; heures calculées, avance / retard, impression. Édition verrouillée ligne par ligne.
  - ✅ Les écrans pub sont insérés d'office, non supprimables par l'animateur, déplaçables dans leur tolérance.
  - Partage des rôles (ADR-13) : préparation ici, scripts et prompteur dans OnAir-Desk, exécution dans AntennaLive.
- **GRI-05** (N° 21, Cx 3) **Planning** : disponibilités, absences, demande de remplacement acceptée par un collègue puis par le responsable. Flux iCal personnel, adresse secrète et révocable.
- **GRI-06** (N° 22, Cx 2) **Réservation du studio** : créneaux, motif, priorité aux directs de la grille.
  - ✅ Deux réservations simultanées du même créneau : une seule réussit (contrainte en base).

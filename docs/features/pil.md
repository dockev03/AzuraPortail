# PIL : auditeurs et pilotage

- **PIL-01** (N° 32, Cx 3) **Statistiques** : auditeurs moyens et maximum par émission, chronique et tranche ; comparaison à la même tranche des semaines précédentes ; export CSV.
  - ✅ Une petite audience est montrée avec ses valeurs réelles, pas seulement en pourcentage.
- **PIL-02** (N° 33, Cx 3) **Messages et dédicaces** : formulaire public intégrable, anti-spam sans service tiers, modération, envoi au studio (AntennaLive), effacement automatique.
  - ✅ Rien ne part au studio sans modération. Le texte est toujours affiché comme du texte brut.
- **PIL-03** (N° 34, Cx 3) **Relevé des titres diffusés** : période, titre, artiste, compositeur, ISRC, label, durée réelle, H24 ou direct. Liste des données manquantes avant export.
  - ⚠️ Formats attendus par la SACEM, la SCPP et la SPPF à obtenir (QO-6). CSV générique d'ici là. Voir aussi STA-04 d'AntennaLive.
- **PIL-04** (N° 35, Cx 4) **Archive de l'antenne** : enregistrement continu du **flux public** par le serveur, H24 et direct. Frise, réécoute, extraction, trous signalés, purge automatique.
  - ✅ Coupure du flux : reprise automatique, trou visible à la seconde près.
  - ✅ Changement d'heure : aucun fichier écrasé.
  - Ordre de grandeur : environ 58 Mo par heure à 128 kbit/s, soit 125 Go pour 90 jours.
- **PIL-05** (choix G, Cx 3) **Rapport d'émission** : titres, heures réelles, incidents, marqueurs, temps de parole, auditeurs. PDF envoyé après l'émission.
  - ✅ Généré même si le studio n'a pas tout renvoyé, en indiquant ce qui manque.

# Essai de panne sur un AzuraCast réel

Les tests et le simulateur prouvent que le portail n'annonce rien sans preuve. Ils ne prouvent pas que **l'antenne continue** : cela se vérifie sur une vraie instance, hors heures d'écoute, avec le flux sous l'oreille.

Préparation : un écran publicitaire et une chronique validés dans l'heure qui vient, et un second élément programmé le lendemain.

| Coupure | Geste | Attendu à l'antenne | Attendu au portail après rétablissement |
|---|---|---|---|
| Portail | arrêter `portail-api` et `portail-worker` 30 min | les éléments prévus passent, puis les playlists | passages relus, rien en double |
| Base | arrêter PostgreSQL 10 min | aucun changement | reprise sans redémarrage, `/health` à 200 |
| Réseau portail vers AzuraCast | bloquer l'API d'AzuraCast 30 min | aucun changement | aucun élément « diffusé » ni « manqué » avant relecture du journal |
| Plugin | désactiver le plugin puis redémarrer la diffusion | AutoDJ seul | alerte de supervision ; élément « manqué », jamais « diffusé » |
| Studio sans Internet | couper pendant un direct | AntennaLive joue ses copies locales | passages renvoyés, aucun rattrapage avant |

Noter pour chaque ligne : date, version d'AzuraCast, résultat entendu, résultat affiché.

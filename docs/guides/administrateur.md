# Guide : admin

Vous gérez les comptes, les émissions et les réglages. Lisez d'abord [Premiers pas](premiers-pas.md). La **double authentification est obligatoire**, et un code récent (moins de 10 minutes) est redemandé pour les actions sensibles.

**Ayez au moins deux admins** : chacun peut débloquer l'autre.

## Après l'installation
Menu **Assistant de configuration** : cinq étapes (admin, station, thème, AzuraCast, e-mail). Les deux dernières se valident par un test. Vous pouvez y revenir quand vous voulez.

![Assistant](images/admin-assistant.png)

## Les comptes
![Comptes](images/admin-comptes.png)

**Inviter** (**①**) : e-mail, nom, rôles, **Créer le compte**. Le lien n'est montré qu'une fois : transmettez-le tout de suite.

![Inviter une personne](images/admin-inviter.png)

Un rôle vaut pour **toute la station** ou seulement pour certaines **émissions** (chroniqueur, animateur…). Le rôle admin vaut toujours pour tout.

**Modifier** (**②**) : rôles, **Nouveau lien de mot de passe**, **Fermer les sessions** (poste perdu), désactiver ou supprimer. Au départ d'une personne, désactivez son compte.

![Modifier un compte](images/admin-modifier-compte.png)

## Les émissions et chroniques
![Fiches](images/admin-emissions.png)

**Ajouter** (**①**) ou **Modifier** (**②**) : nom, type (émission ou chronique), qui l'anime, validation « par un responsable » ou directe, durée attendue, durée de validité des sons, image. Ajouter une personne à une fiche lui donne le rôle correspondant.

![Fiche](images/admin-fiche-emission.png)

## Les réglages de la station
![Réglages](images/admin-reglages.png)

Nom, fuseau, logo, couleurs, volume des sons, délai d'alerte, durée de conservation de l'archive. Le thème se prévisualise avant d'être enregistré.

## Le studio et la facturation
**Appareils du studio** : donnez un nom, choisissez AntennaLive ou encodeur, **Ajouter et obtenir un code**. Le code se saisit au studio dans les 10 minutes. **Révoquer** un poste perdu.

![Appareils](images/admin-appareils.png)

**Clés d'API** : pour l'outil de facturation. La clé n'est montrée qu'une fois.

![Clés](images/admin-cles.png)

## Le journal des actions
Qui a fait quoi et quand. Filtrable, exportable en CSV, impossible à modifier.

![Journal](images/admin-journal.png)

## Si quelqu'un a perdu son téléphone
Un autre admin ouvre son compte et réinitialise la double authentification (la personne reçoit un e-mail). Seul admin bloqué : voir [exploitation](exploitation.md#seul-admin-bloqué).

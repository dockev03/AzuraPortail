# Interface

Style de référence : tableau de bord clair et aéré, rail d'icônes par rubrique, onglets, cartes blanches (ADR-77, qui remplace ADR-68 sur ces points), d'après les maquettes validées le 28/12/2026. On reprend l'esprit d'une capture fournie par le responsable du dépôt, pas son logo, ses textes ni ses illustrations.

## Style de référence
| Élément | Ce qu'on reprend |
|---|---|
| Fond | Gris lavande très clair, uni |
| Menu | Rail étroit : une icône et un libellé court par rubrique. Les pages de la rubrique sont des onglets dans la barre du haut |
| Page active | Rubrique en relief dans le rail, onglet en couleur principale |
| Barre du haut | Carte : onglets à gauche ; antenne, recherche (`Ctrl K`), heure, « Déposer un son », notifications, réglages et compte à droite |
| Titre de page | Grand, graisse 600, sous-titre gris |
| Cartes | Blanches, sans bordure, ombre douce, rayon de 20 px. Cliquables : montée de 4 px au survol |
| Cartes de chiffre | Blanches, pastille d'icône teintée et grand chiffre ; anneau seulement quand le total est connu |
| Chiffres | Grands, graisse 600 |
| Boutons | Pilules de la couleur secondaire |
| Badges | Petites pilules à fond pastel |
| Listes | Icône ronde, titre, détail gris, badges, action au bout |

### Valeurs de départ (sans thème de station)
| Variable | Clair | Sombre (proposé) |
|---|---|---|
| `--bg` | `#ECEDF7` | `#13121C` |
| `--surface-1` | `#FFFFFF` | `#1E1C2B` |
| `--surface-2` | `#F4F4FB` | `#282538` |
| `--text` | `#1F1D33` | `#F3F2FA` |
| `--text-muted` | `#5F5C77` | `#ADA9C4` |
| `--color-primary` | `#5B50E8` | `#5B50E8` |
| `--color-secondary` | `#4338CA` | `#4338CA` |
| `--tile-1-from` à `--tile-4-to` | calculées | calculées |

- Tuiles : teinte principale tournée de -28°, 28°, 100° et 145°, assombrie jusqu'à 4,5:1 avec le blanc.
- Police : Outfit (licence OFL), hébergée par le portail, avec chiffres alignés dans les tableaux. Choix fait à l'œil, la police de la vidéo n'étant pas identifiée avec certitude.
- Icônes : Lucide (licence ISC), trait de 1,5 px.
- Rayons : 20 px pour les cartes, 14 px pour les blocs internes, pilule pour boutons, champs et filtres. Espacement de 16 à 24 px entre cartes.

### Animations
- Animations recherchées (ADR-77) : cartes, lignes de liste, boutons, cases, anneaux, barres, courbes, réussite (coche dessinée).
- Entrée de page : cartes en fondu et montée de 8 px, décalées de 30 ms, 250 ms au plus.
- Survol d'une carte cliquable : montée de 3 px. Compteurs animés au premier affichage seulement.
- Révélation circulaire après la connexion : une fois par session, 600 ms au plus.
- Navigation : **jamais de page vide** : l'ancienne reste, ou un squelette s'affiche.
- `prefers-reduced-motion` : tout est remplacé par un fondu court. Aucune animation sur les données d'antenne en direct.

### Adaptations pour la radio
- Rail : chaque icône garde son libellé écrit.
- Écrans denses (grille, bibliothèque, conducteur) : mêmes couleurs et arrondis, densité « compacte » d'office, pas d'ombre par ligne.
- Une tuile ne sert jamais à signaler une panne : les alertes ont leur propre bandeau.

### Accueil
Uniquement des chiffres lus dans l'API, selon les droits de la personne.
- Auditeurs maintenant (relu toutes les 15 s, sans animation) et, pour les rôles qui ont les statistiques, l'audience des 7 derniers jours finis (PIL-06), la semaine précédente en pointillé.
- Cartes de chiffres : à valider, à rendre, créneaux vides, notifications non lues. Pas d'anneau sans total connu.
- Programme du jour (passé, prévu maintenant, à venir : d'après la grille, jamais une preuve de diffusion).
- Publicité (PUB-06) : anneau des passages diffusés sur le programmé, puis le détail par jour.
- À traiter : une ligne par passage, avec son action.
- Semaine type.
- Graphiques en SVG maison : légende, motif en plus de la couleur, jour choisi aux flèches. Chaque carte lit ses données à part.

## Thème de la station (THE-01 à THE-04)
Réglable par un admin dans **Réglages → Station**, avec aperçu avant enregistrement.

| Réglage | Détail |
|---|---|
| Nom, slogan | Titre des pages, connexion, e-mails, PDF |
| Logo | Clair et sombre, PNG ou WebP. Icône d'onglet générée, remplaçable |
| Couleur principale | L'accent : page active, tuiles, progression, graphiques |
| Couleur secondaire | Les boutons principaux et les ombres. Assombrie d'office si le blanc y est illisible |
| Apparence | Clair, sombre ou automatique ; chacun peut choisir pour lui |
| Arrondis, densité | 3 niveaux chacun |
| Import / export | JSON au format d'OnAir-Desk |

```json
{
  "name": "Ma Radio",
  "colors": { "primary": "#FF8F00", "secondary": "#0B0B77" }
}
```

- Le schéma d'OnAir-Desk est strict : **l'export n'écrit que `name` (40 caractères au plus) et `colors`**, pour rester importable là-bas.
- L'import accepte en plus `radius` (`small`, `medium`, `large`) et `density` (`compact`, `comfortable`, `spacious`), propres au portail. `background` et `text` sont contrôlés puis ignorés : le portail les calcule. Tout autre champ est refusé, 4 Ko au plus.
- Un fichier importé remplit l'aperçu ; rien n'est enregistré sans validation.

### Règles
- Deux couleurs suffisent : nuances, survols et texte sur couleur sont **calculés**.
- Contraste de 4,5:1 au moins pour le texte. Une couleur trop faible est ajustée à l'affichage, avec un avertissement dans les réglages.
- Les composants n'utilisent que des variables (`--color-primary`, `--surface-1`, `--text-muted`…). Une couleur en dur fait échouer la CI.
- Couleur principale rouge ou orange : elle se confond avec les alertes. Les états gardent donc toujours une icône et un texte, et le réglage affiche un avertissement.
- Les **couleurs d'état ne suivent pas le thème** : vert = à l'antenne ou prêt, orange = bientôt, rouge = maintenant ou en échec. Toujours avec un texte ou une icône.
- Thème servi avant l'affichage : pas de flash d'une autre charte.

## État après 01c
Coquille (menu, barre du haut, barre mobile), composants et pages existantes en place. Restent à venir avec leurs données : titre à l'antenne et état du direct, photo de profil, compteurs animés, squelettes de chargement.

## Structure
- **Bureau** : rail des rubriques à gauche, selon les rôles. Barre du haut : onglets de la rubrique, titre à l'antenne et état du direct, recherche d'une page, heure de la station, « Déposer un son », notifications, profil.
- **Mobile** : barre du bas à 4 entrées. Le dépôt et l'enregistrement d'une chronique doivent se faire d'une main.
- Accueil = tableau de bord du rôle.

| Écran | Contenu clé |
|---|---|
| Mes chroniques | À rendre, en attente, programmées, diffusées |
| Dépôt | Fichier ou micro, contrôle, texte de lancement, créneau, envoi : une seule page |
| Émissions préparées | Créneaux musique des 7 prochains jours ; liste des titres avec heures estimées, écrans et chroniques ; monter, descendre, remplacer, ajouter, retirer ; voix entre deux titres avec calage et écoutes (VT-06, VT-07). État de la liste et preuve de chaque ligne ; bandeau si elle ne passera pas, si un direct l'a arrêtée ou s'il manque des voix (VT-08) |
| Interventions H24 | Son, date et heure, répétition ; ou « entre deux titres choisis » dans la bibliothèque (VT-03), avec le calage de la voix et deux écoutes : à la suite, superposée (VT-04). Direct ou écran prévu : à confirmer. Liste avec preuve, ou raison pour laquelle rien ne passera |
| Découpe | En grand, par-dessus la page (plein écran au téléphone) : vue d'ensemble, forme d'onde avec zoom, poignées de début, de fin et de coupe (44 px) avec leur heure, sauts de 5 s, fondus, annuler / rétablir ; chaque point aussi au clavier et en champ. Échap ne ferme pas une découpe commencée |
| Validation | Lecture, forme d'onde, valider / refuser avec motif, au clavier |
| Montage | Une carte par tâche : consignes, brut et rendu côte à côte (l'un sous l'autre au téléphone), repères des commentaires sur la forme d'onde, envoi ou découpe, décision. La demande se crée depuis la carte du son |
| Grille | Semaine en glisser-déposer dans une zone défilante ouverte à 6 h, noms des jours fixes ; trous hachurés, conflits en rouge, brouillon / publiée ; « À vérifier » avec « Corriger » ou « Remplir » pour la semaine type |
| Planning | Demandes reçues, remplacements à approuver, mes créneaux, absences, disponibilités, adresse d'agenda |
| Studio | Formulaire de réservation, réservations à venir avec conflit signalé, adresse d'agenda |
| Conducteur | Lignes colorées par type, durée totale, avance / retard |
| Bibliothèque | Table de 100 titres par page, recherche sans accents, filtres (doublons, retirés, catégorie, langue, étiquette), fiche, édition en masse, catégories, tranches interdites d'un titre |
| Points de repère | Ouverts depuis la fiche d'un titre : même forme d'onde que la découpe, une poignée nommée par point (44 px), champ, « Ici », effacer, annuler / rétablir. Chaque point dit s'il est appliqué à l'antenne, au passage suivant, limité, ou conservé dans le portail. Son illisible : saisie en chiffres |
| Horloges | Heures types (suite de catégories), essai d'une heure sans rien enregistrer, écarts de la station et par catégorie |
| Titres prévus | 48 h, une carte par heure : heure estimée, titre, raison du choix, règle levée ou emplacement sauté marqués « à regarder », remplacement à la main, alerte de part francophone |
| Campagne | Avancement prévu / diffusé / manqué, passages sans place et pourquoi, spots |
| Écrans publicitaires | Écrans types, journée placée (contenu, remplissage, écran vide « non diffusé »), jingles |
| Historique d'audience | Résumé par jour relevé, courbe avec ses trous (hachures et cause écrite), période choisie au doigt ou aux flèches, sa répartition, tableau de tous les chiffres. Année d'avant en pointillé, point creux sous 90 % de part confirmée |
| À l'antenne | En cours, 10 à venir, auditeurs, supervision |
| Archive | Heures réelles du jour (23 à 25), trous hachurés, repères de l'heure choisie, réécoute, extrait saisi à la seconde |

## Comportements
- Glisser-déposer toujours doublé d'une action au clavier et d'un formulaire.
- Suppression : corbeille et annulation immédiate plutôt qu'une confirmation.
- Heure affichée en heure de la station ; l'indiquer si le navigateur est dans un autre fuseau.
- Trois états prévus pour chaque liste : vide (avec l'action suivante), chargement, erreur.
- Reprise d'un envoi interrompu. Brouillons conservés.
- Choix de fichier : un seul composant (glisser-déposer ou bouton), noms et tailles affichés. Un envoi fini reste à l'écran, coché.
- Niveau visé : WCAG 2.2 AA. `prefers-reduced-motion` respecté.
- Français en V1, textes prêts pour d'autres langues.

## Couleurs de la grille (à partir de 05a)
La couleur désigne le **type** de ce qui passe (jingle, musique, publicité, direct...), jamais une émission ou une chronique précise (ADR-28).

| Type | Fond | Filet |
|---|---|---|
| Direct | `--color-primary-soft` | `--color-primary-strong` |
| Enregistré | `--text-muted` à 28 % | `--color-secondary` |
| Musique | `--state-live` à 16 % | `--state-live` |
| Trou | hachures `--text-muted` à 22 % | aucun |

- Un conflit ajoute un contour `--state-alert` et une icône. Le nom et l'horaire sont toujours écrits : la couleur n'est jamais seule.
- Glisser par pas de 15 min ; formulaire et Maj + flèches par pas de 5 min. Au doigt, un appui ouvre le formulaire, le geste fait défiler.
- Petit écran : un jour à la fois.

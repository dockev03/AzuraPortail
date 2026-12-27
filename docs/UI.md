# Interface

Style de référence : tableau de bord clair, aéré, à grandes cartes arrondies, avec un rail de navigation sombre et une seule couleur vive. Relevé dans la vidéo fournie par le responsable produit le 23/12/2026 (ADR-15). On reprend l'esprit, pas le logo, les textes ni les illustrations.

## Style de référence
| Élément | Ce qu'on reprend |
|---|---|
| Fond | Gris lavande très clair, uni |
| Rail | Vertical, sombre, en forme de pilule, détaché du bord. Icônes seules, logo en haut, recherche, apparence et déconnexion en bas |
| Page active | Pastille ronde de la couleur principale, légère lueur, petit repère sur le bord droit du rail |
| Barre du haut | Date en petit et nom de la page à gauche ; recherche en pilule (`Ctrl K`), notifications, réglages et photo à droite |
| Titre de page | Grand, graisse normale, sous-titre gris avec les chiffres clés (« 10 ouvertes · 2 en retard ») |
| Cartes | Blanches, sans bordure, ombre presque invisible, rayon de 20 px environ |
| Carte vedette | **Une seule par écran**, pleine couleur principale, pour le chiffre qui demande une action |
| Carte sombre | Une au plus, même teinte que le rail, pour un contenu mis en avant |
| Chiffres | Grands et légers, libellé petit au-dessus |
| Filtres | Pilules avec compteur ; l'active est sombre, les autres transparentes |
| Bouton principal | Pilule sombre avec icône. La couleur vive reste réservée à l'accent |
| Badges | Petites pilules à fond pastel : rose, jaune, vert |
| Progression | Barres fines arrondies, repère d'objectif en bulle sombre |
| Sons | Vignette avec forme d'onde et bouton lecture rond |
| Listes | Icône ronde, titre, détail gris, badges, photo, action au bout |

### Valeurs de départ (sans thème de station)
| Variable | Clair | Sombre (proposé) |
|---|---|---|
| `--bg` | `#F2EFF6` | `#17141A` |
| `--surface-1` | `#FFFFFF` | `#211D25` |
| `--surface-2` | `#F7F5FA` | `#2B2630` |
| `--rail` | `#252027` | `#0F0D11` |
| `--text` | `#252027` | `#F5F2F8` |
| `--text-muted` | `#6B6570` | `#A8A2AE` |
| `--color-primary` | `#FA7168` | `#FA7168` |
| `--color-primary-strong` | `#C8423A` | `#C8423A` |
| `--color-primary-soft` | `#FBD9D9` | `#3B2527` |

- Couleurs claires relevées à l'image dans une vidéo compressée, donc approchées. Le mode sombre n'apparaît pas dans la vidéo : il est proposé.
- Le blanc sur `#FA7168` n'atteint que 2,75:1. Tout **texte** blanc va donc sur `--color-primary-strong`. La couleur vive sert aux barres, pastilles et grandes surfaces. Sur fond clair, une icône ou un trait qui porte une information utilise aussi la version foncée (la couleur vive n'y atteint que 2,42:1).
- Police : Outfit (licence OFL), hébergée par le portail, avec chiffres alignés dans les tableaux. Choix fait à l'œil, la police de la vidéo n'étant pas identifiée avec certitude.
- Icônes : Lucide (licence ISC), trait de 1,5 px.
- Rayons : 20 px pour les cartes, 14 px pour les blocs internes, pilule pour boutons, champs et filtres. Espacement de 16 à 24 px entre cartes.

### Animations
- Entrée de page : cartes en fondu et montée de 8 px, décalées de 30 ms, 250 ms au plus.
- Survol d'une carte cliquable : montée de 3 px. Compteurs animés au premier affichage seulement.
- Révélation circulaire après la connexion : une fois par session, 600 ms au plus.
- Navigation : la pastille du rail glisse vers la nouvelle page. **Jamais de page vide** : l'ancienne reste, ou un squelette s'affiche.
- `prefers-reduced-motion` : tout est remplacé par un fondu court. Aucune animation sur les données d'antenne en direct.

### Adaptations pour la radio
- Le rail seul est difficile à apprendre : bulle au survol **et** au clavier, et rail élargi avec libellés, choix mémorisé par personne.
- Écrans denses (grille, bibliothèque, conducteur) : mêmes couleurs et arrondis, densité « compacte » d'office, pas d'ombre par ligne.
- La carte vedette ne sert jamais à signaler une panne : les alertes ont leur propre bandeau.

### Accueil selon le rôle
| Rôle | Carte vedette | À côté |
|---|---|---|
| Chroniqueur | Chroniques à rendre | Semaine en pastilles, dernières diffusées, retours |
| Monteur | Sons à monter | Échéances, commentaires récents |
| Animateur | Prochaine émission | Conducteur, messages, studio |
| Responsable d'antenne | Sons à valider | À l'antenne, créneaux vides, équipe du jour |
| Commercial | Passages diffusés sur prévus | Campagnes, spots manqués, écrans à remplir |
| Programmateur | Titres à compléter | Part francophone, rotations |

## Thème de la station (THE-01 à THE-04)
Réglable par un admin dans **Réglages → Station**, avec aperçu avant enregistrement.

| Réglage | Détail |
|---|---|
| Nom, slogan | Titre des pages, connexion, e-mails, PDF |
| Logo | Clair et sombre, PNG ou WebP. Icône d'onglet générée, remplaçable |
| Couleur principale | L'accent : page active, carte vedette, progression, graphiques |
| Couleur secondaire | Le rail, les boutons principaux et la carte sombre. Assombrie d'office si le blanc y est illisible |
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
Coquille (rail, barre du haut, barre mobile), composants et pages existantes en place. Restent à venir avec leurs données : recherche (`Ctrl K`), titre à l'antenne et état du direct, photo de profil, compteurs animés, squelettes de chargement.

## Structure
- **Bureau** : rail à gauche selon les rôles. Barre du haut : page, titre à l'antenne et état du direct, heure de la station, recherche, notifications, profil.
- **Mobile** : barre du bas à 4 entrées. Le dépôt et l'enregistrement d'une chronique doivent se faire d'une main.
- Accueil = tableau de bord du rôle.

| Écran | Contenu clé |
|---|---|
| Mes chroniques | À rendre, en attente, programmées, diffusées |
| Dépôt | Fichier ou micro, contrôle, texte de lancement, créneau, envoi : une seule page |
| Interventions H24 | Son, date et heure, répétition ; ou « entre deux titres choisis » dans la bibliothèque (VT-03), avec le calage de la voix et deux écoutes : à la suite, superposée (VT-04). Direct ou écran prévu : à confirmer. Liste avec preuve, ou raison pour laquelle rien ne passera |
| Découpe | Dans la carte du son : forme d'onde avec zoom, poignées de début et de fin (44 px), coupes, fondus, annuler / rétablir ; chaque point aussi au clavier et en champ |
| Validation | Lecture, forme d'onde, valider / refuser avec motif, au clavier |
| Montage | Une carte par tâche : consignes, brut et rendu côte à côte (l'un sous l'autre au téléphone), repères des commentaires sur la forme d'onde, envoi ou découpe, décision. La demande se crée depuis la carte du son |
| Grille | Semaine en glisser-déposer, trous hachurés, conflits en rouge, brouillon / publiée |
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

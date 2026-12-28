# Roadmap V1

Une étape = une session = une PR. Cocher `[x]` une fois fusionnée. 🧠 = demande le modèle le plus capable. 🔗 = modifie un autre dépôt, prompt à fournir. ⚠️ = vérification sur une vraie instance avant de coder. ⏸ = en stand-by : non prévue, ne pas la démarrer sans accord.

La V1 est large. Chaque lot est utilisable seul : une mise en service partielle est possible dès la fin du lot 5.

## Lot 0 : fondations
| | Étape | Contenu | IDs |
|---|---|---|---|
| [x] | 00a | Solution, site, base, conventions, CI | INS-01 INS-02 |
| [x] | 00b 🧠 | Horloge de la station, récurrences, changements d'heure, file de travaux | |
| [x] | 00c | Simulateur AzuraCast et client d'API | INS-01 |

## Lot 1 : socle et thème
| | Étape | Contenu | IDs |
|---|---|---|---|
| [x] | 01a 🧠 | Comptes, sessions, rôles, droits par émission | SOC-01 |
| [x] | 01d | Journal des actions, notifications | SOC-03 SOC-04 |
| [x] | 01e 🧠 | Double authentification, codes de secours, réinitialisation, OTP exigé pour compter comme « dernier admin » | SOC-05 |
| [x] | 01b | Identité, logo, couleurs | THE-01 THE-02 THE-03 |
| [x] | 01c | Composants d'interface selon `UI.md`, rail, mobile, clair et sombre, import / export du thème, écran de gestion des comptes et des émissions, avec réinitialisation de l'OTP | THE-04 SOC-01 |

Ordre voulu : 01d puis 01e passent avant 01b, car les droits d'admin restent bloqués sans OTP, et la réinitialisation de l'OTP a besoin du journal et des e-mails.
01d reprend aussi : invitation envoyée par e-mail, alerte de connexion depuis un nouvel appareil, comptes et droits au journal.

## Lot 2 : preuves de diffusion
| | Étape | Contenu | IDs |
|---|---|---|---|
| [x] | 02a-1 🧠 ⚠️ | Plugin : squelette, installation, permission, migrations, `health` | |
| [x] | 02a-2 🧠 ⚠️ | Plugin : `plays` (curseur, passages terminés, direct, titres non visibles) | |
| [x] | 02b | Journal unique, collecte H24, reprise après coupure | STU-02 |
| [x] | 02c | Association des appareils, contrat studio en OpenAPI, simulateur studio | STU-01 |

## Lot 3 : plan de diffusion
| | Étape | Contenu | IDs |
|---|---|---|---|
| [x] | 03a 🧠 ⚠️ | Plugin : plan, insertion souple, rattachement des passages | |
| [x] | 03b 🧠 ⚠️ | Heure stricte, urgence, annulation | |
| [x] | 03c 🧠 | Moteur du plan dans le portail : priorités, conflits, manqués, passages complets ou coupés, bascule direct / H24 | |

## Lot 4 : chroniques
| | Étape | Contenu | IDs |
|---|---|---|---|
| [x] | 04a | Fiche chronique, dépôt par morceaux, stockage, forme d'onde, pré-écoute | CHR-01 |
| [x] | 04b 🧠 | Analyse et correction audio | CHR-06 |
| [x] | 04c | Placement et validation | CHR-02 CHR-03 |
| [x] | 04d | Expiration, créneau vide, secours, tableau de bord | CHR-04 CHR-05 SOC-02 |

## Lot 5 : grille
| | Étape | Contenu | IDs |
|---|---|---|---|
| [x] | 05a 🧠 | Semaine type, exceptions, versions, conflits | GRI-01 GRI-02 |
| [x] | 05b | Vue « à l'antenne » | GRI-03 |
| [ ] | 05c | **Recette 1** : une semaine d'antenne H24 réelle avec chroniques et grille | |

## Lot 6 : studio
| | Étape | Contenu | IDs |
|---|---|---|---|
| [x] | 06a | Conducteur partagé | GRI-04 |
| [x] | 06b 🧠 🔗 | AntennaLive : connexion, plan, copies locales, passages | STU-03 |
| [x] | 06c 🔗 | AntennaLive : chroniques, conducteurs | STU-04 |
| [x] | 06d 🔗 | AntennaLive : urgences et marqueurs | STU-05 STU-06 |

## Lot 7 : publicité
| | Étape | Contenu | IDs |
|---|---|---|---|
| [x] | 07a | Annonceurs, campagnes, spots | PUB-01 PUB-02 |
| [x] | 07b | Écrans types, règles par secteur | PUB-03 PUB-05 |
| [x] | 07c 🧠 | Placement automatique | PUB-04 |
| [x] | 07c-2 | Placement à la main d'un spot, jamais déplacé par l'automate | PUB-04 |
| [x] | 07d 🧠 | Diffusion H24 et preuves | PUB-06 |
| [x] | 07d-2 🧠 | Rattrapage : même tranche si possible, lien avec le passage manqué, alerte au commercial | PUB-08 |
| [x] | 07e 🧠 🔗 | Diffusion pendant les directs | PUB-07 |

## Lot 8 : archive et justificatifs
| | Étape | Contenu | IDs |
|---|---|---|---|
| [x] | 08a 🧠 | Archive du flux, trous, purge, frise, extraction | PIL-04 |
| [x] | 08b | Justificatif PDF / CSV et extraits | PUB-09 |
| [x] | 08c | Clôture, export, API de facturation | PUB-10 |
| [x] | 08e 🔗 | Archive de l'antenne lue par AntennaLive ([prompt](api/prompt-antennalive-PIL-04.md)) | PIL-04 |
| [ ] | 08d | **Recette 2** : une campagne test complète, H24 et direct, avec coupure Internet au studio | |

## Lot 9 : production
| | Étape | Contenu | IDs |
|---|---|---|---|
| [x] | 09a | Enregistrement dans le navigateur | CHR-07 |
| [x] | 09b 🧠 | Découpe simple | CHR-08 |
| [x] | 09c | Circuit de montage | CHR-09 |
| [x] | 09d | Planning, absences, réservation du studio | GRI-05 GRI-06 |

## Lot 10 : musique
| | Étape | Contenu | IDs |
|---|---|---|---|
| [x] | 10a | Bibliothèque synchronisée | MUS-01 |
| [x] | 10b | Playlists, poids, part francophone | MUS-02 MUS-05 |
| [x] | 10c 🧠 | Règles d'écart et génération d'une heure | MUS-03 MUS-04 |
| [x] | 10d 🧠 | Horloges dans la grille, simulation, corrections | MUS-04 |
| [x] | 10e ⚠️ | Points de repère d'un titre : entrée, sortie, fondus, enchaînement, intro, outro | MUS-06 |

## Lot 11 : pilotage
| | Étape | Contenu | IDs |
|---|---|---|---|
| [x] | 11a | Statistiques, relevé des titres (QO-6) | PIL-01 PIL-03 |
| ⏸ | 11b 🔗 | Messages des auditeurs, jusqu'au studio | PIL-02 |
| [x] | 11c 🔗 | Supervision, état de l'encodeur | STU-07 STU-08 |
| [x] | 11d | Rapport d'émission | PIL-05 |
| [x] | 11e-1 | Historique d'audience, la collecte : agrégats calculés par le plugin (0.8.0), réglages d'AzuraCast, archivage par jour, semaine et mois, pour la station, chaque émission et chaque chronique | PIL-06 |
| [x] | 11e-2 | Historique d'audience, l'API : `GET /api/statistics/history`, comparaison annuelle, répartitions, export CSV, droits | PIL-06 |
| [x] | 11e-3 | Historique d'audience, la page : courbe avec ses trous, géographie, appareils, filtre par émission ou chronique, comparaison d'une année sur l'autre | PIL-06 |

## Lot 13 : voice track (avant le lot 12)
| | Étape | Contenu | IDs |
|---|---|---|---|
| [x] | 13a 🧠 ⚠️ | Interventions en H24 : dépôt, programmation, silence pendant les directs | VT-01 VT-02 |
| [x] | 13b 🧠 ⚠️ | Essai de superposition dans Liquidsoap (QO-12), puis enchaînement choisi | VT-03 |
| [x] | 13c | Repères des titres et écoute de l'enchaînement | VT-04 |
| [x] | 13d 🧠 ⚠️ | Diffusion superposée (essai de 13b concluant), avec sa règle de preuve (ADR-66) | VT-05 |

13a ne dépend que des lots 4 et 5 et peut être avancée. 13b demande la bibliothèque (10a).

## Lot 17 : émission voice-trackée
| | Étape | Contenu | IDs |
|---|---|---|---|
| [x] | 17a 🧠 ⚠️ | Essai sur un AzuraCast de test : longue suite de titres et de voix, écran pub, direct, preuve de diffusion (QO-14) | VT-08 (essai) |
| [ ] | 17b | Préparation : liste générée et figée jusqu'à 7 jours, modifications, insertion des voix | VT-06 VT-07 |
| [ ] | 17c 🧠 ⚠️ | Diffusion son par son (ADR-80) : script, contrat du plugin, superposition, écrans dans la liste, preuves, alertes | VT-08 |

17a demande les lots 10 et 13. Son résultat peut changer le contenu de 17b et 17c.

## Lot 18 : émissions enregistrées au studio
| | Étape | Contenu | IDs |
|---|---|---|---|
| [ ] | 18a 🧠 | Modèle, dépôt par parties dans le portail, contrôle et alertes | PAD-01 PAD-02 |
| [ ] | 18b 🧠 ⚠️ | Diffusion en H24, écrans entre les parties, preuves, titres au journal | PAD-04 PAD-05 |
| [ ] | 18c 🔗 | Réception depuis AntennaLive ([contrat proposé](api/proposition-studio-enregistrements.md)) | PAD-03 |

18a demande les lots 5 et 9. 18b demande 17c (source son par son, ADR-80). AntennaLive (étape 31c) attend 18c.

## Lot 12 : mise en production
| | Étape | Contenu | IDs |
|---|---|---|---|
| [x] | 12a 🧠 | Revue de sécurité, contrôle de l'OTP obligatoire, tests de charge et de panne ; l'essai de panne sur un AzuraCast réel reste à jouer (`RECETTE_PANNES.md`) | |
| [x] | 12b | Assistant de première configuration | INS-05 |
| [x] | 12c | Sauvegarde, restauration, mise à jour, retour arrière ; le plugin AzuraCast se met à jour en 12e | INS-03 INS-04 |
| [x] | 12d | Guides par rôle, licence (QO-2), **recette finale** | [Guides](guides/README.md), AGPL (ADR-71), [recette](RECETTE.md) : partie A jouée, **partie B à jouer** sur AzuraCast réel et au studio |
| [x] | 12e 🧠 | Script d'installation sur un serveur neuf : AzuraCast, portail, Caddy, durcissement, pare-feu, `status`, `admin-link`, `reset-otp`, `uninstall` ; **à jouer sur une vraie Debian** ([recette](RECETTE.md), B.7) | INS-06 |
| [x] | 12f 🧠 | `link`, mise à jour du plugin, installation à côté d'un AzuraCast existant ; **à jouer sur un vrai AzuraCast** ([recette](RECETTE.md), B.7) | INS-06 |

## Lot 14 : nouvelle interface (avant 12d)
| | Étape | Contenu | IDs |
|---|---|---|---|
| [x] | 14a | Thème coloré : couleurs par défaut, tuiles calculées, cartes (ADR-68) | THE-01 THE-02 |
| [x] | 14b | Menu clair groupé, recherche d'une page `Ctrl K` | |
| [x] | 14c | Accueil : tuiles, programme du jour, semaine type | SOC-02 |
| [x] | 14d | Accueil : graphiques d’audience (7 jours) et de publicité (semaine) | PIL-06 PUB-06 |

| [x] | 14e | Interface moderne : rail d'icônes et onglets, barre du haut, cartes blanches, liens et cases, animations, nouvel accueil (ADR-77) | THE-01 SOC-02 |
| [x] | 14f | Dépôt des sons et des fichiers, découpe en grand, animations d'envoi (ADR-77) | |
| [x] | 14g | Grille, choix des titres, tableaux (ADR-77) | |

14a à 14c ont été menées en une seule session et une seule PR, à la demande du responsable du dépôt.

## Lot 15 : antenne complète depuis le portail
| | Étape | Contenu | IDs |
|---|---|---|---|
| [ ] | 15a 🧠 ⚠️ | Fichiers de la station : envoi, dossiers, suppression avec corbeille | MUS-09 |
| [ ] | 15b ⚠️ | Contenu des playlists à la main | MUS-08 |
| [ ] | 15c 🧠 ⚠️ | Programmation des playlists : types, horaires, jingles, suppression | MUS-07 |
| [ ] | 15d | Impact d'un titre sur l'audience | PIL-07 |

15a à 15c demandent le lot 10, 15d demande 11a. Voir ADR-75 et ADR-76 avant 15c et 15a.

## Lot 16 : exploitation de l'antenne
| | Étape | Contenu | IDs |
|---|---|---|---|
| [ ] | 16a 🧠 ⚠️ | Détection de blanc et surveillance externe (QO-13) | STU-09 INS-07 |
| [ ] | 16b 🧠 | Dates de validité des sons | MUS-10 |
| [ ] | 16c | Santé de la bibliothèque et bandeau « Direct en cours » | MUS-11 GRI-07 |

16a et 16c ne dépendent pas du lot 15 ; 16b demande 15b.

Tag `v0.N.0` à la fin de chaque lot. Tag `v1.0.0` quand 12e et 12f sont validées sur un Debian neuf.

## Dépendances
```
0 → 1 → 2 → 3 → 4 → 5 ─┬─► 6 ─► 7 ─► 8 ─► 12
                       ├─► 9
                       ├─► 10 (après 3)
                       ├─► 11 (11c après 6, 11d après 6, 11e après 11a)
                       └─► 13 (13a après 5 ; 13b après 10a) ─► 12
```
Les lots 9, 10 et 11 peuvent changer d'ordre. 07e dépend de 06b, 08b dépend de 08a.

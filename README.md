# AzuraPortail

Portail web de gestion d'antenne, installé à côté d'AzuraCast. Chacun y fait son métier sans accéder à l'administration de la diffusion : chroniqueurs, journalistes, monteurs, animateurs, programmateurs, responsables d'antenne, commerciaux.

> Statut : cadrage terminé, développement à démarrer à l'étape 00a de la [ROADMAP](docs/ROADMAP.md).

## Ce que fait le portail
- **Chroniques et infos** : dépôt, enregistrement au navigateur, contrôle audio, montage simple, validation, placement à l'heure voulue.
- **Grille et antenne** : semaine type, exceptions, conducteurs, planning, réservation du studio.
- **Musique** : bibliothèque, rotations, règles d'écart, horloges, part francophone.
- **Publicité** : campagnes, écrans, placement automatique, justificatifs. La facturation reste dans un outil externe.
- **Pilotage** : journal unique H24 et direct, statistiques, messages des auditeurs, relevés, archive, supervision.

Nom, logo et couleurs de la station se règlent dans l'interface.

## Écosystème
| Outil | Rôle | Lieu |
|---|---|---|
| AzuraCast | Diffusion H24 | Serveur distant |
| **AzuraPortail** | Préparation, planification, preuves | Même serveur |
| [AntennaLive](https://github.com/dockev03/AntennaLive) | Direct | Studio |
| [radio-encoder-recoder](https://github.com/dockev03/radio-encoder-recoder) | Encodage du direct | Studio |
| [OnAir-Desk](https://github.com/dockev03/OnAir-Desk) | Écran studio, prompteur, régie | Studio |

## Documentation
| Doc | Contenu |
|---|---|
| [ROADMAP](docs/ROADMAP.md) | Étapes dans l'ordre |
| [Fonctionnalités](docs/features/README.md) | Backlog par module |
| [ARCHITECTURE](docs/ARCHITECTURE.md) · [DATA](docs/DATA.md) | Composants, flux, modèle de données |
| [INTEGRATIONS](docs/INTEGRATIONS.md) | Liens avec les autres outils |
| [Contrat plugin](docs/api/plugin-azuracast.md) · [Contrat studio](docs/api/studio-v1.md) | API échangées |
| [SECURITY](docs/SECURITY.md) · [UI](docs/UI.md) | Droits, sécurité, écrans et thème |
| [DECISIONS](docs/DECISIONS.md) | ADR et questions ouvertes |
| [INSTALLATION](docs/INSTALLATION.md) | Debian, exploitation, script final |
| [GLOSSARY](docs/GLOSSARY.md) | Vocabulaire radio |

## Pour les assistants IA
Point d'entrée unique : [AGENTS.md](AGENTS.md). `CLAUDE.md`, `GEMINI.md` et `.github/copilot-instructions.md` y renvoient.

## Licence
À définir (QO-2).

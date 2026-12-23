# AzuraPortail

Portail web de gestion d'antenne, installé à côté d'AzuraCast. Chacun y fait son métier sans accéder à l'administration de la diffusion : chroniqueurs, journalistes, monteurs, animateurs, programmateurs, responsables d'antenne, commerciaux.

> Statut : socle technique en place (lot 0 de la [ROADMAP](docs/ROADMAP.md)), comptes et droits en place, aucune fonctionnalité métier pour l'instant.

## Développement
Prérequis : SDK .NET 10, Node 22.12 ou plus, Docker.

```bash
docker compose -f compose.dev.yml up -d
npm --prefix web ci
dotnet run --project src/AzuraPortail.Api -- migrate
dotnet run --project src/AzuraPortail.Api -- create-admin moi@example.test --station-name "Ma Radio" --time-zone Europe/Paris
dotnet run --project src/AzuraPortail.Api     # API : http://localhost:5080
DOTNET_ENVIRONMENT=Development dotnet run --project src/AzuraPortail.Worker  # traitements de fond, e-mails
npm --prefix web run dev                      # site : http://localhost:5173
```
`create-admin` affiche le lien pour choisir le mot de passe du premier admin. Ses droits s'appliquent dès qu'il a activé la double authentification, même en développement.

Boîte e-mail de test : http://localhost:8025. Simulateur AzuraCast : http://localhost:8081 ([commandes](docs/INTEGRATIONS.md#simulateur-azuracast)). Les tests .NET utilisent le PostgreSQL de `compose.dev.yml`, ou celui désigné par `TEST_POSTGRES`.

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

## Développement
En plus de .NET 10, Node 24 et Docker, **FFmpeg** (`ffmpeg`, `ffprobe`) doit être installé : le worker et les tests s'en servent pour les sons.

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

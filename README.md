<p align="center"><img src="docs/logo.svg" alt="Logo AzuraPortail" width="96"></p>

# AzuraPortail

Portail web de gestion d'antenne, installé à côté d'AzuraCast. Chacun y fait son métier sans accéder à l'administration de la diffusion : chroniqueurs, journalistes, monteurs, animateurs, programmateurs, responsables d'antenne, commerciaux.

> Statut : fonctionnalités des lots 0 à 11 en place, recette finale en cours ([recette](docs/RECETTE.md), [ROADMAP](docs/ROADMAP.md)). L'installation sur un Debian neuf est en place (`deploy/azuraportail.sh`, à essayer sur une vraie machine) ; `link` et la mise à jour du plugin restent à faire (12f).
>
> Projet indépendant, sans lien officiel avec AzuraCast.

**Vous utilisez le portail ?** Lisez les [guides par rôle](docs/guides/README.md). **Vous gérez le serveur ?** Lisez le [guide d'exploitation](docs/guides/exploitation.md).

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
Prérequis : SDK .NET 10, Node 24, Docker, et **FFmpeg** (`ffmpeg`, `ffprobe`), dont le worker et les tests se servent pour les sons.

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

## Documentation
| Doc | Contenu |
|---|---|
| [Guides](docs/guides/README.md) | Mode d'emploi par rôle et exploitation |
| [RECETTE](docs/RECETTE.md) · [Pannes](docs/RECETTE_PANNES.md) | Vérifications avant mise en service |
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
Copyright (C) 2026 Kevin Guilloud.

Logiciel libre sous [GNU AGPL, version 3 ou ultérieure](LICENSE), portail et plugin AzuraCast compris, sans aucune garantie. Composants tiers : [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). AzuraCast est un projet distinct, auquel AzuraPortail n'est pas affilié (ADR-71).

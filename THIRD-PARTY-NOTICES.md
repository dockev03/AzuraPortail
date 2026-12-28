# Composants tiers

AzuraPortail est distribué sous [GNU AGPL 3.0 ou ultérieure](LICENSE). Les composants ci-dessous gardent leur propre licence. Les textes sont dans [`licenses/`](licenses/). Versions exactes : `Directory.Packages.props` et `web/package-lock.json`. Relevé fait sur les métadonnées des paquets (décembre 2026).

## Côté serveur (dans l'image)

| Composant | Titulaire | Licence |
|---|---|---|
| Entity Framework Core, Microsoft.Extensions.* (dont EventLog) | Microsoft Corporation | [MIT](licenses/MIT.txt) |
| EFCore.NamingConventions | Shay Rojansky (2023) | [Apache-2.0](licenses/Apache-2.0.txt) |
| MailKit, MimeKit | .NET Foundation and Contributors | [MIT](licenses/MIT.txt) |
| Npgsql, Npgsql.EntityFrameworkCore.PostgreSQL | The Npgsql Development Team (2025) | [PostgreSQL](licenses/PostgreSQL.txt) |
| NSec.Cryptography | Klaus Hartke (2026) | [MIT](licenses/MIT.txt) |
| libsodium | Frank Denis (2013-2026) | [ISC](licenses/libsodium-LICENSE.txt) |
| SkiaSharp | Microsoft Corporation | [MIT](licenses/MIT.txt) ; Skia et ses dépendances : [notices](licenses/SkiaSharp-THIRD-PARTY-NOTICES.txt) |

## Côté navigateur (intégré au site)

| Composant | Titulaire | Licence |
|---|---|---|
| Svelte, SvelteKit | Svelte Contributors | [MIT](licenses/MIT.txt) |
| devalue | les contributeurs de devalue (2018-2019) | [MIT](licenses/MIT.txt) |
| esm-env | Benjamin McCann (2022) | [MIT](licenses/MIT.txt) |
| qrcode-generator | Kazuhiko Arase (2009) | [MIT](licenses/MIT.txt) |
| Lucide (icônes) | Lucide Icons and Contributors ; Cole Bemis pour les icônes issues de Feather | [ISC](licenses/ISC.txt) |
| Police Outfit (Fontsource) | The Outfit Project Authors (2021) | [OFL-1.1](licenses/OFL-1.1.txt) |

« QR Code » est une marque déposée de Denso Wave Incorporated.

## Programmes présents dans l'image ou à côté

- **FFmpeg** : paquet de la distribution de l'image, sous GPL. Lancé comme programme séparé, non lié au portail. Ses notices sont dans l'image (`/usr/share/doc/ffmpeg/copyright`) ; ses sources viennent des dépôts de paquets sources de la distribution (`apt-get source ffmpeg`).
- **.NET et système de base** : image `mcr.microsoft.com/dotnet/aspnet`, avec ses propres notices (`/usr/share/dotnet`, `/usr/share/doc`).
- **PostgreSQL** (image officielle) et **age** (outil de l'hôte) : utilisés tels quels, non redistribués par ce projet.
- **AzuraCast** : logiciel indépendant sous AGPL-3.0. AzuraPortail ne le modifie pas et n'en redistribue rien ; le plugin s'y charge.

## Outils de développement
Les dépendances de compilation et de test (xUnit, Vite, Vitest, Playwright, ESLint, PHPUnit…) ne sont pas livrées.

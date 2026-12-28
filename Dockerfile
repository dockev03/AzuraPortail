# syntax=docker/dockerfile:1
# Image unique : API (par défaut), worker (dotnet AzuraPortail.Worker.dll), site statique.

FROM node:24-alpine AS web
WORKDIR /src/web
COPY web/package.json web/package-lock.json ./
RUN npm ci --ignore-scripts
COPY web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/ src/
RUN dotnet publish src/AzuraPortail.Worker -c Release -o /app \
    && dotnet publish src/AzuraPortail.Api -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
# FFmpeg (paquet de la distribution, GPL) : lancé comme programme séparé, pour vérifier les sons.
# Le dossier des sons appartient à l'utilisateur non root : un volume neuf hérite de ce droit.
RUN apt-get update \
    && apt-get install -y --no-install-recommends ffmpeg \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /data/audio /data/archive \
    && chown $APP_UID /data/audio /data/archive
# L'antenne d'abord : le serveur est partagé avec AzuraCast. Au plus 768 Mo de tas .NET par processus
# (valeur en hexadécimal) ; au-delà, l'appel échoue au lieu de prendre la mémoire de l'antenne.
ENV DOTNET_GCHeapHardLimit=0x30000000
WORKDIR /app
COPY --from=build /app ./
COPY --from=web /src/web/build ./wwwroot
# Licence du portail et notices des composants livrés.
COPY LICENSE THIRD-PARTY-NOTICES.md ./
COPY licenses/ ./licenses/
# Fichiers d'installation et plugin AzuraCast : le script les reprend de l'image, à la même version.
COPY --chmod=755 deploy/azuraportail.sh ./deploy/
COPY deploy/compose.yml deploy/proxy.yml deploy/Caddyfile ./deploy/
COPY deploy/systemd/ ./deploy/systemd/
COPY --chmod=755 plugin/azuraportail/configure.sh ./plugin/azuraportail/
COPY plugin/azuraportail/events.php plugin/azuraportail/composer.json plugin/azuraportail/LICENSE ./plugin/azuraportail/
COPY plugin/azuraportail/src/ ./plugin/azuraportail/src/
COPY plugin/azuraportail/liquidsoap/ ./plugin/azuraportail/liquidsoap/
USER $APP_UID
EXPOSE 8080
ENTRYPOINT []
CMD ["dotnet", "AzuraPortail.Api.dll"]

# syntax=docker/dockerfile:1
# Image unique : API (par défaut), worker (dotnet AzuraPortail.Worker.dll), site statique.

FROM node:24-alpine@sha256:deb5d6677935319519001805859a80efb24b45a7e9e291f574809f3b938eba6f AS web
WORKDIR /src/web
COPY web/package.json web/package-lock.json ./
RUN npm ci --ignore-scripts
COPY web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:d50f6bd1a60bcc7a16eb0ea542e5663a7ddba5308a35f106c53e5c4465873831 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/ src/
RUN dotnet publish src/AzuraPortail.Worker -c Release -o /app \
    && dotnet publish src/AzuraPortail.Api -c Release -o /app

# Runtime .NET officiel, repris tel quel : Microsoft ne publie pas d'image .NET 10 sous Debian.
FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:482bca7e7729e4a3231f67968b91a9ae167943e8d9f1c9b3e8f4ec0216c3afeb AS dotnet

# FFmpeg doit venir d'une distribution qui le maintient : celui de Debian est suivi par son équipe de sécurité.
FROM debian:trixie-slim@sha256:faa19aad47c2bab02ff384beff2e98af8a452d6a089015a639b502e123d48979
# FFmpeg (paquet de la distribution, GPL) : lancé comme programme séparé, pour vérifier les sons.
# Le dossier des sons appartient à l'utilisateur non root : un volume neuf hérite de ce droit.
RUN apt-get update \
    && apt-get upgrade -y \
    && apt-get install -y --no-install-recommends ca-certificates ffmpeg libicu76 libssl3t64 tzdata \
    && rm -rf /var/lib/apt/lists/* \
    && useradd --uid 1654 --user-group --create-home app \
    && mkdir -p /data/audio /data/archive \
    && chown 1654 /data/audio /data/archive
COPY --from=dotnet /usr/share/dotnet /usr/share/dotnet
RUN ln -s /usr/share/dotnet/dotnet /usr/bin/dotnet
ENV APP_UID=1654 ASPNETCORE_HTTP_PORTS=8080 DOTNET_RUNNING_IN_CONTAINER=true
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

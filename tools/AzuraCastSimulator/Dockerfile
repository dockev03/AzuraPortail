# syntax=docker/dockerfile:1
# Simulateur AzuraCast, développement seulement. Contexte : la racine du dépôt.

FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/ src/
COPY tools/AzuraCastSimulator/ tools/AzuraCastSimulator/
RUN dotnet publish tools/AzuraCastSimulator -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:11.0@sha256:7307feb1b08419ff3d001b9f0280fbc090f5ec31f8de3caddac5b460e9e284a9
WORKDIR /app
COPY --from=build /app ./
USER $APP_UID
EXPOSE 8080
CMD ["dotnet", "AzuraCastSimulator.dll"]

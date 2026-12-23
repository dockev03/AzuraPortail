# syntax=docker/dockerfile:1
# Simulateur AzuraCast, développement seulement. Contexte : la racine du dépôt.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/ src/
COPY tools/AzuraCastSimulator/ tools/AzuraCastSimulator/
RUN dotnet publish tools/AzuraCastSimulator -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app ./
USER $APP_UID
EXPOSE 8080
CMD ["dotnet", "AzuraCastSimulator.dll"]

# syntax=docker/dockerfile:1
# Simulateur AzuraCast, développement seulement. Contexte : la racine du dépôt.

FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:d50f6bd1a60bcc7a16eb0ea542e5663a7ddba5308a35f106c53e5c4465873831 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/ src/
COPY tools/AzuraCastSimulator/ tools/AzuraCastSimulator/
RUN dotnet publish tools/AzuraCastSimulator -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:482bca7e7729e4a3231f67968b91a9ae167943e8d9f1c9b3e8f4ec0216c3afeb
WORKDIR /app
COPY --from=build /app ./
USER $APP_UID
EXPOSE 8080
CMD ["dotnet", "AzuraCastSimulator.dll"]

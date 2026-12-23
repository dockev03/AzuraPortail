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
WORKDIR /app
COPY --from=build /app ./
COPY --from=web /src/web/build ./wwwroot
USER $APP_UID
EXPOSE 8080
ENTRYPOINT []
CMD ["dotnet", "AzuraPortail.Api.dll"]

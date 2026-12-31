# syntax=docker/dockerfile:1
# Ruentis API image. Build context: repository root.
#   docker build -f docker/api.Dockerfile -t audorix/ruentis-api:dev .
# The same image serves HTTP (default) or applies migrations: `... audorix/ruentis-api:dev migrate`.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first so dependency layers are cached independently of source edits.
COPY .editorconfig global.json Directory.Build.props Directory.Packages.props ./
COPY src/Core/Audorix.Ruentis.Domain/Audorix.Ruentis.Domain.csproj src/Core/Audorix.Ruentis.Domain/
COPY src/Core/Audorix.Ruentis.Application/Audorix.Ruentis.Application.csproj src/Core/Audorix.Ruentis.Application/
COPY src/Core/Audorix.Ruentis.Contracts/Audorix.Ruentis.Contracts.csproj src/Core/Audorix.Ruentis.Contracts/
COPY src/Infrastructure/Audorix.Ruentis.Infrastructure/Audorix.Ruentis.Infrastructure.csproj src/Infrastructure/Audorix.Ruentis.Infrastructure/
COPY src/Infrastructure/Audorix.Ruentis.PhonePush/Audorix.Ruentis.PhonePush.csproj src/Infrastructure/Audorix.Ruentis.PhonePush/
COPY src/Infrastructure/Audorix.Ruentis.Persistence.Sqlite/Audorix.Ruentis.Persistence.Sqlite.csproj src/Infrastructure/Audorix.Ruentis.Persistence.Sqlite/
COPY src/Infrastructure/Audorix.Ruentis.Persistence.PostgreSql/Audorix.Ruentis.Persistence.PostgreSql.csproj src/Infrastructure/Audorix.Ruentis.Persistence.PostgreSql/
COPY src/Api/Audorix.Ruentis.Api/Audorix.Ruentis.Api.csproj src/Api/Audorix.Ruentis.Api/
COPY src/Api/Audorix.Ruentis.FormerName/Audorix.Ruentis.FormerName.csproj src/Api/Audorix.Ruentis.FormerName/
COPY src/Api/Audorix.Ruentis.Modules/Audorix.Ruentis.Modules.csproj src/Api/Audorix.Ruentis.Modules/
RUN dotnet restore src/Api/Audorix.Ruentis.Api/Audorix.Ruentis.Api.csproj

COPY src/ src/
RUN dotnet publish src/Api/Audorix.Ruentis.Api/Audorix.Ruentis.Api.csproj \
    --configuration Release --no-restore --output /app/publish -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
LABEL org.opencontainers.image.title="Ruentis API" \
      org.opencontainers.image.description="Self-hosted team and customer chat: the server" \
      org.opencontainers.image.vendor="Audorix" \
      org.opencontainers.image.source="https://github.com/Audorix/Ruentis"
WORKDIR /app

# /app/data holds the SQLite database in the SQLite profile; mount a volume there.
RUN mkdir -p /app/data && chown "$APP_UID" /app/data

COPY --from=build /app/publish .

ENV ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
EXPOSE 8080
USER $APP_UID

ENTRYPOINT ["dotnet", "Audorix.Ruentis.Api.dll"]

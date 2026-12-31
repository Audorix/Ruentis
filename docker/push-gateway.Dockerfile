# syntax=docker/dockerfile:1
# The push gateway (docs/push-gateway.md). Audorix runs it; customers' servers do not need it. Build context: repository root.
#   docker build -f docker/push-gateway.Dockerfile -t ruentis-push-gateway .

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first so dependency layers are cached independently of source edits.
COPY .editorconfig global.json Directory.Build.props Directory.Packages.props ./
COPY src/Core/Audorix.Ruentis.Domain/Audorix.Ruentis.Domain.csproj src/Core/Audorix.Ruentis.Domain/
COPY src/Core/Audorix.Ruentis.Application/Audorix.Ruentis.Application.csproj src/Core/Audorix.Ruentis.Application/
COPY src/Infrastructure/Audorix.Ruentis.PhonePush/Audorix.Ruentis.PhonePush.csproj src/Infrastructure/Audorix.Ruentis.PhonePush/
COPY src/Gateway/Audorix.Ruentis.PushGateway/Audorix.Ruentis.PushGateway.csproj src/Gateway/Audorix.Ruentis.PushGateway/
RUN dotnet restore src/Gateway/Audorix.Ruentis.PushGateway/Audorix.Ruentis.PushGateway.csproj

COPY src/ src/
RUN dotnet publish src/Gateway/Audorix.Ruentis.PushGateway/Audorix.Ruentis.PushGateway.csproj \
    --configuration Release --no-restore --output /app/publish -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
LABEL org.opencontainers.image.title="Ruentis push gateway" \
      org.opencontainers.image.description="Passes notifications from Ruentis servers to Google and Apple" \
      org.opencontainers.image.vendor="Audorix" \
      org.opencontainers.image.source="https://github.com/Audorix/Ruentis"
WORKDIR /app

# The registered servers; mount a volume there.
RUN mkdir -p /app/data && chown "$APP_UID" /app/data

COPY --from=build /app/publish .

ENV ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
EXPOSE 8080
USER $APP_UID

ENTRYPOINT ["dotnet", "Audorix.Ruentis.PushGateway.dll"]

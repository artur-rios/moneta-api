# syntax=docker/dockerfile:1

# Build stage: publishes the server. The sdk and aspnet tags are pinned to an exact patch and digest, so a rebuild
# gets the same toolchain and runtime until someone (or Renovate) bumps them on purpose. global.json is not copied
# in: the SDK the image carries is the one it builds with.
FROM mcr.microsoft.com/dotnet/sdk:10.0.405@sha256:e180aaae898a345ae78ff75c972c67f5ab4ea94c20587f57f0ac11aa8a04b08a AS build
WORKDIR /source

# Central package management and the shared build settings: restore cannot evaluate a project without them. Copied
# with the project files, before the sources, so a source-only change keeps the restore layer.
COPY Directory.Packages.props Directory.Build.shared.props ./
COPY src/Directory.Build.props src/

COPY src/Presentation/ArturRios.Moneta.WebApi/ArturRios.Moneta.WebApi.csproj src/Presentation/ArturRios.Moneta.WebApi/
COPY src/Application/ArturRios.Moneta.Command/ArturRios.Moneta.Command.csproj src/Application/ArturRios.Moneta.Command/
COPY src/Application/ArturRios.Moneta.Query/ArturRios.Moneta.Query.csproj src/Application/ArturRios.Moneta.Query/
COPY src/Application/ArturRios.Moneta.Shared/ArturRios.Moneta.Shared.csproj src/Application/ArturRios.Moneta.Shared/
COPY src/Domain/ArturRios.Moneta.Domain/ArturRios.Moneta.Domain.csproj src/Domain/ArturRios.Moneta.Domain/
COPY src/Infrastructure/ArturRios.Moneta.Data/ArturRios.Moneta.Data.csproj src/Infrastructure/ArturRios.Moneta.Data/
COPY src/Infrastructure/ArturRios.Moneta.Infrastructure/ArturRios.Moneta.Infrastructure.csproj src/Infrastructure/ArturRios.Moneta.Infrastructure/
RUN dotnet restore src/Presentation/ArturRios.Moneta.WebApi/ArturRios.Moneta.WebApi.csproj

COPY src/ src/

RUN dotnet publish src/Presentation/ArturRios.Moneta.WebApi/ArturRios.Moneta.WebApi.csproj \
        --configuration Release --no-restore --output /app

# Runtime stage. The server applies its own migrations (`--migrate`), so the runtime image needs no SDK and no
# migrations bundle.
FROM mcr.microsoft.com/dotnet/aspnet:10.0.16@sha256:58897b6b156e7c62003bc29d3c7f6d1f203e29d018fa30dbe7f2bc9d4bf3e065 AS final
WORKDIR /app

# curl is for the container health check alone: the runtime image ships neither curl nor wget, and without one Compose
# cannot tell a started container from a ready one.
RUN apt-get update \
    && apt-get install --yes --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app .
COPY docker/entrypoint.sh /usr/local/bin/entrypoint.sh
RUN chmod +x /usr/local/bin/entrypoint.sh

# The log files (MONETA_LOG_PATH) are the only place the server writes, so the container drops to the image's non-root
# user once they belong to it.
ENV MONETA_LOG_PATH=/app/logs
RUN mkdir -p /app/logs && chown -R $APP_UID:$APP_UID /app/logs
USER $APP_UID

# Two ports, two audiences. 8080 is the API, the one a reverse proxy forwards to. 9464 is the private metrics port
# (MONETA_METRICS_PORT): /metrics and /internal/health are answered only when the connection arrived on it, decided by
# the socket's local port rather than the Host header, which any caller can set. Prometheus reaches it over the
# private network it shares with the container; it is never published. Moving MONETA_METRICS_PORT means moving it
# here too, or Kestrel never listens where the endpoints wait.
ENV ASPNETCORE_HTTP_PORTS=8080;9464
EXPOSE 8080 9464

HEALTHCHECK --interval=30s --timeout=5s --start-period=30s --retries=3 \
    CMD curl --fail --silent --output /dev/null http://localhost:8080/healthcheck || exit 1

ENTRYPOINT ["/usr/local/bin/entrypoint.sh"]
CMD ["dotnet", "ArturRios.Moneta.WebApi.dll"]

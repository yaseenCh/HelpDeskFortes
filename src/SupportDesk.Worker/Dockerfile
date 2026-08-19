# Multi-stage build for SupportDesk.Worker. Build from the repository root:
#   docker build -f src/SupportDesk.Worker/Dockerfile -t supportdesk-worker .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Optional extra root CA for builds behind TLS-inspecting corporate proxies:
#   docker build --secret id=extra_ca,src=/path/to/ca.pem ...
RUN --mount=type=secret,id=extra_ca,required=false \
    if [ -s /run/secrets/extra_ca ]; then \
        cp /run/secrets/extra_ca /usr/local/share/ca-certificates/extra-ca.crt \
        && update-ca-certificates; \
    fi

COPY Directory.Build.props ./
COPY src/SupportDesk.Domain/SupportDesk.Domain.csproj src/SupportDesk.Domain/
COPY src/SupportDesk.Application/SupportDesk.Application.csproj src/SupportDesk.Application/
COPY src/SupportDesk.Infrastructure/SupportDesk.Infrastructure.csproj src/SupportDesk.Infrastructure/
COPY src/SupportDesk.Worker/SupportDesk.Worker.csproj src/SupportDesk.Worker/
RUN dotnet restore src/SupportDesk.Worker/SupportDesk.Worker.csproj

COPY src/ src/
RUN dotnet publish src/SupportDesk.Worker/SupportDesk.Worker.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app

# Run as the non-root user provided by the base image.
RUN mkdir -p /app/data && chown -R $APP_UID /app/data
USER $APP_UID

COPY --from=build /app/publish .

# Liveness: the worker updates its heartbeat in the database; the web /health/ready
# endpoint surfaces it. In-container we just verify the process is alive.
HEALTHCHECK --interval=60s --timeout=5s --start-period=40s --retries=3 \
  CMD pidof dotnet || exit 1

ENTRYPOINT ["dotnet", "SupportDesk.Worker.dll"]

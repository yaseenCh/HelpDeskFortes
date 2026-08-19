# Multi-stage build for SupportDesk.Web. Build from the repository root:
#   docker build -f src/SupportDesk.Web/Dockerfile -t supportdesk-web .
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
COPY src/SupportDesk.Web/SupportDesk.Web.csproj src/SupportDesk.Web/
RUN dotnet restore src/SupportDesk.Web/SupportDesk.Web.csproj

COPY src/ src/
RUN dotnet publish src/SupportDesk.Web/SupportDesk.Web.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# curl is used by the container health check.
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

# Run as the non-root user provided by the base image.
RUN mkdir -p /app/data && chown -R $APP_UID /app/data
USER $APP_UID

COPY --from=build /app/publish .

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=5s --start-period=40s --retries=3 \
  CMD curl -fsS http://localhost:8080/health/live || exit 1

ENTRYPOINT ["dotnet", "SupportDesk.Web.dll"]

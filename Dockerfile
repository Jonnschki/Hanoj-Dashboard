# Web-Version des Life Dashboards (src/LifeDashboard.Web) für den eigenen Server. Siehe docs/WEB.md.
# Gebaut wird nur das Web-Projekt mit Core und Infrastructure, nicht die MAUI-App.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# global.json fixiert das SDK der Windows-Entwicklung (inkl. MAUI); im Container reicht das SDK des Images.
COPY Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/LifeDashboard.Core/LifeDashboard.Core.csproj src/LifeDashboard.Core/
COPY src/LifeDashboard.Infrastructure/LifeDashboard.Infrastructure.csproj src/LifeDashboard.Infrastructure/
COPY src/LifeDashboard.Web/LifeDashboard.Web.csproj src/LifeDashboard.Web/
RUN dotnet restore src/LifeDashboard.Web/LifeDashboard.Web.csproj

COPY src/LifeDashboard.Core/ src/LifeDashboard.Core/
COPY src/LifeDashboard.Infrastructure/ src/LifeDashboard.Infrastructure/
# Gemeinsame Dienste, die das Web-Projekt aus der App verlinkt (SyncCoordinator, NewsCoordinator, DigestService)
COPY src/LifeDashboard.App/Services/ src/LifeDashboard.App/Services/
COPY src/LifeDashboard.Web/ src/LifeDashboard.Web/
RUN dotnet publish src/LifeDashboard.Web/LifeDashboard.Web.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# Datenordner (SQLite, verschlüsselte Tokens, Schlüssel) gehört dem App-Benutzer des Images (kein root).
RUN mkdir -p /data && chown "$APP_UID" /data
ENV TZ=Europe/Vienna \
    ASPNETCORE_HTTP_PORTS=8080 \
    Web__DataDirectory=/data \
    DOTNET_gcServer=0

COPY --from=build /app ./
USER $APP_UID
EXPOSE 8080
VOLUME ["/data"]

HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 \
    CMD bash -c 'exec 3<>/dev/tcp/127.0.0.1/8080 && printf "GET /health HTTP/1.0\r\nHost: localhost\r\n\r\n" >&3 && grep -q "^ok" <&3' || exit 1

ENTRYPOINT ["dotnet", "LifeDashboard.Web.dll"]

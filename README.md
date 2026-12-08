# Hanoj-Dashboard · Life Dashboard

Persönliches Dashboard als **Web-App** (`src/LifeDashboard.Web`, Blazor) auf dem eigenen Server, am Handy als
Home-Bildschirm-App mit Push: Termine aus Outlook und Google, Spiegelung zwischen den eigenen Kalendern, ICS-Abos,
Tages-Digest mit Märkten und Schlagzeilen, Sport aus Strava (gesperrt, bis Strava verbunden ist).

> Die frühere **Windows-App (.NET MAUI)** wird nicht mehr weiterentwickelt. Sie liegt eingefroren unter
> [`archiv/`](archiv/README.md) und wird weder gebaut noch geändert.

## Web-Version (eigener Server, Browser und Handy)
Eigener Docker-Stack mit HTTPS-Proxy auf **Port 8443**: daheim `https://192.168.0.10:8443`, überall über Tailscale als
eigenes Gerät `https://dashboard.tailnet-name.ts.net` (ohne Port, echtes Zertifikat). Völlig getrennt von anderen Apps auf dem Server.

👉 **[Web-Version: Einrichtung und Betrieb](docs/WEB.md)**

Kurzfassung Server (`/opt/dashboard`):
```bash
git clone https://github.com/Jonnschki/Hanoj-Dashboard.git /opt/dashboard && cd /opt/dashboard
./deploy/setup-env.sh "192.168.0.10, server.local" https://server.local:8443
nano .env                          # App-Registrierungen eintragen
./deploy/set-password.sh           # Admin-Konto (E-Mail + Passwort)
docker compose up -d --build --wait
sudo ufw allow 8443/tcp comment 'Life Dashboard'
./deploy/setup-tailscale.sh        # eigenes Gerät "dashboard" im Tailnet, feste Login-Adresse
./deploy/export-ca.sh              # Root-Zertifikat für den Zugriff im Heimnetz
```
Lokal: `Copy-Item .env.example .env`, dann `docker compose up -d --build --wait` → `https://localhost:8443`.
Updates: `./deploy/update.sh` (sichert vorher). Nie gleichzeitig mit der Gutachten-App bauen (RAM).

## Entwickeln (Windows)
```bash
dotnet build LifeDashboard.slnx
dotnet test LifeDashboard.slnx
```

## Features
| # | Feature | Stand |
|---|---|---|
| F1 | Kalender-Sync Outlook ↔ Google (Spiegelung zwischen eigenen Kalendern) | ✅ (Login über Einstellungen → Konten) |
| F2 | Fremde Kalender (Kunden, Partner) **read-only** einblenden | ICS-Abo ✅ |
| F3 | Strava → Kalender, Sport-Auswertungen | ✅ (braucht Strava-Abo, sonst gesperrt) |
| F4 | On-Demand-Refresh mit Fortschritt, Protokoll und Verlauf | ✅ |
| F5 | Export Excel/CSV (Termine, Sport, Sync-Protokoll) | ✅ |
| F6 | Daily Digest mit Push zu festen Uhrzeiten | ✅ |
| F7 | Dashboard mit Kacheln, Home-Bildschirm-App (PWA) | ✅ |
| F8 | Börse live (ATX, DAX, Euro Stoxx, US, Devisen; Yahoo + Finnhub-Fallback) | ✅ |
| F9 | Schlagzeilen aus Qualitätsmedien AT/DE/EU, nach Relevanz | ✅ |

## Dokumentation
- [Web-Version (Server, Docker, Backup)](docs/WEB.md)
- [Architektur](docs/ARCHITECTURE.md)
- [Sync-Design (Regeln, Ledger, Ablauf)](docs/SYNC_DESIGN.md)
- [Roadmap](docs/ROADMAP.md)
- [CLAUDE.md](CLAUDE.md): Regeln für die Arbeit mit Claude Code

## Sicherheit
Es gibt keine Secrets im Repo. Werte in der `.env` auf dem Server (gitignored, Vorlage `.env.example`), Tokens und
Zugangsdaten verschlüsselt in `/data/secrets.dat` (siehe [docs/WEB.md](docs/WEB.md#sicherheit)). Fremde Kalender sind
technisch read-only.

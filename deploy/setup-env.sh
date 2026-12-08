#!/usr/bin/env bash
# Erzeugt die .env für den Server (siehe docs/WEB.md).
#
#   ./deploy/setup-env.sh "192.168.0.10, server.local" https://server.local:8443
#
# Die feste Adresse für Konto-Logins setzt danach deploy/setup-tailscale.sh (https://dashboard.<tailnet>.ts.net).
#
# Bricht ab, wenn schon eine .env existiert (bestehende Werte nie überschreiben).
set -euo pipefail

cd "$(dirname "$0")/.."

if [[ -e .env ]]; then
  echo ".env existiert bereits – nichts geändert. (Zum Neuanlegen vorher sichern und löschen.)" >&2
  exit 1
fi

names="${1:-}"
public="${2:-}"
if [[ -z "$names" ]]; then
  read -r -p "Adressen des Servers, kommagetrennt (IP, .local-Name, Tailscale-Name): " names
fi
names="$(echo "$names" | tr -s ' ' | sed 's/^ //; s/ $//')"
for n in $(echo "$names" | tr ',' ' '); do
  if [[ ! "$n" =~ ^[A-Za-z0-9.-]+$ ]]; then
    echo "Ungültige Adresse: $n" >&2
    exit 2
  fi
done

if [[ -z "$public" ]]; then
  # Vorschlag: erster Name mit ".ts.net" (Tailscale), sonst der erste Name
  suggestion="$(echo "$names" | tr ',' '\n' | tr -d ' ' | grep -m1 '\.ts\.net$' || echo "$names" | cut -d, -f1 | tr -d ' ')"
  read -r -p "Feste Adresse für Konto-Logins [https://$suggestion:8443]: " public
  public="${public:-https://$suggestion:8443}"
fi
if [[ ! "$public" =~ ^https://[A-Za-z0-9.-]+(:[0-9]+)?$ ]]; then
  echo "Ungültige Adresse für Konto-Logins: $public (erwartet z. B. https://name.ts.net:8443)" >&2
  exit 2
fi

umask 077
cat > .env <<EOF
# Server-Konfiguration – erzeugt am $(date '+%F %T') von deploy/setup-env.sh.
# Enthält Secrets: nie committen, Kopie getrennt vom Server aufbewahren.

SERVER_NAMES=$names
PUBLIC_BASE_URL=$public
CADDY_TLS=internal
PROXY_HTTPS_PORT=8443
APP_LOCAL_PORT=8090

# Admin-Konto (E-Mail + Passwort: ./deploy/set-password.sh). Weitere Benutzer registrieren sich selbst.
ADMIN_EMAIL=
DASHBOARD_PASSWORD_HASH=

DEMO_MODE=false

# App-Registrierungen (docs/WEB.md, "Konten verbinden")
MICROSOFT_CLIENT_ID=
MICROSOFT_CLIENT_SECRET=
MICROSOFT_TENANT_ID=common
GOOGLE_CLIENT_ID=
GOOGLE_CLIENT_SECRET=
STRAVA_CLIENT_ID=
STRAVA_CLIENT_SECRET=
FINNHUB_API_KEY=

# E-Mail-Bot: eigenes Postfach nur für den Bot (docs/WEB.md, "E-Mail-Bot")
MAIL_HOST=smtp.gmail.com
MAIL_PORT=587
MAIL_USER=
MAIL_PASSWORD=
MAIL_FROM_NAME=Life Dashboard

# Datensicherung (idealerweise auf einer zweiten Platte)
BACKUP_DIR=/srv/dashboard-backup
BACKUP_TIME=03:15
BACKUP_KEEP_DAYS=14
EOF

echo ".env angelegt (nur für den Besitzer lesbar)."
echo "Nächste Schritte: App-Registrierungen eintragen (nano .env), dann ./deploy/set-password.sh"

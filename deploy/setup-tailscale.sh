#!/usr/bin/env bash
# Richtet den Tailscale-Dienst ein: die App bekommt ein eigenes Gerät im Tailnet und ist unterwegs unter
# https://dashboard.<tailnet>.ts.net erreichbar, ohne Port und mit echtem Zertifikat von Tailscale.
# Diese Adresse wird auch die feste Adresse für die Konto-Logins (PUBLIC_BASE_URL). Siehe docs/WEB.md.
#
#   ./deploy/setup-tailscale.sh               Gerätename "dashboard"
#   ./deploy/setup-tailscale.sh anderer-name
#
# Vorher in der Tailscale-Verwaltung: HTTPS-Zertifikate einschalten und einen Auth-Key erzeugen.
# Der Key wird verdeckt abgefragt und nur für die erste Anmeldung verwendet, nicht gespeichert.
# Kann erneut laufen (ergänzt dann nur fehlende Adressen in der .env).
set -euo pipefail

cd "$(dirname "$0")/.."

if [[ ! -f .env ]]; then
  echo "Keine .env – zuerst ./deploy/setup-env.sh ausführen." >&2
  exit 1
fi

name="${1:-dashboard}"
if [[ ! "$name" =~ ^[a-z0-9]([a-z0-9-]*[a-z0-9])?$ ]]; then
  echo "Ungültiger Gerätename: $name (nur Kleinbuchstaben, Ziffern, Bindestrich)." >&2
  exit 2
fi

get_env() { grep -m1 "^$1=" .env | cut -d= -f2- || true; }
set_env() {
  if grep -q "^$1=" .env; then
    sed -i "s|^$1=.*|$1=$2|" .env
  else
    echo "$1=$2" >> .env
  fi
}

if docker compose --profile tailscale ps --status running --services 2>/dev/null | grep -qx tailscale; then
  echo "== Tailscale-Dienst läuft bereits"
else
  read -r -s -p "Auth-Key aus der Tailscale-Verwaltung (tskey-auth-…): " key; echo
  if [[ ! "$key" =~ ^tskey-auth-[A-Za-z0-9_-]+$ ]]; then
    echo "Das sieht nicht wie ein Auth-Key aus (tskey-auth-…). Nichts geändert." >&2
    exit 2
  fi
  set_env TS_HOSTNAME "$name"
  profiles="$(get_env COMPOSE_PROFILES)"
  if [[ ",$profiles," != *",tailscale,"* ]]; then
    set_env COMPOSE_PROFILES "${profiles:+$profiles,}tailscale"
  fi
  echo "== Tailscale-Dienst starten"
  # Key nur über die Umgebung dieses Aufrufs, nicht in die .env
  TS_AUTHKEY="$key" docker compose up -d tailscale
  unset key
fi

echo "== Warte auf die Anmeldung im Tailnet"
dns=""
for _ in $(seq 1 30); do
  dns="$(docker compose exec -T tailscale tailscale status --json --peers=false 2>/dev/null \
    | sed -n 's/^ *"DNSName": *"\([^"]*\)".*/\1/p' | head -1)"
  dns="${dns%.}"
  [[ -n "$dns" ]] && break
  sleep 2
done
if [[ -z "$dns" ]]; then
  echo "Keine Adresse im Tailnet erhalten. Protokoll: docker compose logs tailscale" >&2
  exit 1
fi
echo "Adresse im Tailnet: $dns"

names="$(get_env SERVER_NAMES)"
if ! echo "$names" | tr ',' '\n' | tr -d ' ' | grep -qx "$dns"; then
  set_env SERVER_NAMES "${names:+$names, }$dns"
fi
# Konto-Logins (OAuth-Rückleitung) laufen ab jetzt über diese Adresse
set_env PUBLIC_BASE_URL "https://$dns"

echo "== Proxy und App mit den neuen Adressen starten"
docker compose up -d --wait

echo
echo "Fertig: https://$dns"
echo "In der Tailscale-Verwaltung beim Gerät \"$name\" noch \"Disable key expiry\" wählen."
echo "Rückleitungsadressen bei Microsoft, Google und Strava: https://$dns/konten/<anbieter>/callback (docs/WEB.md)."

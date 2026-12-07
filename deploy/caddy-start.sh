#!/bin/sh
# Startet den HTTPS-Proxy (Dienst "proxy", siehe docker-compose.yml).
#
# Browser schicken beim Aufruf über eine IP-Adresse (https://192.168.0.10:8443) keinen Servernamen (SNI)
# mit. Caddy kann das Zertifikat dann nicht über den Namen wählen und – im Container – auch nicht
# über die Ziel-IP, weil es nur die Container-IP sieht. Darum: CADDY_DEFAULT_SNI = erste IP-Adresse
# aus SERVER_NAMES (ohne IP: erster Name).
set -eu

first_ip=""
first_name=""
for name in $(echo "${SERVER_NAMES:-localhost}" | tr ',' ' '); do
  [ -z "$first_name" ] && first_name="$name"
  if [ -z "$first_ip" ] && echo "$name" | grep -Eq '^[0-9]+(\.[0-9]+){3}$'; then
    first_ip="$name"
  fi
done
export CADDY_DEFAULT_SNI="${first_ip:-${first_name:-localhost}}"

exec caddy run --config /etc/caddy/Caddyfile --adapter caddyfile

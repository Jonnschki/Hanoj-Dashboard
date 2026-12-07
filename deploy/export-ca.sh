#!/usr/bin/env bash
# Exportiert das Root-Zertifikat der eigenen Zertifizierungsstelle des Proxys (CADDY_TLS=internal).
# Es wird einmal auf jedem eigenen Gerät (PC, iPhone) als vertrauenswürdig installiert, danach zeigt
# der Browser keine Warnung mehr (siehe docs/WEB.md). Es ist ein anderes als das der Gutachten-App.
#
#   ./deploy/export-ca.sh            → ./dashboard-root.crt
set -euo pipefail

cd "$(dirname "$0")/.."
out="${1:-dashboard-root.crt}"

# Caddy legt die Zertifizierungsstelle beim Start an
if ! docker compose exec -T proxy test -f /data/caddy/pki/authorities/local/root.crt; then
  echo "Noch kein Root-Zertifikat vorhanden. Läuft der Proxy? (docker compose ps)" >&2
  exit 1
fi
docker compose exec -T proxy cat /data/caddy/pki/authorities/local/root.crt > "$out"
echo "Root-Zertifikat gespeichert: $out"
openssl x509 -in "$out" -noout -subject -enddate -fingerprint -sha256 2>/dev/null || true
echo "Windows (als Administrator): certutil -addstore -f Root $out"

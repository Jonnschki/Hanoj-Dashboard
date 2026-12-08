#!/usr/bin/env bash
# Übernimmt einmalig die Datenbank der Windows-App (Einstellungen, Sync-Ledger, Lauf-Historie) in die Web-App.
# Tokens und ICS-Links liegen in Windows im sicheren Speicher und lassen sich nicht übertragen:
# Konten danach in der Web-App neu verbinden, ICS-Abos neu eintragen.
#
#   ./deploy/import-db.sh ~/lifedashboard.db3
#
# Danach die Windows-App nicht mehr synchronisieren lassen (sonst zwei Ledger → doppelte Termine).
set -euo pipefail

cd "$(dirname "$0")/.."

src="${1:-}"
if [[ -z "$src" || ! -f "$src" ]]; then
  echo "Aufruf: ./deploy/import-db.sh <Pfad zur lifedashboard.db3 der Windows-App>" >&2
  exit 1
fi
src="$(realpath "$src")"

if docker compose run --rm --no-deps -T --entrypoint sh app -c "test -f /data/accounts.json"; then
  echo "Seit den Benutzerkonten nicht mehr möglich: Die Daten liegen je Konto unter /data/users/<id>/." >&2
  echo "Der Import war nur für den Umstieg von der Windows-App gedacht." >&2
  exit 1
fi

echo "== App stoppen"
docker compose stop app

echo "== Datenbank übernehmen (bisherige wird als lifedashboard.db3.vor-import aufgehoben)"
docker compose run --rm --no-deps -T --user root --entrypoint sh -v "$src:/import.db3:ro" app -c '
  set -e
  if [ -f /data/lifedashboard.db3 ]; then cp /data/lifedashboard.db3 /data/lifedashboard.db3.vor-import; fi
  rm -f /data/lifedashboard.db3-wal /data/lifedashboard.db3-shm
  cp /import.db3 /data/lifedashboard.db3
  chown "$APP_UID" /data/lifedashboard.db3
'

echo "== App starten"
docker compose up -d --wait app
echo "Fertig. Jetzt in der Web-App unter Einstellungen die Konten verbinden und ICS-Abos neu eintragen."

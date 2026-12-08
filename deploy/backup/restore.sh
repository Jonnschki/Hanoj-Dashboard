#!/usr/bin/env bash
# Stellt eine Sicherung wieder her (Konten, Daten je Konto, Tokens, Schlüssel). Die App muss dabei gestoppt sein:
#   docker compose stop app
#   docker compose exec backup restore.sh dashboard-2026-12-07_0315.tar.gz
#   docker compose start app
# Funktioniert auch mit Sicherungen aus der Zeit vor den Benutzerkonten (die App übernimmt die Daten beim Start
# wieder ins Admin-Konto, siehe docs/WEB.md). Die Zertifizierungsstelle (caddy-pki) wird nicht automatisch
# zurückgespielt.
set -euo pipefail

root="${BACKUP_ROOT:-/backups}"
name="${1:-}"
if [[ -z "$name" || "$name" == "--list" ]]; then
  ls -lh "$root"/dashboard-*.tar.gz 2>/dev/null || echo "Keine Sicherungen in $root."
  exit 0
fi

file="$root/$(basename "$name")"
if [[ ! -f "$file" ]]; then
  echo "Nicht gefunden: $file" >&2
  exit 1
fi

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
tar -xzf "$file" -C "$work"
src="$work/dashboard"

# Bisherigen Stand aufheben, falls etwas schiefgeht.
keep="/data/vor-restore-$(date '+%Y%m%d_%H%M%S')"
mkdir -p "$keep"
for item in lifedashboard.db3 lifedashboard.db3-wal lifedashboard.db3-shm secrets.dat keys accounts.json users mail-log.db3 mail-log.db3-wal mail-log.db3-shm; do
  [[ -e "/data/$item" ]] && mv "/data/$item" "$keep/"
done

for item in lifedashboard.db3 secrets.dat accounts.json mail-log.db3; do
  [[ -f "$src/$item" ]] && cp "$src/$item" /data/
done
[[ -d "$src/keys" ]] && cp -r "$src/keys" /data/
[[ -d "$src/users" ]] && cp -r "$src/users" /data/

# Dateien gehören dem App-Benutzer des Images (UID 1654).
chown -R 1654:1654 /data
echo "Wiederhergestellt aus $file. Bisheriger Stand liegt in $keep."

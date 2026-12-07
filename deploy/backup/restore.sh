#!/usr/bin/env bash
# Stellt eine Sicherung wieder her (Datenbank, Tokens, Schlüssel). Die App muss dabei gestoppt sein:
#   docker compose stop app
#   docker compose exec backup restore.sh dashboard-2026-12-07_0315.tar.gz
#   docker compose start app
# Die Zertifizierungsstelle (caddy-pki) wird nicht automatisch zurückgespielt, siehe docs/WEB.md.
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
for item in lifedashboard.db3 lifedashboard.db3-wal lifedashboard.db3-shm secrets.dat keys; do
  [[ -e "/data/$item" ]] && mv "/data/$item" "$keep/"
done

[[ -f "$src/lifedashboard.db3" ]] && cp "$src/lifedashboard.db3" /data/
[[ -f "$src/secrets.dat" ]] && cp "$src/secrets.dat" /data/
[[ -d "$src/keys" ]] && cp -r "$src/keys" /data/

# Dateien gehören dem App-Benutzer des Images (UID 1654).
chown -R 1654:1654 /data
echo "Wiederhergestellt aus $file. Bisheriger Stand liegt in $keep."

#!/usr/bin/env bash
# Sichert das Life Dashboard in eine Datei dashboard-JJJJ-MM-TT_HHMM.tar.gz in BACKUP_ROOT:
#   lifedashboard.db3  konsistente Kopie (sqlite3 .backup, auch während die App läuft)
#   secrets.dat, keys/ verschlüsselte Tokens/ICS-Links und die Schlüssel dazu (ohne Schlüssel unbrauchbar)
#   caddy-pki/         Zertifizierungsstelle des Proxys (sonst nach Totalausfall neues Root-Zertifikat auf allen Geräten)
# Alte Sicherungen werden nach BACKUP_KEEP_DAYS Tagen gelöscht.
set -euo pipefail

root="${BACKUP_ROOT:-/backups}"
keep="${BACKUP_KEEP_DAYS:-14}"
stamp="$(date '+%Y-%m-%d_%H%M')"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

mkdir -p "$work/dashboard"
if [[ -f /data/lifedashboard.db3 ]]; then
  sqlite3 /data/lifedashboard.db3 ".backup '$work/dashboard/lifedashboard.db3'"
  check="$(sqlite3 "$work/dashboard/lifedashboard.db3" 'PRAGMA integrity_check;')"
  if [[ "$check" != "ok" ]]; then
    echo "$(date '+%F %T') Sicherung: Integritätsprüfung fehlgeschlagen: $check" >&2
    exit 1
  fi
else
  echo "$(date '+%F %T') Sicherung: noch keine Datenbank vorhanden (App noch nie gestartet?)." >&2
fi
[[ -f /data/secrets.dat ]] && cp /data/secrets.dat "$work/dashboard/"
[[ -d /data/keys ]] && cp -r /data/keys "$work/dashboard/"
[[ -d /caddy/caddy/pki ]] && cp -r /caddy/caddy/pki "$work/dashboard/caddy-pki"

mkdir -p "$root"
umask 077
target="$root/dashboard-$stamp.tar.gz"
tar -czf "$target.tmp" -C "$work" dashboard
mv "$target.tmp" "$target"

find "$root" -maxdepth 1 -name 'dashboard-*.tar.gz' -mtime "+$keep" -print -delete | sed 's/^/Gelöscht (älter als '"$keep"' Tage): /'
echo "$(date '+%F %T') Sicherung fertig: $target ($(du -h "$target" | cut -f1))"

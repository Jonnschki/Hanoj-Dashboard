#!/usr/bin/env bash
# Sichert das Life Dashboard in eine Datei dashboard-JJJJ-MM-TT_HHMM.tar.gz in BACKUP_ROOT:
#   accounts.json            Benutzerkonten (E-Mail, Passwort-Hash, Rolle)
#   mail-log.db3             Protokoll der Sendeversuche des E-Mail-Bots
#   users/<id>/              je Konto: lifedashboard.db3 (konsistente Kopie mit sqlite3 .backup, auch während die
#                            App läuft) und secrets.dat (verschlüsselte Tokens/ICS-Links)
#   keys/                    Schlüssel zu den secrets.dat-Dateien (ohne Schlüssel unbrauchbar)
#   caddy-pki/               Zertifizierungsstelle des Proxys (sonst nach Totalausfall neues Root-Zertifikat auf allen Geräten)
#   lifedashboard.db3, secrets.dat direkt im Datenordner: nur aus der Zeit vor den Benutzerkonten, falls noch vorhanden
# Alte Sicherungen werden nach BACKUP_KEEP_DAYS Tagen gelöscht.
set -euo pipefail

root="${BACKUP_ROOT:-/backups}"
keep="${BACKUP_KEEP_DAYS:-14}"
stamp="$(date '+%Y-%m-%d_%H%M')"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

# Kopie einer SQLite-Datenbank mit Integritätsprüfung.
copy_db() {
  local from="$1" to="$2"
  mkdir -p "$(dirname "$to")"
  sqlite3 "$from" ".backup '$to'"
  local check
  check="$(sqlite3 "$to" 'PRAGMA integrity_check;')"
  if [[ "$check" != "ok" ]]; then
    echo "$(date '+%F %T') Sicherung: Integritätsprüfung fehlgeschlagen ($from): $check" >&2
    exit 1
  fi
}

mkdir -p "$work/dashboard"
found=0
if [[ -f /data/lifedashboard.db3 ]]; then
  copy_db /data/lifedashboard.db3 "$work/dashboard/lifedashboard.db3"
  found=1
fi
[[ -f /data/secrets.dat ]] && cp /data/secrets.dat "$work/dashboard/"
[[ -f /data/accounts.json ]] && cp /data/accounts.json "$work/dashboard/"
[[ -f /data/mail-log.db3 ]] && copy_db /data/mail-log.db3 "$work/dashboard/mail-log.db3"
if [[ -d /data/users ]]; then
  for dir in /data/users/*/; do
    [[ -d "$dir" ]] || continue
    id="$(basename "$dir")"
    mkdir -p "$work/dashboard/users/$id"
    if [[ -f "$dir/lifedashboard.db3" ]]; then
      copy_db "$dir/lifedashboard.db3" "$work/dashboard/users/$id/lifedashboard.db3"
      found=1
    fi
    [[ -f "$dir/secrets.dat" ]] && cp "$dir/secrets.dat" "$work/dashboard/users/$id/"
  done
fi
if [[ "$found" == 0 ]]; then
  echo "$(date '+%F %T') Sicherung: noch keine Datenbank vorhanden (App noch nie gestartet?)." >&2
fi
[[ -d /data/keys ]] && cp -r /data/keys "$work/dashboard/"
[[ -d /caddy/caddy/pki ]] && cp -r /caddy/caddy/pki "$work/dashboard/caddy-pki"

mkdir -p "$root"
umask 077
target="$root/dashboard-$stamp.tar.gz"
tar -czf "$target.tmp" -C "$work" dashboard
mv "$target.tmp" "$target"

find "$root" -maxdepth 1 -name 'dashboard-*.tar.gz' -mtime "+$keep" -print -delete | sed 's/^/Gelöscht (älter als '"$keep"' Tage): /'
echo "$(date '+%F %T') Sicherung fertig: $target ($(du -h "$target" | cut -f1))"

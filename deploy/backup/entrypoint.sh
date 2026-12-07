#!/usr/bin/env bash
# Richtet die tägliche Sicherung um BACKUP_TIME (HH:MM, Zeitzone TZ) ein und startet crond im Vordergrund.
set -euo pipefail

time="${BACKUP_TIME:-03:15}"
if [[ ! "$time" =~ ^([01][0-9]|2[0-3]):([0-5][0-9])$ ]]; then
  echo "BACKUP_TIME ungültig: '$time' (erwartet HH:MM)" >&2
  exit 1
fi
hour="${BASH_REMATCH[1]#0}"
minute="${BASH_REMATCH[2]#0}"

mkdir -p "${BACKUP_ROOT:-/backups}"
echo "${minute:-0} ${hour:-0} * * * /usr/local/bin/backup.sh >> /proc/1/fd/1 2>> /proc/1/fd/2" > /etc/crontabs/root
echo "Sicherung täglich um $time ($TZ) nach ${BACKUP_ROOT:-/backups}, Aufbewahrung ${BACKUP_KEEP_DAYS:-14} Tage."

exec crond -f -l 8

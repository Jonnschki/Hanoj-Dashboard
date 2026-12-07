#!/usr/bin/env bash
# Setzt (oder ändert) das Login-Passwort: fragt es verdeckt ab, erzeugt den Hash mit der App selbst
# und schreibt ihn als DASHBOARD_PASSWORD_HASH in die .env. Danach wird die App neu gestartet.
#
#   ./deploy/set-password.sh
set -euo pipefail

cd "$(dirname "$0")/.."

if [[ ! -f .env ]]; then
  echo "Keine .env – zuerst ./deploy/setup-env.sh ausführen." >&2
  exit 1
fi

read -r -s -p "Neues Passwort (mind. 10 Zeichen): " pw1; echo
read -r -s -p "Passwort wiederholen: " pw2; echo
if [[ "$pw1" != "$pw2" ]]; then
  echo "Passwörter stimmen nicht überein." >&2
  exit 1
fi
# Gleiche Regel wie die App (--hash-password), aber vor dem Bauen des Images prüfen.
if (( ${#pw1} < 10 )); then
  echo "Passwort zu kurz (mindestens 10 Zeichen). Nichts geändert." >&2
  exit 1
fi

echo "Erzeuge Hash (baut bei Bedarf zuerst das App-Image) …"
docker compose build app >/dev/null
# Passwort über die Standardeingabe, nicht als Argument (sonst in der Prozessliste sichtbar).
hash="$(printf '%s' "$pw1" | docker compose run --rm --no-deps -T app --hash-password)"
unset pw1 pw2
if [[ ! "$hash" =~ ^pbkdf2-sha256:[0-9]+:[A-Za-z0-9_-]+:[A-Za-z0-9_-]+$ ]]; then
  echo "Hash konnte nicht erzeugt werden: $hash" >&2
  exit 1
fi

if grep -q '^DASHBOARD_PASSWORD_HASH=' .env; then
  sed -i "s|^DASHBOARD_PASSWORD_HASH=.*|DASHBOARD_PASSWORD_HASH=$hash|" .env
else
  echo "DASHBOARD_PASSWORD_HASH=$hash" >> .env
fi
echo "Passwort gesetzt."

if docker compose ps --status running --services 2>/dev/null | grep -qx app; then
  docker compose up -d app >/dev/null
  echo "App neu gestartet."
fi

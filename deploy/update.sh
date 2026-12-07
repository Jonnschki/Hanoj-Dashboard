#!/usr/bin/env bash
# Update auf dem Server: erst sichern, dann neuen Stand holen und neu bauen (siehe docs/WEB.md).
#
#   ./deploy/update.sh
#
# Wichtig: Nicht gleichzeitig mit dem Update der Gutachten-App laufen lassen (8 GB RAM, beide bauen .NET/Node).
set -euo pipefail

cd "$(dirname "$0")/.."

if [[ -n "$(git status --porcelain --untracked-files=no)" ]]; then
  echo "Lokale Änderungen im Repo – bitte zuerst klären (git status). Abbruch." >&2
  exit 1
fi

if docker compose ps --status running --services 2>/dev/null | grep -qx backup; then
  echo "== Sicherung vor dem Update"
  if ! docker compose exec -T backup backup.sh; then
    echo "Sicherung fehlgeschlagen – Update abgebrochen." >&2
    exit 1
  fi
fi

echo "== Neuen Stand holen"
before="$(git rev-parse --short HEAD)"
git pull --ff-only
after="$(git rev-parse --short HEAD)"
if [[ "$before" == "$after" ]]; then
  echo "Bereits aktuell ($after)."
else
  git log --oneline "$before..$after"
fi

echo "== Bauen und starten"
docker compose up -d --build --wait

echo "== Alte Images aufräumen"
docker image prune -f >/dev/null

docker compose ps
echo "Update fertig: $before → $after"

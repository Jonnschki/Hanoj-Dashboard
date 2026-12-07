# Backup-Dienst: konsistente Kopie der SQLite-Datenbank (sqlite3 .backup) plus verschlüsselte Tokens,
# deren Schlüssel und die Zertifizierungsstelle des Proxys, als .tar.gz in einen Ordner auf dem Host.
FROM alpine:3.22

RUN apk add --no-cache bash coreutils findutils sqlite tar tzdata

COPY --chmod=0755 backup.sh restore.sh entrypoint.sh /usr/local/bin/

ENV TZ=Europe/Vienna \
    BACKUP_ROOT=/backups

HEALTHCHECK --interval=60s --timeout=5s CMD pgrep crond >/dev/null || exit 1
ENTRYPOINT ["entrypoint.sh"]

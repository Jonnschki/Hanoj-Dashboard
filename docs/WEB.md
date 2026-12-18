# Web-Version (eigener Server)

Die Web-Version (`src/LifeDashboard.Web`) ist das Life Dashboard als Webseite: dieselben Seiten wie in der App
(Dashboard, News, Sync, Kalender, Sport, Digest, Einstellungen), dieselbe Logik aus Core und Infrastructure.
Sie läuft auf dem Serverlaptop daheim neben der Gutachten-App, aber **völlig getrennt** davon: eigener Docker-Stack,
eigenes Netz, eigene Volumes, eigene `.env`, eigener HTTPS-Proxy auf **Port 8443** und im Tailnet ein eigenes Gerät
`dashboard`.

| Wo | Adresse |
|---|---|
| Daheim im Heimnetz | `https://192.168.0.10:8443` oder `https://server.local:8443` (Root-Zertifikat nötig) |
| Überall (Tailscale) | `https://dashboard.tailnet-name.ts.net` – ohne Port, echtes Zertifikat |
| Lokal (Docker Desktop) | `https://localhost:8443` bzw. ohne Proxy `http://localhost:8090` |

> Das Repo ist öffentlich, deshalb stehen hier **Platzhalter**: `192.168.0.10` (IP des Servers im Heimnetz),
> `server.local` (Rechnername im Heimnetz), `tailnet-name` (Name des Tailnets, `tailscale status` zeigt ihn) und
> `benutzer` (SSH-Benutzer). Beim Einrichten die echten Werte einsetzen; sie landen nur in der `.env` auf dem Server.

## Was anders ist als in der App

| Thema | App (Windows/iPhone) | Web |
|---|---|---|
| Anmeldung an der App | keine (eigenes Gerät) | Benutzerkonten mit E-Mail und Passwort, jedes mit eigenen Daten (siehe [Benutzerkonten](#benutzerkonten)) |
| Konten verbinden | System-Browser, Rückleitung auf `127.0.0.1` | Rückleitung an die feste Adresse `PUBLIC_BASE_URL` (Tailscale-Name) |
| Microsoft-Login | MSAL | gleicher OAuth-Ablauf wie Google/Strava (App-Registrierung Plattform „Web“ + Clientschlüssel) |
| Tokens, ICS-Links | SecureStorage (Credential Locker/Keychain) | je Konto verschlüsselt in `/data/users/<id>/secrets.dat` (ASP.NET Data Protection), Schlüssel in `/data/keys` |
| Datenbank | SQLite im App-Ordner | dieselbe SQLite-Datei je Konto im Volume `app-data` (`/data/users/<id>/lifedashboard.db3`) |
| Export | Dateidialog | Download im Browser |
| Digest-Benachrichtigung | Windows-Benachrichtigung | Web-Push auf angemeldete Geräte (Einstellungen → Benachrichtigungen) |
| Sync | auf Knopfdruck | auf Knopfdruck (gleich) |
| Navigation | Leiste (Windows) bzw. Tabs (iPhone) | PC: linke Leiste mit allen Seiten. Handy: Tabs Dashboard, News, Kalender, Digest und „Mehr“ mit allen übrigen Seiten (eine Liste in `Components/Layout/Navigation.cs`) |

**Nur einer synchronisiert.** App und Web haben getrennte Ledger. Laufen beide, entstehen doppelte Spiegelungen.
Seit die Web-Version läuft, in der Windows-App **nicht mehr** „Aktualisieren“ drücken.

## Lokal ausprobieren (Windows, Docker Desktop)

```powershell
Copy-Item .env.example .env
docker compose up -d --build --wait
```

Passwort setzen (Windows). Das Passwort wird über die Standardeingabe übergeben, nicht als Argument. Windows PowerShell 5 gibt Umlaute dabei falsch weiter, für den lokalen Test also ein Passwort ohne Umlaute nehmen (auf dem Server erledigt das `deploy/set-password.sh`):

```powershell
"mein-langes-passwort" | docker compose run --rm --no-deps -T app --hash-password
```

Die ausgegebene Zeile `pbkdf2-sha256:…` in der `.env` bei `DASHBOARD_PASSWORD_HASH=` eintragen, bei `ADMIN_EMAIL=`
die eigene Adresse (damit meldet man sich an), dann:

```powershell
docker compose up -d app
```

Für einen Test ohne echte Konten `DEMO_MODE=true` in die `.env` schreiben.

Entwickeln ohne Docker: `dotnet run --project src/LifeDashboard.Web` mit Umgebungsvariablen
`Auth__AdminEmail`, `Auth__PasswordHash`, `App__UseDemoData=true` und `Web__DataDirectory` (sonst `src/LifeDashboard.Web/data`).

## Einrichtung auf dem Server

Voraussetzungen: Docker und Git sind vom Gutachten-Stack schon da, Tailscale läuft. Alle Befehle per SSH auf dem Server.

**Wichtig: Nie beide Apps gleichzeitig bauen** (8 GB RAM). Erst das Gutachten-Update fertig laufen lassen, dann
dieses (und umgekehrt).

1. **Repo holen**
   ```bash
   sudo mkdir -p /opt/dashboard && sudo chown "$USER": /opt/dashboard
   git clone https://github.com/Jonnschki/Hanoj-Dashboard.git /opt/dashboard
   cd /opt/dashboard
   ```
2. **`.env` anlegen** (Adressen im Heimnetz; die feste Login-Adresse setzt später Schritt 7):
   ```bash
   ./deploy/setup-env.sh "192.168.0.10, server.local" https://server.local:8443
   sudo mkdir -p /srv/dashboard-backup
   ```
3. **App-Registrierungen** eintragen (`nano .env`, siehe [Konten verbinden](#konten-verbinden)).
4. **Admin-Konto: E-Mail-Adresse und Passwort setzen** (fragt verdeckt, baut beim ersten Mal das Image):
   ```bash
   ./deploy/set-password.sh
   ```
5. **Starten**
   ```bash
   docker compose up -d --build --wait
   docker compose ps
   ```
6. **Firewall: Port 8443 freigeben** (Zugriff im Heimnetz):
   ```bash
   sudo ufw allow 8443/tcp comment 'Life Dashboard'
   sudo ufw status
   ```
7. **Eigenes Gerät im Tailnet** (Adresse `https://dashboard.tailnet-name.ts.net`, ohne Port, echtes Zertifikat).
   Vorher in der Tailscale-Verwaltung (login.tailscale.com) unter *DNS* **MagicDNS** und **HTTPS Certificates**
   einschalten und unter *Settings → Keys* einen **Auth-Key** erzeugen. Dann:
   ```bash
   ./deploy/setup-tailscale.sh   # fragt den Auth-Key verdeckt ab (wird nicht gespeichert)
   ```
   Das Skript startet den Dienst `tailscale`, ergänzt `SERVER_NAMES` und setzt `PUBLIC_BASE_URL` auf die neue
   Adresse. Danach in der Tailscale-Verwaltung beim Gerät `dashboard` **„Disable key expiry“** wählen. Der Name
   `dashboard` muss im Tailnet frei sein (sonst wird es `dashboard-1`). Die Zertifikate stellt Let's Encrypt aus;
   dadurch steht der Name in öffentlichen Zertifikatsverzeichnissen, erreichbar ist das Dashboard trotzdem nur im
   Tailnet. Funnel (öffentlicher Zugang) ist in `deploy/tailscale-serve.json` aus.
8. **Root-Zertifikat exportieren** und auf den Geräten installieren, die das Dashboard im Heimnetz über IP oder
   `.local` aufrufen (siehe unten; für die Tailscale-Adresse nicht nötig):
   ```bash
   ./deploy/export-ca.sh        # → dashboard-root.crt
   ```
9. **Daten der Windows-App übernehmen** (einmalig, optional): Auf dem Windows-PC liegt die Datenbank unter
   `%LOCALAPPDATA%\Hanoj\at.hanoj.lifedashboard\Data\lifedashboard.db3`. Windows-App vorher schließen, Datei auf den
   Server kopieren und dort übernehmen:
   ```powershell
   scp "$env:LOCALAPPDATA\Hanoj\at.hanoj.lifedashboard\Data\lifedashboard.db3" benutzer@server.local:~/
   ```
   ```bash
   ./deploy/import-db.sh ~/lifedashboard.db3
   ```
   Übernommen werden Einstellungen (Kalenderauswahl, Regeln, Watchlist), das Sync-Ledger und der Verlauf.
   Tokens und ICS-Links liegen in Windows im sicheren Speicher und lassen sich nicht übertragen: Konten in der
   Web-App neu verbinden, ICS-Abos neu eintragen. Danach die Windows-App nicht mehr synchronisieren lassen.

### Root-Zertifikat auf den eigenen Geräten

Der Proxy hat eine **eigene** Zertifizierungsstelle („Life Dashboard Root CA“), getrennt von der der Gutachten-App.
Ihr Root-Zertifikat muss einmal pro Gerät installiert werden.

- **Windows** (PowerShell als Administrator, Datei vorher vom Server holen):
  ```powershell
  scp benutzer@server.local:/opt/dashboard/dashboard-root.crt .
  ```
  ```powershell
  certutil -addstore -f Root dashboard-root.crt
  ```
- **iPhone**: Datei per AirDrop/Mail aufs iPhone schicken und öffnen → *Einstellungen → Profil geladen → Installieren*.
  Danach *Einstellungen → Allgemein → Info → Zertifikatsvertrauenseinstellungen* → „Life Dashboard Root CA“ einschalten.
- **Zum Home-Bildschirm**: In Safari die Seite öffnen → Teilen → „Zum Home-Bildschirm“. Dann startet das Dashboard
  wie eine App ohne Browserleiste.
- **Push-Benachrichtigungen**: Auf dem iPhone nur aus der Home-Bildschirm-App heraus (iOS 16.4+):
  App öffnen → *Einstellungen → Benachrichtigungen → Aktivieren* → erlauben → „Testnachricht senden“.
  Push braucht ein Zertifikat, dem das Gerät ohne eigene CA vertraut, also die Tailscale-Adresse
  (`https://<name>.<tailnet>.ts.net`). Die Schlüssel (VAPID) und die angemeldeten Geräte liegen verschlüsselt
  in `/data/secrets.dat`.
- **Digest über den Tag**: *Einstellungen → Täglicher Digest* (jede Änderung wird sofort gespeichert): Uhrzeiten zum Antippen (06:30, 07:30, 12:00, 18:00, 21:00) plus eigene, höchstens 8; keine Uhrzeit = kein automatischer Digest. Push und/oder E-Mail, Anzahl
  Schlagzeilen, Themen und Quellen (eingeklappt; Schnellwahl „Alle“, „Nur Österreich“, „Nur Finanzmedien“: Bloomberg, FT, CNBC, Economist, MarketWatch,
  Investing.com, Handelsblatt, WirtschaftsWoche). Der Server schickt zu jeder Uhrzeit einen Push, jeweils nur mit
  Schlagzeilen, die heute noch nicht kamen. Ein verpasster Zeitpunkt (Server-Neustart) wird bis 45 Minuten später
  nachgeholt, danach entfällt er. Die Uhrzeiten gelten in der Zeitzone `TZ` aus `docker-compose.yml` (Europe/Vienna).

## Benutzerkonten

Jeder meldet sich mit **E-Mail-Adresse und Passwort** an und hat sein **eigenes Dashboard**: eigene Kalender und
Konten, Einstellungen, Sync-Protokoll, Strava-Daten, Push-Geräte und Digest. Niemand sieht die Daten eines anderen.

- **Admin-Konto:** kommt aus der `.env` (`ADMIN_EMAIL` + `DASHBOARD_PASSWORD_HASH`, gesetzt mit
  `./deploy/set-password.sh`). Beim ersten Start mit Konten übernimmt es die bisherigen Daten (Datenbank und
  `secrets.dat` aus der Zeit mit nur einem Benutzer), verbundene Konten bleiben verbunden.
- **Registrieren:** offen für alle, die die Seite erreichen (`/registrieren`, Link auf der Login-Seite). Das Konto
  gilt erst nach dem Klick auf den Link in der Bestätigungsmail (24 Stunden gültig). Braucht den [E-Mail-Bot](#e-mail-bot).
- **Passwort vergessen:** Link auf der Login-Seite, Mail mit einem Link (1 Stunde gültig, nur einmal). Danach enden
  alle bisherigen Anmeldungen dieses Kontos. Der Admin kann sein Passwort zusätzlich mit `./deploy/set-password.sh`
  neu setzen (Notweg, wenn der Bot nicht geht).
- **Sperre:** 5 falsche Passwörter für eine Adresse sperren diese Adresse 15 Minuten (andere Adressen nicht).
- **Benutzerverwaltung (nur Admin):** `/admin/benutzer` (Seitenleiste „Benutzer“, am Handy *Einstellungen →
  Benutzerverwaltung*) listet alle Konten mit Rolle, Stand (aktiv, nicht bestätigt, gesperrt) und Anlagedatum.
  - *Sperren* meldet das Konto sofort überall ab, verhindert neue Anmeldungen und stoppt Digest und
    Strava-Abgleich; die Daten bleiben. *Entsperren* macht das rückgängig.
  - *Löschen* (mit Rückfrage) entfernt das Konto aus `accounts.json` und den Ordner `users/<id>/` mit Datenbank und
    Tokens. Das ist endgültig, nur eine [Datensicherung](#datensicherung) bringt es zurück.
  - Das eigene Konto lässt sich dort weder sperren noch löschen. Andere Konten sehen die Seite nicht.

Ablage im Volume `app-data` (`/data`): `accounts.json` (Konten mit Passwort-Hash), `users/<id>/lifedashboard.db3` und
`users/<id>/secrets.dat` je Konto, `keys/` gemeinsam. Im Code: `src/LifeDashboard.Web/Users/` – je Konto ein eigener
DI-Container (`UserDirectory`), Seiten und Endpunkte bekommen die Dienste des angemeldeten Kontos (`CurrentUser`),
Digest und Strava-Abgleich laufen im Hintergrund für alle bestätigten Konten.

**Update auf die Version mit Konten (einmalig):** vor `./deploy/update.sh` die eigene Adresse in die `.env` schreiben
(`ADMIN_EMAIL=…`, oder `./deploy/set-password.sh` fragt danach). Ohne `ADMIN_EMAIL` legt die App kein Admin-Konto an
und die alten Daten bleiben unangetastet liegen, bis die Adresse eingetragen ist.

Grenzen der Anbieter für weitere Benutzer:
- **Google:** Solange die OAuth-App im Modus „Testen“ ist, dürfen sich nur eingetragene Testnutzer anmelden
  (console.cloud.google.com → APIs & Dienste → OAuth-Zustimmungsbildschirm → Testnutzer, höchstens 100).
- **Strava:** Eine neue Strava-API-App erlaubt nur **einen** Sportler. Jeder Benutzer kann deshalb unter
  *Einstellungen → Strava & Sport* eine eigene Strava-API-App eintragen (gilt nur für sein Konto); sonst teilen sich
  alle die App aus der `.env`.

## Konten verbinden

Die Logins bei Microsoft, Google und Strava leiten nach der Anmeldung an die **feste Adresse** `PUBLIC_BASE_URL`
zurück (Google akzeptiert weder IP-Adressen noch `.local`). Das ist die Tailscale-Adresse
`https://dashboard.tailnet-name.ts.net` (setzt `deploy/setup-tailscale.sh`); Tailscale muss auf dem Gerät laufen.
Wer über die Adresse im Heimnetz auf „Verbinden“ tippt, wird automatisch dorthin umgeleitet und muss sich dort einmal
anmelden. Danach funktioniert alles auch über die Adresse im Heimnetz; die Tokens liegen verschlüsselt auf dem Server.

In allen Anleitungen steht `dashboard.tailnet-name.ts.net` als Platzhalter: Ersetze ihn durch **deine** Adresse, genau
so, wie sie in `/opt/dashboard/.env` bei `PUBLIC_BASE_URL` steht (prüfen: `grep PUBLIC_BASE_URL /opt/dashboard/.env`).
Die Rückleitungsadresse ist immer `PUBLIC_BASE_URL` + `/konten/<anbieter>/callback`, ohne Schrägstrich am Ende, mit
`https://`, ohne Port.

| Anbieter | Rückleitungsadresse | Werte in `/opt/dashboard/.env` |
|---|---|---|
| Google | `https://dashboard.tailnet-name.ts.net/konten/google/callback` | `GOOGLE_CLIENT_ID`, `GOOGLE_CLIENT_SECRET` |
| Microsoft 365 / Outlook | `https://dashboard.tailnet-name.ts.net/konten/microsoft/callback` | `MICROSOFT_CLIENT_ID`, `MICROSOFT_CLIENT_SECRET`, `MICROSOFT_TENANT_ID` |
| Strava | Domain `dashboard.tailnet-name.ts.net` | in der App unter *Einstellungen → Strava & Sport* (oder `STRAVA_CLIENT_ID`, `STRAVA_CLIENT_SECRET`) |

### Google Kalender (Schritt für Schritt, zuerst machen)

Dauer etwa 15 Minuten. Du brauchst nur dein Google-Konto, keine Kreditkarte.

1. **Projekt anlegen:** [console.cloud.google.com](https://console.cloud.google.com) öffnen und mit dem Google-Konto
   anmelden, dessen Kalender verbunden werden soll. Oben links auf die Projektauswahl → **Neues Projekt** → Name z. B.
   `Life Dashboard` → **Erstellen**. Danach oben sicherstellen, dass dieses Projekt ausgewählt ist.
2. **Kalender-API aktivieren:** Menü ☰ → **APIs & Dienste → Bibliothek** → nach „Google Calendar API“ suchen →
   anklicken → **Aktivieren**. (Ohne diesen Schritt klappt der Login, aber das Laden der Kalender schlägt fehl.)
3. **Zustimmungsbildschirm einrichten:** ☰ → **APIs & Dienste → OAuth-Zustimmungsbildschirm** (heißt teils auch
   „Google Auth Platform“ → **Branding**/**Zielgruppe**). Auf **Jetzt starten** bzw. **Konfigurieren**:
   - App-Name: `Life Dashboard`, Nutzer-Support-E-Mail: deine Adresse.
   - Zielgruppe/Nutzertyp: **Extern** (bei privaten Konten die einzige Wahl).
   - Kontaktdaten des Entwicklers: deine Adresse. Den Richtlinien zustimmen → **Erstellen**.
   - Unter **Zielgruppe** (bzw. „Testnutzer“) → **Nutzer hinzufügen** → deine eigene Gmail-Adresse eintragen →
     **Speichern**. Nur eingetragene Testnutzer dürfen sich anmelden (höchstens 100).
   - Berechtigungen („Datenzugriff“/„Bereiche“) musst du hier **nicht** eintragen, die App fragt sie beim Login selbst an.
4. **OAuth-Client anlegen:** ☰ → **APIs & Dienste → Anmeldedaten** (bzw. „Clients“) → **Anmeldedaten erstellen →
   OAuth-Client-ID**:
   - Anwendungstyp: **Webanwendung** (nicht „Desktop-App“, die funktioniert hier nicht).
   - Name: z. B. `Life Dashboard Web`.
   - **Autorisierte JavaScript-Quellen:** leer lassen.
   - **Autorisierte Weiterleitungs-URIs → URI hinzufügen:**
     `https://dashboard.tailnet-name.ts.net/konten/google/callback` (mit deiner Adresse, Groß-/Kleinschreibung und
     ohne Schrägstrich am Ende genau so).
   - **Erstellen.** Im Fenster stehen jetzt **Client-ID** (endet auf `.apps.googleusercontent.com`) und
     **Clientschlüssel** (beginnt meist mit `GOCSPX-`). Beide kopieren; den Schlüssel zeigt Google später evtl. nicht
     mehr vollständig an (dann einfach einen neuen hinzufügen).
5. **Werte auf dem Server eintragen:** per SSH auf den Server, dann
   ```bash
   cd /opt/dashboard
   nano .env
   ```
   Die beiden Zeilen ausfüllen (ohne Anführungszeichen, ohne Leerzeichen):
   ```
   GOOGLE_CLIENT_ID=123456789-abc.apps.googleusercontent.com
   GOOGLE_CLIENT_SECRET=GOCSPX-xxxxxxxx
   ```
   Speichern mit `Strg+O`, `Enter`, beenden mit `Strg+X`. Dann die App mit den neuen Werten starten:
   ```bash
   docker compose up -d app
   ```
   (Nur die App wird neu erstellt, Daten und Logins bleiben.) Änderungen an der Google-Konsole wirken manchmal erst
   nach ein paar Minuten.
6. **Verbinden:** Im Dashboard über die Tailscale-Adresse `https://dashboard.tailnet-name.ts.net` anmelden →
   **Einstellungen → Konten → Google Kalender → Verbinden**. Google meldet „Google hat diese App nicht überprüft“:
   das ist bei eigenen Apps normal → **Weiter**. Auf der nächsten Seite **alle Häkchen setzen**, vor allem beim
   Kalender. Fehlt der Kalender-Haken, meldet das Dashboard „Kein Zugriff auf den Kalender erlaubt“ und verbindet nicht.
7. **Wichtig – nach 7 Tagen abgemeldet?** Solange der Zustimmungsbildschirm im Status **„Testen“** steht, laufen
   Googles Anmeldungen mit Kalender-Zugriff **nach 7 Tagen ab** (Vorgabe von Google). Dann erscheint „Anmeldung
   abgelaufen oder widerrufen“ und du musst neu verbinden. Dauerhaft: Wenn der erste Login klappt, unter
   **OAuth-Zustimmungsbildschirm/Zielgruppe → App veröffentlichen** („In Produktion“). Eine Überprüfung durch Google ist
   für den Eigengebrauch nicht nötig; die Warnung „nicht überprüft“ bleibt, bis zu 100 Personen können die App nutzen.
   Danach einmal neu verbinden.

Typische Fehler:
- `Fehler 400: redirect_uri_mismatch` (auf der Google-Seite): Die Weiterleitungs-URI in Schritt 4 passt nicht genau
  zu `PUBLIC_BASE_URL` + `/konten/google/callback`. Die Google-Seite zeigt unter „Details“ die verwendete Adresse:
  genau diese eintragen.
- `Fehler 403: access_denied` bzw. „App wird gerade getestet … nur von Entwicklern genehmigte Tester“ (auf der Google-Seite):
  Die Adresse ist nicht als Testnutzer eingetragen (Schritt 3), oder du hast bei Google ein anderes Konto gewählt.
  Nach dem Speichern prüfen, ob unter **Zielgruppe** wirklich „1 Testnutzer“ steht: Die Konsole verwirft das Speichern
  manchmal ohne Meldung, dann einfach noch einmal eintragen.
- „Google: Anmeldung fehlgeschlagen (invalid_client)“: Client-ID oder Clientschlüssel in der `.env` falsch, oder nach
  dem Ändern `docker compose up -d app` vergessen.
- Verbunden, aber keine Kalender: Google Calendar API nicht aktiviert (Schritt 2).

### Microsoft 365 / Outlook

1. [entra.microsoft.com](https://entra.microsoft.com) → **Identität → Anwendungen → App-Registrierungen → Neue
   Registrierung** (oder die bestehende App der Windows-Version öffnen).
2. **Unterstützte Kontotypen** wählen und dazu `MICROSOFT_TENANT_ID` passend setzen:

   | Du willst verbinden | Kontotyp bei der Registrierung | `MICROSOFT_TENANT_ID` |
   |---|---|---|
   | private Konten (outlook.com, hotmail.com, live.com) **und** Firmen-/Schulkonten | „Konten in einem beliebigen Organisationsverzeichnis und persönliche Microsoft-Konten“ | `common` |
   | nur private Konten | „Nur persönliche Microsoft-Konten“ | `consumers` |
   | nur Konten der eigenen Organisation | „Nur Konten in diesem Organisationsverzeichnis“ | die *Verzeichnis-ID (Mandant)* von der Übersichtsseite |

   Passen Kontotyp und `MICROSOFT_TENANT_ID` nicht zusammen, meldet Microsoft beim Login einen Fehler mit `AADSTS…`;
   das Dashboard zeigt diesen Text an.
3. **Umleitungs-URI:** Plattform **„Web“** (nicht „Single-Page-Anwendung“, nicht „Mobilgerät und Desktop“) mit
   `https://dashboard.tailnet-name.ts.net/konten/microsoft/callback`. Bei einer bestehenden App: **Authentifizierung →
   Plattform hinzufügen → Web**.
4. **Zertifikate & Geheimnisse → Neuer geheimer Clientschlüssel** → Ablauf z. B. 24 Monate → **Hinzufügen**. Sofort
   die Spalte **„Wert“** kopieren (nicht die „Geheimnis-ID“; der Wert ist später nicht mehr sichtbar). Ablaufdatum
   notieren: Danach muss ein neuer Schlüssel in die `.env`.
5. **API-Berechtigungen:** Nichts nötig, die App fragt beim Login `User.Read`, `Calendars.ReadWrite`,
   `Calendars.Read.Shared` und `offline_access` an. Bei Firmenkonten kann die Organisation eine Freigabe durch den
   Administrator verlangen („Administratorgenehmigung erforderlich“), das lässt sich nur dort lösen.
6. In `/opt/dashboard/.env`: `MICROSOFT_CLIENT_ID` = *Anwendungs-ID (Client)* von der Übersichtsseite,
   `MICROSOFT_CLIENT_SECRET` = Wert aus Schritt 4, `MICROSOFT_TENANT_ID` laut Tabelle. Dann `docker compose up -d app`
   und unter **Einstellungen → Konten → Microsoft 365 / Outlook → Verbinden**.

### Strava

1. [strava.com/settings/api](https://www.strava.com/settings/api) → API-App anlegen bzw. öffnen (Name, Website z. B.
   die Dashboard-Adresse, Kategorie beliebig).
2. **Authorization Callback Domain:** nur `dashboard.tailnet-name.ts.net` (ohne `https://`, ohne Pfad; Strava prüft
   nur die Domain).
3. **Client ID** und **Client Secret** im Dashboard unter **Einstellungen → Strava & Sport** speichern (verschlüsselt,
   gilt nur für dein Konto). Alternativ für alle Benutzer `STRAVA_CLIENT_ID`/`STRAVA_CLIENT_SECRET` in der `.env` und
   `docker compose up -d app`.
4. **Einstellungen → Konten → Strava → Verbinden.** Auf der Strava-Seite das Häkchen bei den **Aktivitäten**
   (auch private) gesetzt lassen, sonst meldet das Dashboard „Kein Zugriff auf die Aktivitäten erlaubt“.

Hinweise: Eine neue Strava-API-App erlaubt nur **einen** Sportler (dich). Laut Strava ist für die API inzwischen ein
aktives Strava-Abo nötig (siehe unten).

### Wenn etwas nicht klappt
- Die Meldung nach dem Login steht oben in den Einstellungen und nennt den Fehlercode des Anbieters, z. B.
  `invalid_client` (Client-ID/Secret falsch), `invalid_grant` (Code abgelaufen oder Rückleitungsadresse passt nicht:
  einfach nochmal verbinden) oder „Anmeldung abgebrochen“.
- „Anmeldung abgelaufen oder in einem anderen Browser gestartet“: Zwischen *Verbinden* und Rückkehr lagen mehr als
  10 Minuten, oder der Login wurde in einem anderen Browser/einer anderen App beendet (z. B. am Handy in der
  Google-App). Nochmal im selben Browser verbinden.
- Server-Log ansehen: `docker compose logs --tail 50 app` (enthält nur Fehlercodes, nie Tokens).

### Strava, Hevy und Auswertungen
- **Strava-Abo nötig**: Seit Juni 2026 gibt Strava die API auch für die eigene API-App nur mit aktivem Strava-Abo frei.
- **Sperre**: Solange Strava nicht eingerichtet *und* verbunden ist, ist Sport gesperrt (`Accounts/SportAccess.cs`,
  einzige Stelle der Entscheidung): kein Menüpunkt und keine Dashboard-Kachel, die Sport-Seite zeigt nur einen Hinweis,
  `/export/sport.xlsx` leitet mit Meldung zurück, unter Einstellungen fehlen Zielkalender, Sport-Export, Wochenziel und
  „Jetzt abgleichen“. Ohne Client-ID/Secret bietet „Konten“ für Strava kein „Verbinden“ an. Der Digest lässt die
  Sport-Zeile ohne Verbindung ohnehin weg. Im Demo-Modus ist Sport immer frei.
- Aktivitäten werden alle 30 Minuten abgeglichen und in der Datenbank gespeichert (Tabelle `Activity`; beim ersten Mal
  12 Monate zurück). Seiten und Digest lesen aus diesem Speicher, nicht direkt aus Strava.
- **Hevy**: Die Strava-API liefert Sätze und Wiederholungen nicht strukturiert. Gelesen wird deshalb die Beschreibung,
  die Hevy beim Teilen zu Strava schreibt (`Set 1: 80 kg x 8` u. ä., auch lbs, Aufwärmsätze, Zeit-Sätze). Dafür braucht
  es je Krafttraining eine Detailabfrage; höchstens 40 pro Abgleich (Strava-Limit 100 Anfragen / 15 Minuten).
  Erkennt der Parser nichts, zeigt die Sport-Seite den Originaltext.
- Sport-Seite: Wochenziel und Serie (Ziel unter Einstellungen), Ausdauer je Sportart (7 Tage / 4 Wochen / 12 Monate,
  Pace bzw. km/h, Höhenmeter), Krafttraining (Volumen je Woche, Bestwerte mit geschätztem 1RM nach Epley).
- **Ziele:** neben den Einheiten pro Woche optional ein Kilometer- und ein Zeitziel (*Einstellungen → Strava & Sport*),
  je mit Fortschrittsbalken; dazu die beste Serie bisher.
- **Verlauf:** Kilometer je Woche der letzten 12 Wochen; **Fortschritt je Übung** als Linie des geschätzten 1RM
  (bester Satz je Einheit, Übung wählbar, häufigste zuerst) mit Veränderung seit der ersten Einheit.
- Digest: Zeile „Sport: 2/3 diese Woche · 35/50 km · Serie 4 Wo. · zuletzt …“ (km/Zeit nur mit Ziel).
- Trennen des Strava-Kontos löscht die gespeicherten Aktivitäten.

## Sync: Löschungen bestätigen

Wird ein Original gelöscht, merkt der Sync das Löschen der Spiegelungen nur vor („Löschung offen“). Auf der Seite
*Sync* stehen diese Einträge im Report mit Titel, Zielkalender und Datum. Pro Eintrag lässt sich „Löschen“ antippen
(rückgängig mit „Behalten“), oben gibt es „Alle markieren“ und „Keine“. „N Spiegelungen löschen“ startet dann einen
echten Sync (`SyncRequest.ConfirmedDeletes`), bei dem **nur** die markierten Spiegelungen gelöscht werden; die übrigen
bleiben vorgemerkt. Die Engine prüft dabei alles neu: Gelöscht wird nur, was das Ledger als app-erzeugt kennt und
dessen Original weiterhin fehlt. War der Report ein Dry-Run, werden im selben Lauf auch die übrigen Änderungen der
Vorschau übernommen (Hinweis auf der Seite). Der Schalter „Löschungen ausführen“ bestätigt wie bisher alle auf einmal.

## Termine anlegen und bearbeiten
Auf der Seite *Kalender* (`/kalender`) gibt es „+ Neuer Termin“: Titel, Datum, Beginn/Ende oder „Ganztägig“, optional
Ort und Notizen, Zielkalender. Vorbelegt ist die nächste volle Stunde mit 1 Stunde Dauer und der zuletzt genutzte
Kalender (`UserSettings.LastEventCalendarId`). Wird der Beginn verschoben, wandert das Ende mit.
- **Nur eigene Kalender** stehen zur Wahl (Google/Outlook mit Besitzerrecht), nie geteilte Kalender oder ICS-Abos.
  Geschrieben wird über `CalendarWriteGate.Open(...)`, die Regeln stehen in `LifeDashboard.Core/CalendarEditing`
  (`EventEditor`: Prüfung, Ortszeit → UTC, Zeitumstellung; `OwnEventWriter`: Anlegen/Ändern/Löschen).
- **Antippen eines Termins:** eigene Originale öffnen sich zum Bearbeiten (Titel, Zeit, Ort, Notizen; der Kalender
  bleibt). Termine aus fremden Kalendern und Spiegelungen (mit Herkunftsmarker) werden nur angezeigt, mit Hinweis –
  eine geänderte Spiegelung würde der nächste Sync überschreiben.
- **Löschen** nur bei eigenen Originalen, mit eigenem Bestätigungsschritt („Ja, löschen“).
- Neue Termine sind normale Originale ohne Marker; der nächste Sync spiegelt sie wie jeden anderen Termin
  (privat ↔ Arbeit weiterhin nur „Beschäftigt“). Löscht man ein Original, wartet das Löschen der Spiegelungen wie
  gewohnt auf die Bestätigung auf der Seite *Sync*.
- Outlook: Graph liefert beim Lesen nur eine gekürzte Textvorschau des Inhalts. Bleibt die Notiz unverändert, wird
  der Inhalt beim Speichern nicht angefasst; eine geänderte Notiz wird als reiner Text gespeichert.
- Bei Serienterminen ändert/löscht man nur den angetippten Einzeltermin.

## Aufgaben
Einfache To-do-Liste je Konto unter `/aufgaben` (Seitenleiste „Aufgaben“, am Handy über die Dashboard-Kachel).
- Aufgabe mit Titel, optional Datum und Uhrzeit. Gruppiert nach Überfällig, Heute, Demnächst, Ohne Datum.
  Abhaken, „Morgen“ (verschieben) und Löschen direkt in der Liste; Erledigte bleiben 7 Tage sichtbar und werden nach
  30 Tagen gelöscht.
- **Bearbeiten:** Antippen einer Aufgabe öffnet Titel, Datum, Uhrzeit und Wiederholung direkt in der Liste.
- **Wiederkehrende Aufgaben:** beim Anlegen oder Bearbeiten „Wiederholen“ wählen: Nie (Standard), Täglich,
  Werktags (Mo–Fr), Wöchentlich (gleicher Wochentag) oder Monatlich (gleicher Tag; 29.–31. in kürzeren Monaten am
  Monatsletzten, danach wieder am gewünschten Tag). Braucht ein Datum; in der Liste steht z. B. „🔁 jeden Do“.
  - Abhaken legt diesen Termin als erledigte Aufgabe ab und schiebt die Serie auf den nächsten Termin, gerechnet ab
    dem Fälligkeitsdatum (nicht ab dem Abhaken). War sie lange überfällig, springt sie auf den nächsten Termin, der
    nicht in der Vergangenheit liegt (mit Uhrzeit: nicht schon vorbei); es entstehen keine nachzuholenden Kopien.
    Die Uhrzeit bleibt gleich (lokal, auch über die Zeitumstellung), die Erinnerung kommt beim nächsten Termin erneut.
  - „Morgen“ verschiebt nur diesen Termin, die Serie behält ihren Wochen- bzw. Monatstag. Ein neues Datum beim
    Bearbeiten legt den Rhythmus dagegen neu fest.
  - ✕ fragt nach: „Diesmal überspringen“ (nächster Termin ohne Abhaken) oder „Serie löschen“. Beenden ohne Löschen:
    bearbeiten → „Nie“. Erledigte Termine bleiben als normale Aufgaben stehen; „Wieder öffnen“ macht daraus eine
    einzelne Aufgabe, die Serie läuft unverändert weiter.
- **Erinnerung:** Aufgaben mit Uhrzeit schicken zur fälligen Zeit einen Push (Dienst `TodoReminderService`, prüft jede
  Minute, holt nach einem Neustart bis zu 2 Stunden nach, jede Aufgabe nur einmal; neue Fälligkeit = neue Erinnerung).
- **Dashboard und Digest:** Kachel „Aufgaben“ mit den heute fälligen; Digest (Push, Mail, Seite) nennt fällige und
  überfällige Aufgaben.
- Ablage: Tabelle `Todo` in der Datenbank des Kontos (`SqliteTodoStore`), Logik in `LifeDashboard.Core/Todos`
  (`TodoRecurrence` für die Termine). Spalten `Repeat` (Text, bestehende Aufgaben `None`) und `RepeatAnchor`
  (Bezugsdatum der Serie) kamen mit Migration 5.

### Aufgaben verwalten und im Kalender einplanen
- **Aufbau (ruhig, mit Unterseiten):** Die Liste `/aufgaben` zeigt je Aufgabe nur Abhaken und eine Zeile mit Infos;
  oben eine einzeilige Schnelleingabe (Heute/Morgen/Ohne Datum erscheinen erst beim Tippen), Filter-Chips (wischbar)
  und die Suche hinter der Lupe. Erledigte sind eingeklappt. Antippen öffnet `/aufgaben/{Id}` (Bearbeiten,
  Wiederholung, Wichtigkeit, Liste, Notizen, Erledigt, Auf morgen, Überspringen, Löschen mit Rückfrage);
  Einplanen und Verschieben liegt auf `/aufgaben/{Id}/einplanen` (Dauer, freie Zeiten als Auswahl, „Andere Zeit …“).
- **Listen und Wichtigkeit:** Jede Aufgabe kann einer Liste angehören („Arbeit“, „Einkauf“) und wichtig, normal oder
  unwichtig sein. Wichtige stehen je Tag oben (⭐, farbiger Rand), unwichtige unten. Beim Bearbeiten kommen Liste,
  Wichtigkeit und **Notizen** dazu.
- **Schnelleingabe:** Im Titelfeld legt `#Arbeit` die Liste fest (nur das erste `#Wort`), ein alleinstehendes `!` macht
  die Aufgabe wichtig: „Steuer abgeben #Finanzen !“. Ist ein Listen-Filter aktiv, landen neue Aufgaben in dieser Liste.
- **Filter:** Suche (Titel, Notizen, Liste), „⭐ Wichtig“, je Liste mit Anzahl offener Aufgaben, „Ohne Liste“.
- **Im Kalender einplanen (Zeitblock):** In der Aufgabe „Zeit einplanen“: Dauer wählen (15 Min. bis 2 Std.),
  einen der vorgeschlagenen freien Zeitpunkte wählen oder „Andere Zeit …“, Kalender wählen, „Einplanen“.
  - Es entsteht ein normaler Termin im gewählten **eigenen** Kalender (über `OwnEventWriter` und das Schreib-Tor,
    also nie in geteilten Kalendern) mit dem Titel der Aufgabe und dem Hinweis „Aufgabe aus dem Life Dashboard“.
    Der Sync spiegelt ihn wie jeden anderen Termin.
  - Freie Zeiten: heute bis übermorgen zwischen 8 und 20 Uhr, auf 15 Minuten gerundet, höchstens zwei je Tag; „Frei“
    markierte und ganztägige Termine blockieren nicht (`TodoScheduling.FreeSlots`).
  - Der Tag des Termins wird zur Fälligkeit. „Verschieben“ ändert denselben Termin (anderer Kalender: neuer Termin,
    der alte wird gelöscht), „Austragen“ löscht den Termin.
  - **Abhaken vor dem Termin** löscht den Termin (die Zeit ist wieder frei); danach bleibt er stehen.
    **Löschen** einer Aufgabe mit bevorstehendem Termin fragt nach und löscht den Termin mit.
  - Bei Serien gilt der Block nur für diesen Termin; der nächste ist wieder ungeplant.
  - Wird der Termin direkt in Google/Outlook verschoben, zeigt die Aufgabe weiter die ursprüngliche Zeit.
- **Kalender-Seite:** Fällige Aufgaben ohne Termin stehen unter dem jeweiligen Tag (überfällige bei heute), mit
  Abhaken; der Titel öffnet die Aufgabe (`/aufgaben/{Id}`). Eingeplante Termine tragen das Abzeichen „Aufgabe“.
- Ablage: Spalten `ListName`, `Priority` (Text, Standard `Normal`), `Notes`, `PlanCalendarId`, `PlanEventId`,
  `PlanStartUtcTicks`, `PlanMinutes` (Migration 7). Logik in `Core/Todos` (`TodoFilter`, `TodoQuickAdd`,
  `TodoScheduling`), Orchestrierung in `Web/Services/TodoCalendarService`.

## Gewohnheiten
Habit-Tracker je Konto unter `/gewohnheiten` (Seitenleiste, am Handy unter „Mehr“ und über die Dashboard-Kachel).
- Übersicht: je Gewohnheit eine ruhige Zeile (Abhaken für heute, Name, Ziel · Serie); ein Tipp auf die Zeile öffnet
  die Details `/gewohnheiten/{id}`. Neu anlegen über „+“ auf der Unterseite `/gewohnheiten/neu`.
- Gewohnheit mit Name, optional Emoji und Ziel **täglich** oder **X-mal pro Woche** (1–7). In den Details: Bearbeiten
  (Name, Emoji, Ziel, nach oben/unten verschieben) und Archivieren (mit Rückfrage). Archivierte stehen eingeklappt
  unter der Liste, behalten ihren Verlauf und lassen sich wiederherstellen oder endgültig löschen (mit Rückfrage).
- **Abhaken** mit einem Tipp auf den runden Knopf (nochmal tippen nimmt es zurück); „Gestern nachtragen“ (bzw.
  rückgängig) in den Details, falls vergessen. Weiter zurück geht bewusst nicht.
- Je Gewohnheit: **Serie** (täglich: Tage in Folge; X/Woche: Wochen in Folge mit erreichtem Ziel; ein heute bzw.
  diese Woche noch offenes Ziel bricht die Serie nicht), Fortschritt der Woche (z. B. 3/4) und eine Punktreihe
  (7 Tage bzw. 4 Wochen). Wochen beginnen am Montag, „heute“ gilt in der Zeitzone des Servers (`TZ`).
- **Dashboard:** Kachel „Gewohnheiten“ (nur wenn es welche gibt) mit Abhaken für heute. **Digest** (Push, Mail, Seite)
  nennt die heute noch offenen, der **Wochenrückblick**, wie viele ihr Wochenziel erreicht haben.
- Ablage: Tabellen `Habit` und `HabitCheck` (ein Eintrag je Gewohnheit und Tag) in der Datenbank des Kontos
  (`SqliteHabitStore`), Logik in `LifeDashboard.Core/Habits` (`HabitTracker`). Im Demo-Modus kommen drei
  Beispiele mit Verlauf dazu.

## Wochenrückblick
Einmal pro Woche eine Zusammenfassung per Mail (E-Mail-Bot) und kurz per Push, einzustellen unter
*Einstellungen → Wochenrückblick* (an/aus, Tag, Uhrzeit; Standard Sonntag 18:00). Vorschau jederzeit unter `/rueckblick`.
- Inhalt: Sport der Woche (Einheiten, km/Zeit gegen die Ziele, Vergleich zur Vorwoche, Serie, Krafttraining-Volumen,
  neue Bestwerte), Aufgaben (erledigt, offen, überfällig, nächste Woche fällig), Gewohnheiten (Ziel erreicht je
  Gewohnheit), Termine der nächsten Woche je Tag,
  Wetter am Montag, Watchlist.
- Ab Freitag zeigt er die laufende Woche, Montag bis Donnerstag die vergangene.
- Dienst `WeeklyReviewScheduler` prüft jede Minute, holt bis zu 2 Stunden nach und schickt je Woche nur einmal.

## Wetter
Vorhersage von [Open-Meteo](https://open-meteo.com) (frei, ohne Schlüssel, Server in Europa). Ohne eigene Wahl gilt
**Wien**, das Wetter funktioniert also sofort. Ort ändern unter *Einstellungen → Wetter* (Schnellwahl der Landeshauptstädte
oder Suche) oder durch Antippen der Wetter-Kachel; dort lässt sich das Wetter auch ausblenden. Übertragen werden nur der
Suchbegriff und die Koordinaten des Orts.
- **Dashboard:** Kachel „Wetter“ mit aktueller Temperatur, Tagesspanne und „Regen ab 15 Uhr“ bzw. „Heute trocken“.
- **Termine im Freien:** Steht in den nächsten 36 Stunden ein Termin wie „Laufen“, „Radtour“, „Tennis“, „Wandern“ im
  Kalender, kommt ein Hinweis bei Regen/Schnee (ab 50 %), Frost oder Hitze, z. B. „Laufen um 18 Uhr – Regen
  wahrscheinlich (70 %)“.
- **Digest:** Zeile „Wetter Wien: ☁️ 4° · 0°/7° · Regen ab 15 Uhr“ plus Termin-Hinweise in Push, Mail und auf der Seite.
- Vorhersagen werden je Ort 15 Minuten zwischengespeichert; im Demo-Modus gibt es feste Demo-Werte ohne Netzwerk.
- Code: `LifeDashboard.Core/Weather` (Codes, Hinweise), `LifeDashboard.Infrastructure/Weather` (Open-Meteo, Demo).

## Finanzen
Seite `/finanzen` (Seitenleiste „Finanzen“). Keine Verbindung zur Bank und keine Zugangsdaten: alles liegt in der
Datenbank des Kontos (Tabellen `Holding` und `BankTransaction`, Migration 4) und ist in der Datensicherung enthalten.
- **Depot:** Positionen mit Symbol (Yahoo-Schreibweise wie in der Watchlist, z. B. `VWCE.DE`), Stückzahl und
  Einstandspreis. Kurse kommen vom selben Anbieter wie die Märkte-Kachel; angezeigt werden Wert, Gewinn/Verlust und
  Tagesveränderung je Position und als Summe je Währung (keine Umrechnung). Beim Anlegen wird geprüft, ob es zum Symbol
  einen Kurs gibt.
- **Budget:** CSV-Export aus dem Online-Banking hochladen (max. 2 MB, UTF-8 oder Windows-1252). Trennzeichen und Spalten
  für Datum, Betrag und Text werden geraten und können geändert werden; die Zuordnung wird gemerkt. Jede Buchung bekommt
  eine ID aus Datum, Betrag und Text, ein erneuter Import desselben Zeitraums legt also nichts doppelt an.
- **Kategorien:** eingebaute Stichwörter für Österreich (BILLA, SPAR, Hofer, ÖBB, Wien Energie, …), Gutschriften ohne
  Treffer gelten als Einkommen. Kategorie je Buchung änderbar; eigene Regeln („Text enthält … → Kategorie“) gehen vor und
  werden sofort auf alle Buchungen angewendet. „Umbuchung“ zählt weder als Einnahme noch als Ausgabe.
- **Limits:** Monatslimit je Kategorie mit Fortschrittsbalken (rot bei Überschreitung).
- Code: `LifeDashboard.Core/Finance` (CSV, Kategorien, Monat, Depot), `SqliteFinanceStore`, `FinanzenPage.razor`.

### Depot aus Trade Republic (`/finanzen/depot`)
- **Hochladen** (`/finanzen/depot/import`): Transaktionsexport aus Trade Republic (Profil → Kontoauszüge →
  Transaktionsexport, CSV). Am einfachsten immer „Alle Transaktionen“ hochladen: Jede Buchung hat einen Schlüssel
  (Transaktions-ID, sonst Fingerabdruck der Zeile); schon Erfasstes wird vor dem Übernehmen als „schon erfasst“
  angezeigt und übersprungen. Jeder Upload landet in der Historie.
- **Auswertung**: Positionen (Durchschnittskosten inkl. Kaufgebühren), realisierte Gewinne, Dividenden, Zinsen,
  Prämien (Saveback, Bonus), Steuern, Gebühren, Erträge je Monat/Jahr, Verteilung nach Land, Währung, Anlageart und
  Position. ETFs zählen bewusst als „ETF“ (keine Durchschau), Krypto als „Krypto“; bei Aktien kommt das Land aus der
  ISIN und die Währung aus Fremdwährungs-Dividenden bzw. dem Land.
- **Verlauf**: Gesamtergebnis seit Beginn (Wert + Verkäufe + Erträge − Käufe, nach Gebühren und Steuern), Rendite pro
  Jahr als interner Zinsfuß (XIRR, berücksichtigt den Zeitpunkt jeder Zahlung, z. B. Sparpläne), Dividendenrendite auf
  den Einstand (letzte 12 Monate), netto angelegt je Monat, darunter alle Buchungen.
- **Dividendenkalender** (Reiter „Erträge“): erwartete Ausschüttungen der nächsten 12 Monate je Monat und Wertpapier.
  Annahme: jede Zahlung der letzten 12 abgeschlossenen Monate wiederholt sich ein Jahr später, je Stück gleich hoch, mit
  der heutigen Stückzahl (Logik: `DividendForecast`). Auf dem Dashboard zeigt die Märkte-Kachel eine Depot-Zeile.
- **Bewertung**: mit dem letzten Orderkurs aus dem Export; wer pro Wertpapier einen Ticker an einem Euro-Handelsplatz
  hinterlegt (z. B. `VWCE.DE`), bekommt den aktuellen Kurs. Art, Land und Währung lassen sich je Wertpapier überschreiben.
- Das Format ist nicht offiziell dokumentiert; der Parser sucht die Spalten über ihre Namen (`datetime`, `category`,
  `type`, `amount`, `currency`, …). Unbekannte Buchungsarten (z. B. Splits) werden angezeigt, aber nicht verrechnet.

## Assistent („Frag das Dashboard“) – vorbereitet, noch nicht eingebunden
Geplant: Fragen wie „Was steht morgen an?“ oder „Wie viel habe ich im November für Lebensmittel ausgegeben?“ beantwortet
ein Sprachmodell aus den eigenen Dashboard-Daten. Bisher gibt es nur den Zugang, **keine Seite und keinen Aufruf**:
- Anbieter: [cortecs](https://docs.cortecs.ai) (OpenAI-kompatible API). Jede Anfrage schickt `eu_native: true` mit, also
  nur Anbieter mit Sitz und Regulierung in der EU. Zusätzlich im cortecs-Projekt unter *Project Settings → Inference*
  EU-Routing fest einstellen.
- Standardmäßig **aus**: Ohne `ASSISTANT_ENABLED=true`, `CORTECS_API_KEY` und `CORTECS_MODEL` in der `.env` verlässt keine
  Anfrage den Server (auch nicht der Verbindungstest). Nur HTTPS-Adressen werden akzeptiert.
- Verbindungstest ohne Tokenverbrauch: `GET /models?eu_native=true` und prüfen, ob das Modell dabei ist.
- Fehler werden ohne Antworttext des Anbieters gemeldet (kein Durchreichen von Details).
- Code: `LifeDashboard.Core/Assistant` (`IAssistantClient`), `LifeDashboard.Infrastructure/Assistant/CortecsAssistantClient.cs`,
  Optionen `Assistant:*` (`AssistantOptions`).

Vor dem Einbinden zu klären: welche Daten ins Modell dürfen (Termine, Aufgaben, Sport, Finanzen; je Konto abschaltbar),
nur Daten des fragenden Kontos, keine Fragen/Antworten im Log, Modell und Prompt je Antwort speichern.

## E-Mail-Bot
Der Bot läuft auf dem eigenen Server (Vorlagen, Zeitplan, Bestätigung, Protokoll). Nur die Zustellung geht über ein
**eigenes Postfach nur für den Bot**, getrennt von den eigenen Adressen. Direkt vom Server zu senden geht nicht:
Heim-Internetanschlüsse (dynamische IP) stehen auf Sperrlisten wie Spamhaus PBL, Gmail/Outlook/GMX lehnen solche Mails ab.

Das Bot-Postfach wird **einmal am Server** eingerichtet und gilt für alle Empfänger. Kostenlos mit einem neuen Gmail-Konto:
1. Neues Google-Konto nur für den Bot anlegen (z. B. `mein-dashboard-bot@gmail.com`).
2. In diesem Konto *Sicherheit → Bestätigung in zwei Schritten* einschalten.
3. Unter `myaccount.google.com/apppasswords` ein App-Passwort erstellen (16 Zeichen).
4. Am Server in `/opt/dashboard/.env` eintragen (fehlen die Zeilen in einer älteren `.env`, einfach anhängen):
   ```
   MAIL_HOST=smtp.gmail.com
   MAIL_PORT=587
   MAIL_USER=mein-dashboard-bot@gmail.com
   MAIL_PASSWORD=abcd efgh ijkl mnop
   MAIL_FROM_NAME=Life Dashboard
   ```
   Dann `docker compose up -d` (übernimmt die neuen Werte).
5. Im Dashboard *Einstellungen → E-Mail-Bot* → „Testmail schicken“; unter *Digest* „Auch per E-Mail“ einschalten.

Der Bot schreibt jedem Benutzer an die Adresse seines Kontos (mit der Registrierung bestätigt), einrichten muss
niemand etwas. Er verschickt: Bestätigung beim Registrieren, „Passwort vergessen“, den Digest und Testmails.

Technik (`src/LifeDashboard.Web/Mail/`):
- Versand mit MailKit (SMTP, Port 465 TLS, sonst STARTTLS). Jeder andere SMTP-Anbieter geht genauso.
- Bot-Postfach aus der Konfiguration (`MailOptions`, Umgebungsvariablen `Mail__*`), nie in der Oberfläche oder in Logs.
- `MailSender` (einer für alle) verschickt, `MailService` (je Konto) schreibt an die Kontoadresse.
- **Mail-Protokoll:** Jeder Sendeversuch landet in `/data/mail-log.db3` (Zeit, Art, Empfänger, Betreff, Ergebnis,
  Antwort des Mailservers; nie der Inhalt; 90 Tage). Admins sehen es unter *Einstellungen → E-Mail-Bot*. Am Server:
  `docker compose exec backup sqlite3 /data/mail-log.db3 "SELECT * FROM MailLog ORDER BY Id DESC LIMIT 20"`.
- Lehnt das Postfach die Anmeldung ab (`535`): bei GMX/WEB.DE in den Postfach-Einstellungen „POP3/IMAP-Abruf“
  erlauben, bei Gmail ein App-Passwort verwenden.
- Von Links in Mails wird nur ein SHA-256-Hash gespeichert (`Security/OneTimeToken`). Je Adresse und Mail-Art
  höchstens eine Konto-Mail alle 2 Minuten (Schutz vor Mail-Bomben über das Registrierungsformular).
  Logs enthalten weder Adressen noch Inhalte.
- Digest per Mail zu denselben Uhrzeiten wie der Push (`DigestPushService`), Vorlagen in `MailTemplates`
  (HTML mit Inline-Styles plus Textfassung, alle Werte HTML-kodiert). Neue Nachrichtenarten: Vorlage in
  `MailTemplates` + Methode in `MailService`.

## Betrieb

| Aufgabe | Befehl (in `/opt/dashboard`) |
|---|---|
| Update (sichert vorher) | `./deploy/update.sh` |
| Status | `docker compose ps` |
| Logs | `docker compose logs -f app` |
| Admin-Passwort ändern | `./deploy/set-password.sh` (alle anderen: „Passwort vergessen“ auf der Login-Seite) |
| Jetzt sichern | `docker compose exec backup backup.sh` |
| Sicherungen anzeigen | `docker compose exec backup restore.sh --list` |

Updates nur über PR → merge → `./deploy/update.sh` (nicht direkt auf dem Server entwickeln).

> Im `Dockerfile` läuft `dotnet publish` bewusst **ohne** `--no-restore`. Das .NET-10-SDK nimmt das Paket mit
> `blazor.web.js` erst auf, wenn es die `.razor`-Dateien sieht. Mit `--no-restore` fehlt das Skript (404), und alle Seiten
> sind nur statisch: Knöpfe reagieren nicht, Kacheln bleiben bei „Lädt …“. Prüfen: `curl -s -o /dev/null -w "%{http_code}" http://127.0.0.1:8090/_framework/blazor.web.js` muss `200` liefern.

### Datensicherung

Jede Nacht um `BACKUP_TIME` (Standard 03:15, nach der Sicherung der Gutachten-App) entsteht
`dashboard-JJJJ-MM-TT_HHMM.tar.gz` in `BACKUP_DIR` (Server: `/srv/dashboard-backup`), aufbewahrt `BACKUP_KEEP_DAYS` Tage.
Inhalt: `accounts.json`, `mail-log.db3`, je Konto eine konsistente Kopie der SQLite-Datenbank (`sqlite3 .backup` mit
Integritätsprüfung) und die `secrets.dat`, die Schlüssel aus `keys/` und die Zertifizierungsstelle des Proxys.
Sicherungen aus der Zeit vor den Benutzerkonten lassen sich ebenfalls zurückspielen (die App übernimmt die Daten beim
Start wieder ins Admin-Konto).

> Die Sicherung enthält die Tokens **und** die Schlüssel dazu. Sie ist so vertraulich wie die Konten selbst:
> Ordner nur für root lesbar lassen und Kopien nicht unverschlüsselt in eine Cloud legen.

Wiederherstellen:
```bash
docker compose stop app
docker compose exec backup restore.sh dashboard-2026-12-07_0315.tar.gz
docker compose start app
```
Nach einem Totalausfall zusätzlich die Zertifizierungsstelle zurückspielen (sonst neues Root-Zertifikat auf allen
Geräten): Ordner `caddy-pki` aus der Sicherung nach `/data/caddy/pki` im Volume `dashboard_caddy-data` kopieren,
bevor der Proxy zum ersten Mal startet.

### Speicherbedarf

Grenzen in `docker-compose.yml`: App 768 MB, Proxy 128 MB, Backup 64 MB. Im Leerlauf braucht die App etwa 40–150 MB.
Das Bauen (`dotnet publish`) braucht kurzzeitig rund 1,5 GB, deshalb nie parallel zum Bauen der Gutachten-App.

## Sicherheit

- Login-Pflicht für alle Seiten, Exporte und Konto-Endpunkte (Ausnahmen: `/login`, `/registrieren`,
  `/passwort-vergessen`, `/passwort/neu`, `/konto/bestaetigen`, `/health`, statische Dateien).
- Daten je Konto getrennt (eigene Datenbank, eigene `secrets.dat`, eigener DI-Container). Ohne gültige Anmeldung
  gibt es keine Dienste, statt versehentlich die eines anderen Kontos.
- Passwörter nur als PBKDF2-SHA256-Hash (600 000 Iterationen); Sperre einer Adresse nach 5 Fehlversuchen.
  Antworten bei Registrierung, Login und „Passwort vergessen“ verraten nicht, ob es eine Adresse gibt.
- Login-Cookie `HttpOnly`, `Secure` (über den Proxy), `SameSite=Lax`, 30 Tage gleitend gültig; wird bei jeder
  Anfrage gegen das Konto geprüft (gelöscht, gesperrt oder Passwort geändert → abgemeldet).
- OAuth mit State (CSRF-Schutz) und PKCE; der Zwischenstand liegt verschlüsselt und 10 Minuten gültig in einem Cookie
  und gilt nur für das Konto, das die Anmeldung gestartet hat.
- Tokens und ICS-Links nur verschlüsselt in `secrets.dat`, nie in SQLite oder im Log.
- App-Port nur an `127.0.0.1` gebunden; von außen nur über den Proxy auf 8443 erreichbar.
- Die Schlüssel in `/data/keys` liegen unverschlüsselt im Volume (Hinweis beim Start im Log). Sie sind nur im
  Docker-Volume des Servers und in der Sicherung vorhanden.

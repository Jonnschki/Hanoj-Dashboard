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
anmelden. Danach funktioniert alles auch über die Adresse im Heimnetz; die Tokens liegen auf dem Server.

Rückleitungsadressen (bei den Anbietern eintragen):

| Anbieter | Wo | Einstellung |
|---|---|---|
| Microsoft 365 | entra.microsoft.com → App-Registrierungen → (bestehende App) → Authentifizierung | Plattform **„Web“** hinzufügen, Umleitungs-URI `https://dashboard.tailnet-name.ts.net/konten/microsoft/callback`. Unter *Zertifikate & Geheimnisse* einen **geheimen Clientschlüssel** anlegen → `MICROSOFT_CLIENT_SECRET`. Client-ID → `MICROSOFT_CLIENT_ID`, Verzeichnis-ID → `MICROSOFT_TENANT_ID` |
| Google | console.cloud.google.com → APIs & Dienste → Anmeldedaten | Neuen OAuth-Client vom Typ **„Webanwendung“** anlegen (der Desktop-Client der App funktioniert hier nicht), autorisierte Weiterleitungs-URI `https://dashboard.tailnet-name.ts.net/konten/google/callback` → `GOOGLE_CLIENT_ID`, `GOOGLE_CLIENT_SECRET` |
| Strava | strava.com/settings/api | *Authorization Callback Domain* auf `dashboard.tailnet-name.ts.net` ändern (Strava prüft nur die Domain; `localhost` für die Windows-App bleibt laut Strava immer erlaubt) → Client-ID und Client-Secret unter *Einstellungen → Strava & Sport* speichern (verschlüsselt in `secrets.dat`, ersetzt `STRAVA_CLIENT_ID`/`STRAVA_CLIENT_SECRET` aus der `.env`) |

Nach dem Ändern der `.env`: `docker compose up -d app`.

> Noch nicht gegen die echten Anbieter getestet (wie bei der App: Abläufe sind mit simulierten Servern getestet).
> Falls Google die `ts.net`-Adresse ablehnt, steht die Meldung direkt in der Google-Konsole beim Speichern der URI.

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

## Aufgaben
Einfache To-do-Liste je Konto unter `/aufgaben` (Seitenleiste „Aufgaben“, am Handy über die Dashboard-Kachel).
- Aufgabe mit Titel, optional Datum und Uhrzeit. Gruppiert nach Überfällig, Heute, Demnächst, Ohne Datum.
  Abhaken, „Morgen“ (verschieben) und Löschen direkt in der Liste; Erledigte bleiben 7 Tage sichtbar und werden nach
  30 Tagen gelöscht.
- **Erinnerung:** Aufgaben mit Uhrzeit schicken zur fälligen Zeit einen Push (Dienst `TodoReminderService`, prüft jede
  Minute, holt nach einem Neustart bis zu 2 Stunden nach, jede Aufgabe nur einmal; neue Fälligkeit = neue Erinnerung).
- **Dashboard und Digest:** Kachel „Aufgaben“ mit den heute fälligen; Digest (Push, Mail, Seite) nennt fällige und
  überfällige Aufgaben.
- Ablage: Tabelle `Todo` in der Datenbank des Kontos (`SqliteTodoStore`), Logik in `LifeDashboard.Core/Todos`.

## Wochenrückblick
Einmal pro Woche eine Zusammenfassung per Mail (E-Mail-Bot) und kurz per Push, einzustellen unter
*Einstellungen → Wochenrückblick* (an/aus, Tag, Uhrzeit; Standard Sonntag 18:00). Vorschau jederzeit unter `/rueckblick`.
- Inhalt: Sport der Woche (Einheiten, km/Zeit gegen die Ziele, Vergleich zur Vorwoche, Serie, Krafttraining-Volumen,
  neue Bestwerte), Aufgaben (erledigt, offen, überfällig, nächste Woche fällig), Termine der nächsten Woche je Tag,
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

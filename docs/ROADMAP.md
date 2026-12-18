# Roadmap

| Phase | Inhalt | Status |
|---|---|---|
| 0 | **Skelett**: Solution, Struktur, DI, Navigation, Platzhalter-UI, Tests-Gerüst, CI, Doku | ✅ erledigt |
| 1 | **Persistenz & Ledger**: `SqliteSyncLedger` (sqlite-net-pcl), Migrationen, Einstellungen speichern (Kalenderauswahl, Regeln, Sport-Zielkalender, Watchlist, Digest-Uhrzeit), Sync-Run-Historie | ✅ erledigt |
| 2a | **Fremde Kalender per ICS-Abo** (read-only): Parser (Serien, Zeitzonen, Ganztags), Provider, Verwaltung in den Einstellungen, Link nur im sicheren Speicher | ✅ erledigt |
| 2c | **Börse + News**: Yahoo Finance mit Finnhub-Fallback, Schlagzeilen aus offiziellen RSS-Feeds (AT/DE/EU/international) mit Relevanz-Ranking | ✅ erledigt |
| 2b | **Microsoft-Auth + Outlook** lesen/schreiben: MSAL (System-Browser, Token-Cache in SecureStorage), Graph per REST, Marker als Extended Property | ✅ Code + Tests; echter Login wartet auf deine App-Registrierung |
| 3 | **Google-Auth + Google Calendar** lesen/schreiben (OAuth Code + PKCE über 127.0.0.1, `extendedProperties.private`) | ✅ Code + Tests; echter Login wartet auf deine App-Registrierung |
| 4 | **Sync-Engine produktiv**: Graph/Google-Writer mit Marker ✅; Löschungen einzeln aus dem Report bestätigen ✅; offen: Einzelabfrage vor Löschung | 🟡 |
| 5 | **Strava-Import → Kalender**: OAuth, Paging, Token-Refresh, Rate-Limit-Handling. Web: Zugangsdaten in den Einstellungen, lokaler Speicher, Hevy-Sätze, Auswertungen (Wochenziel, Serie, Ausdauer, Kraft) | ✅ Code + Tests; echter Login wartet auf deine App-Registrierung |
| 6 | **Export**: Termine (Excel/CSV), Sport (12 Monate), Sync-Protokoll | ✅ erledigt |
| 7 | **Daily Digest**: Windows-Benachrichtigung zur eingestellten Uhrzeit (solange die App läuft bzw. beim ersten Start danach), mit Schlagzeilen. Web: Push zu mehreren Uhrzeiten, Quellen und Themen wählbar | ✅ Windows · Web (iPhone per Push) |
| 8 | **Windows-Release**: eigenständiges Paket, Installations-/Deinstallationsskript, Startmenü | ✅ erledigt |
| 10 | **Web-Version** für den eigenen Server: Blazor (`src/LifeDashboard.Web`), Login für einen Benutzer, OAuth über Web-Rückleitung, Tokens verschlüsselt, Docker-Stack mit Caddy auf 8443, nächtliches Backup, `deploy/`-Skripte ([docs/WEB.md](WEB.md)) | ✅ lokal getestet; Einrichtung auf dem Server und echte Logins offen |
| 11 | **Aufgaben** (Web): To-do-Liste mit Push-Erinnerung zur Uhrzeit, Dashboard-Kachel, Digest; wiederkehrende Aufgaben (täglich, Mo–Fr, wöchentlich, monatlich), Bearbeiten in der Liste | ✅ erledigt |
| 12 | **Gewohnheiten** (Web): täglich oder X-mal pro Woche, Abhaken heute/gestern, Serien, Wochenfortschritt, Punktreihe, Dashboard-Kachel, Digest und Wochenrückblick | ✅ erledigt |
| 13 | **Termine im Dashboard anlegen und bearbeiten** (Kalender-Seite, nur eigene Kalender, Spiegelungen/fremde read-only, Löschen mit Bestätigung; Logik in `Core/CalendarEditing`) | ✅ Code + Tests; mit echtem Google-Konto noch zu prüfen |
| 14 | **Aufgaben-Management mit Kalender**: Listen, Wichtigkeit, Notizen, Schnelleingabe (`#Liste`, `!`), Filter und Suche; Aufgaben als Zeitblock im eigenen Kalender einplanen (freie Zeiten vorgeschlagen), fällige Aufgaben in der Kalenderansicht | ✅ Code + Tests; mit echtem Google-Konto noch zu prüfen |
| 15 | **Trade-Republic-Depot**: Transaktionsexport (CSV) hochladen, Abgleich neu/schon erfasst (Transaktions-ID bzw. Fingerabdruck), Positionen mit Durchschnittskosten, realisierte Gewinne, Dividenden/Zinsen/Prämien, Steuern/Gebühren, Verteilung nach Ländern, Währungen, Anlageart (Logik in `Core/Finance/Broker`) | ✅ Code + Tests mit Musterdatei; mit echtem Export noch zu prüfen |
| 9 | **iPhone**: TestFlight-Pipeline (GitHub Actions auf macOS) oder lokaler Mac-Build; MSAL-/OAuth-Callbacks für iOS, `UNUserNotificationCenter` | ⏳ wartet auf Entscheidung Mac/Apple-Developer-Account |

## Offene Punkte

- **Erster echter Login** bei Microsoft/Google/Strava ist noch nicht gegen die echten Dienste geprüft (braucht deine App-Registrierungen). Alle Abläufe sind mit simulierten Servern getestet und gegen die Anbieter-Dokumentation abgeglichen; Schritt-für-Schritt-Anleitung (zuerst Google) in docs/WEB.md, „Konten verbinden“.
- Täglicher Digest ohne laufende App (z. B. per Windows-Aufgabenplanung) ist bewusst nicht umgesetzt (Vorgabe: kein Hintergrunddienst).
- Konfliktstrategie und Sync-Fenster stehen weiterhin in `appsettings.json` (bewusst nicht in der UI).

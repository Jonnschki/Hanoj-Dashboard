# Archiv: Windows-App (eingefroren)

Die .NET-MAUI-App (Windows/iPhone) wird **nicht mehr weiterentwickelt**. Weiter geht es nur mit der Web-App
(`src/LifeDashboard.Web`).

- Inhalt: `LifeDashboard.App/` (App) und `scripts/` (Installations-Skripte), Stand zum Zeitpunkt der Archivierung.
- Nicht mehr in `LifeDashboard.slnx` und nicht in der CI. Hier wird **nichts mehr geändert**.
- Die Projektverweise zeigen noch auf `..\LifeDashboard.Core` usw. und passen nach dem Verschieben nicht mehr;
  die App lässt sich so nicht mehr bauen. Wer sie doch noch einmal braucht, nimmt den Git-Stand vor der Archivierung.
- Die früher geteilten Dienste (`SyncCoordinator`, `NewsCoordinator`, `DigestService`) gehören jetzt der Web-App
  (`src/LifeDashboard.Web/Services/`).

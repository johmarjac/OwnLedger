# OneDrive einrichten

Nur für alle, die OwnLedger bauen oder veröffentlichen. Wer die App benutzt, braucht das nicht.

Microsoft verlangt, dass sich jede App einmal registriert. Die dabei vergebene Kennung ist kein Geheimnis. Solange sie in `src/Storage/OneDrive/OneDriveZugang.cs` leer ist, zeigt OwnLedger OneDrive nicht an.

## Registrieren

1. Unter https://entra.microsoft.com anmelden. Dafür braucht es ein Verzeichnis, zum Beispiel aus Microsoft 365 oder Azure.
2. „App-Registrierungen“, „Neue Registrierung“.
3. Name: `OwnLedger`. So heißt später auch der Ordner im OneDrive.
4. Kontotypen: beliebiges Verzeichnis **und** persönliche Microsoft-Konten.
5. Registrieren und die **Anwendungs-ID (Client)** notieren.
6. „Authentifizierung“, Plattform „Mobilgerät- und Desktopanwendungen“ hinzufügen, mit genau diesen beiden Umleitungs-URIs:
   - `http://localhost`
   - `de.ownledger.app://anmeldung`
7. „API-Berechtigungen“, Microsoft Graph, delegiert: `Files.ReadWrite.AppFolder` und `offline_access`. Mehr Rechte braucht die App nicht.

Ein Geheimnis oder Zertifikat wird nicht angelegt. Ändert sich die Kennung der Android-App ([#2](https://github.com/johmarjac/OwnLedger/issues/2)), muss die zweite Adresse hier, in `MainActivity.cs` und in der Registrierung mitgeändert werden.

## Eintragen

Die Anwendungs-ID in `OneDriveZugang.Registriert` eintragen und beide Apps neu bauen.

Quellen: [App registrieren](https://learn.microsoft.com/entra/identity-platform/quickstart-register-app), [Umleitungs-URIs](https://learn.microsoft.com/entra/identity-platform/reply-url), [App-Ordner](https://learn.microsoft.com/graph/onedrive-sharepoint-appfolder)

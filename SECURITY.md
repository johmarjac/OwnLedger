# Sicherheit

## Lücken melden

Bitte nicht als öffentliches Issue, sondern über „Report a vulnerability“ im Reiter Security dieses Repositorys. Keine echten Buchhaltungsdaten mitschicken.

## Wie die Daten geschützt sind

- Ein zufälliger Datenschlüssel verschlüsselt Datenbank (SQLite3 Multiple Ciphers, ChaCha20-Poly1305) und Belege.
- Er liegt zweimal verpackt vor: mit dem Passwort und mit dem Wiederherstellungsschlüssel. Aus dem Passwort wird der Schlüssel mit Argon2id abgeleitet (128 MiB, 3 Durchläufe). Das Passwort selbst wird nirgends gespeichert.
- Entsperren per Biometrie ist freiwillig und nutzt den Schlüsselspeicher des Betriebssystems.
- Im Ordner zum Synchronisieren und in Sicherungen liegen nur verschlüsselte Dateien.
- Es gibt keine Telemetrie, und Protokolle enthalten keine Geschäftsdaten. Verbindungen baut die App nur für Updates und für OneDrive auf.
- **Updates:** Einmal am Tag fragt die App bei GitHub nach der neuesten Version. GitHub sieht dabei die IP-Adresse, Daten aus der Buchhaltung werden nicht übertragen. Das lässt sich in den Einstellungen abschalten. Installiert wird nur, was mit dem Schlüssel des Entwicklers unterschrieben ist (RSA-4096, `SHA256SUMS.sig`). Auf Android prüft das System die Signatur zusätzlich selbst.
- **OneDrive:** Das Synchronisieren darüber ist freiwillig. Es spricht nur mit Microsoft, überträgt nur verschlüsselte Dateien und darf nur auf den eigenen App-Ordner zugreifen (`Files.ReadWrite.AppFolder`). Angemeldet wird im Browser (OAuth 2.0 mit PKCE), OwnLedger sieht das Microsoft-Passwort nicht. Das Anmeldetoken liegt verschlüsselt auf dem Gerät, geschützt vom Android Keystore oder von Windows (DPAPI).
- Microsoft sieht dabei den Namen des Tresors, Dateigrößen und Zeitpunkte.
- Das Fehlerprotokoll bleibt auf dem Gerät. Es enthält Fehlerarten, Programmstellen und Fehlernummern, keine Meldungstexte und keine Geschäftsdaten. Nur der Benutzer kann es weitergeben.

## Was nicht geschützt ist

- **Schadsoftware auf dem entsperrten Gerät** kann mitlesen, was die App anzeigt.
- **Exporte in offenen Formaten** (Vollexport, CSV, PDF, geöffnete Belege) sind unverschlüsselt.
- **Ein zurückgespielter alter Stand:** Das verkettete Änderungsprotokoll zeigt nachträgliche Änderungen, aber nicht, dass eine ganze ältere Datei eingespielt wurde.
- **Passwort und Wiederherstellungsschlüssel beide verloren:** Dann sind die Daten nicht mehr lesbar.

Eine unabhängige Sicherheitsprüfung hat noch nicht stattgefunden.

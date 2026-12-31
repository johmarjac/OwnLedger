# Sicherheit

## Lücken melden

Bitte nicht als öffentliches Issue, sondern über „Report a vulnerability“ im Reiter Security dieses Repositorys. Keine echten Buchhaltungsdaten mitschicken.

## Wie die Daten geschützt sind

- Ein zufälliger Datenschlüssel verschlüsselt Datenbank (SQLite3 Multiple Ciphers, ChaCha20-Poly1305) und Belege.
- Er liegt zweimal verpackt vor: mit dem Passwort und mit dem Wiederherstellungsschlüssel. Aus dem Passwort wird der Schlüssel mit Argon2id abgeleitet (128 MiB, 3 Durchläufe). Das Passwort selbst wird nirgends gespeichert.
- Entsperren per Biometrie ist freiwillig und nutzt den Schlüsselspeicher des Betriebssystems.
- Im Abgleichordner und in Sicherungen liegen nur verschlüsselte Dateien.
- Die App sendet nichts. Es gibt keine Telemetrie, und Protokolle enthalten keine Geschäftsdaten.

## Was nicht geschützt ist

- **Schadsoftware auf dem entsperrten Gerät** kann mitlesen, was die App anzeigt.
- **Exporte in offenen Formaten** (Vollexport, CSV, PDF, geöffnete Belege) sind unverschlüsselt.
- **Ein zurückgespielter alter Stand:** Das verkettete Änderungsprotokoll zeigt nachträgliche Änderungen, aber nicht, dass eine ganze ältere Datei eingespielt wurde.
- **Passwort und Wiederherstellungsschlüssel beide verloren:** Dann sind die Daten nicht mehr lesbar.

Eine unabhängige Sicherheitsprüfung hat noch nicht stattgefunden.

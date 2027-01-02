# OwnLedger

Freie Buchhaltung für Selbstständige und Kleinunternehmen in Deutschland. Läuft lokal auf Windows und Android, ohne Konto, ohne Cloud-Zwang, ohne Telemetrie.

**Stand:** Vorabversion. Buchungen, Belege, Rechnungen mit E-Rechnung, Bankimport, EÜR und Umsatzsteuer funktionieren. Die Steuerlogik ist noch nicht fachkundig geprüft ([#1](https://github.com/johmarjac/OwnLedger/issues/1)), deshalb noch nicht für die echte Buchhaltung geeignet.

## Was es kann

- Einnahmen, Ausgaben, Privatvorgänge und Umbuchungen, mit Belegen und Wiederholungen
- Kleinunternehmer und Regelbesteuerung, Ist- und Soll-Versteuerung, EU-Umsätze und § 13b UStG
- Rechnungen als PDF/A-3 mit ZUGFeRD oder als XRechnung, Storno und Gutschrift, empfangene E-Rechnungen lesen
- Angebote, aus denen eine Rechnung wird, und Mahnungen
- Belegsuche über den Text: PDF-Text und Texterkennung für Fotos und Scans, alles auf dem Gerät
- Kontoumsätze aus CSV, Excel und CAMT.053 mit Vorschlägen zur Zuordnung
- Anlagenverzeichnis mit Abschreibung
- EÜR und Umsatzsteuer mit Zeilen und Kennzahlen, jeder Betrag bis zur Buchung nachvollziehbar. Übermittelt wird nichts, die Werte trägst du in ELSTER ein.
- Zusammenfassende Meldung, DATEV-Export mit SKR03 und SKR04, Export für die Betriebsprüfung und Vorlage für die Verfahrensdokumentation
- Alles verschlüsselt auf dem Gerät. Synchronisieren über einen eigenen Ordner oder direkt über OneDrive, Google Drive, Nextcloud, S3, SFTP oder FTP, verschlüsselte Sicherung, Vollexport in offenen Formaten

- Findet und installiert neue Versionen selbst, abschaltbar

Website mit Download: <https://johmarjac.github.io/OwnLedger/>. Sie liegt in `website/` und wird bei jeder Änderung und nach jeder Veröffentlichung neu gebaut.

Anleitung: [docs/Handbuch.md](docs/Handbuch.md). Sicherheit und Meldung von Lücken: [SECURITY.md](SECURITY.md).

## Aufbau

| Projekt | Aufgabe |
|---|---|
| `src/Domain` | Fachobjekte und Regeln, ohne Fremdpakete |
| `src/Application` | Anwendungsfälle, Schnittstellen, Modulverwaltung |
| `src/Infrastructure` | Datenbank, PDF, E-Rechnung, Import |
| `src/Security` | Schlüssel und Verschlüsselung |
| `src/Storage` | Speicherorte, Synchronisieren, Backup, Geräteeinstellungen |
| `src/Presentation` | Oberfläche und Design, für beide Plattformen gleich |
| `src/App.Windows`, `src/App.Android` | Start und Verdrahtung |

Welche Schicht worauf verweisen darf, steht in [docs/Projektauftrag.md](docs/Projektauftrag.md) und wird von `tests/Architektur.Tests` geprüft.

`prototyp/` enthält den Wegwerf-Prototyp aus Paket 1.1, mit dem Avalonia auf echten Geräten geprüft wird. Er ist nicht Teil der App.

## Bauen

Benötigt das .NET-10-SDK, für Android zusätzlich `dotnet workload install android`, das Android-SDK (Plattform 36) und ein JDK 21.

```
export AVALONIA_TELEMETRY_OPTOUT=1    # Avalonia sendet beim Bauen sonst Nutzungsdaten
dotnet test Tests.slnf
dotnet run --project src/App.Windows -f net10.0
dotnet build src/App.Android -p:AndroidSdkDirectory=<Pfad>
```

## Veröffentlichen

Die Version steht nur in `Directory.Build.props`. Die App zeigt sie auf jeder Seite, auf der Sperrseite und im Fenstertitel.

1. Version erhöhen, committen und pushen.
2. `pwsh werkzeuge/veroeffentlichen.ps1 -Notizen <Datei.md>` ausführen.

Das Skript baut auf dem eigenen PC: Es prüft den Stand, lässt alle Tests laufen, baut und prüft die Android- und die Windows-App und legt das Release mit Prüfsummen auf GitHub an. Den Signaturschlüssel erwartet es außerhalb des Projekts. Wie man ihn sichert und auf einem anderen PC einrichtet, steht in [docs/Signaturschluessel.md](docs/Signaturschluessel.md). Nach geänderten Paketen vorher `werkzeuge/lizenzen.sh` ausführen.

## Lizenz

[GPL-3.0](LICENSE). Die Lizenzen der enthaltenen Bausteine stehen in [Lizenzen.txt](src/Presentation/Lizenzen/Lizenzen.txt) und lassen sich in der App unter Einstellungen speichern.

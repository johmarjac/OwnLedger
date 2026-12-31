# OwnLedger

Freie Buchhaltung für Selbstständige und Kleinunternehmen in Deutschland. Läuft lokal auf Windows und Android, ohne Konto, ohne Cloud-Zwang, ohne Telemetrie.

**Stand:** Projektgerüst (Paket 1.2). Noch nicht für echte Buchhaltung geeignet.

## Aufbau

| Projekt | Aufgabe |
|---|---|
| `src/Domain` | Fachobjekte und Regeln, ohne Fremdpakete |
| `src/Application` | Anwendungsfälle, Schnittstellen, Modulverwaltung |
| `src/Infrastructure` | Datenbank, PDF, E-Rechnung, Import |
| `src/Security` | Schlüssel und Verschlüsselung |
| `src/Storage` | Speicherorte, Abgleich, Backup, Geräteeinstellungen |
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

## Lizenz

[GPL-3.0](LICENSE)

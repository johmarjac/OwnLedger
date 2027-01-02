# OwnLedger: Projektauftrag v2

Stand: 31.12.2026. Ersetzt die erste Fassung.

## 1. Ziel

Eine kostenlose, quelloffene Buchhaltung für Selbstständige, Freiberufler und Einzelunternehmen in Deutschland. Sie läuft lokal, ohne Konto, ohne Cloud-Zwang und ohne Telemetrie. Alle Daten liegen verschlüsselt beim Benutzer.

## 2. Entscheidungen

| Thema | Entscheidung |
|---|---|
| Land | Nur Deutschland. Steuerregeln liegen als versionierte Daten mit Gültigkeitszeitraum vor, nicht fest im Code. |
| Steuerstatus | Kleinunternehmer (§ 19 UStG) und Regelbesteuerung ab Version 1 |
| ELSTER | Werte je Formularfeld anzeigen, Übertragung durch den Benutzer. Kein Direktversand in Version 1. |
| Plattformen | Windows und Android, beide mit vollem Funktionsumfang |
| Design | Eigenes modernes Design, hell und dunkel, auf Windows und Android identisch. Ersetzt Material Design 3 aus der ersten Fassung. |
| Nutzung | Eine Person, mehrere Geräte, nicht gleichzeitig |
| Unternehmen | Eine Buchhaltung (Datei) je Unternehmen |
| Lizenz | GPLv3 |
| Team | Ein Entwickler, der die Software auch selbst einsetzt |

**Noch offen:** Die Steuerlogik braucht vor der ersten Veröffentlichung eine fachkundige Prüfung. Dafür ist bisher niemand vorgesehen.

## 3. Umfang

### Version 1

- **Tresor:** Anlegen, Öffnen, Sperren, Wiederherstellungsschlüssel, Backup und Wiederherstellung
- **Stammdaten:** Unternehmen, Steuerstatus mit Gültigkeitsdatum, Kunden, Lieferanten, Kategorien, Geschäftsbereiche
- **Geldkonten:** Bank, Kasse, PayPal usw. mit Salden und Umbuchungen
- **Buchungen:** Einnahmen, Ausgaben, Privatentnahmen und -einlagen, private Nutzungsanteile, Wiederholungen, Storno, Änderungsprotokoll
- **Belege:** PDF- und Bildimport, Kamera, Zuordnung, Suche in Metadaten
- **Rechnungen:** Entwurf, Festschreiben, Nummernkreise, Storno, Teilzahlung, PDF
- **E-Rechnung:** XRechnung und ZUGFeRD erstellen, empfangen, lesbar anzeigen und prüfen
- **Zahlungen:** CSV-Bankimport und Abgleich mit offenen Rechnungen
- **Steuern:** EÜR, Umsatzsteuer-Werte (Ist- und Soll-Versteuerung, Reverse Charge), Wächter für die Kleinunternehmergrenzen
- **Export:** Vollexport aller Daten samt Belegen in offenen Formaten
- **Dashboard:** feste Kacheln, einzeln ein- und ausblendbar

### Version 1.x

- Anlagen und AfA (linear, degressiv, GWG, Sammelposten), umgesetzt
- Angebote und Umwandlung in Rechnungen, umgesetzt
- Kontenrahmen SKR03/SKR04 und DATEV-Export, umgesetzt, Import bei einer Kanzlei noch ungeprüft
- Zusammenfassende Meldung, Mahnungen, CAMT.053, umgesetzt
- Prüferexport und Vorlage für die Verfahrensdokumentation, umgesetzt
- OCR und Volltextsuche in Belegen, lokal auf dem Gerät, umgesetzt, unter Windows noch ungeprüft
- Abgleich direkt über OneDrive, freiwillig, auf ausdrücklichen Wunsch. Umgesetzt (docs/OneDrive.md)
- Abgleich direkt über Nextcloud, S3, SFTP und FTP, auf ausdrücklichen Wunsch. Umgesetzt und mit echten Servern erprobt (Nextcloud 35, OpenSSH, vsftpd, ProFTPD, S3 mit einem Testserver). Wiederholen mit `EchteServerTests`
- Abgleich über Google Drive: umgesetzt und registriert, unter Windows und Android mit echtem Konto erprobt (docs/GoogleDrive.md)

### Später

Projekte und Zeiterfassung, Warenwirtschaft, Reisekosten, MT940, frei anordenbares Dashboard, eigene Cloud-Anbindungen, ELSTER-Direktversand

### Ausgeschlossen

- Kassensystem
- Lohnabrechnung
- Doppelte Buchführung und Bilanz, damit auch GmbH und UG
- Gleichzeitiger Mehrbenutzerbetrieb
- Werbeaussagen wie „GoBD-zertifiziert“

## 4. Architektur

### Schichten

| Projekt | Aufgabe | Darf verweisen auf |
|---|---|---|
| Domain | Fachobjekte und Regeln, ohne externe Pakete | nichts |
| Application | Anwendungsfälle und Schnittstellen | Domain |
| Infrastructure | SQLite, PDF, E-Rechnung, Import | Application |
| Security | Schlüssel, Verschlüsselung | Application |
| Storage | Speicherorte, Abgleich, Backup | Application |
| Presentation | Oberfläche und ViewModels (MVVM) | Application |
| App.Windows / App.Android | Start, Verdrahtung, Kamera, Biometrie | alle |

Module werden mit der App ausgeliefert und lassen sich ein- und ausschalten. Nachladbare Plugins gibt es nicht: Fremdcode hätte Zugriff auf die entschlüsselten Daten.

### Bibliotheken

| Zweck | Wahl | Lizenz | Hinweis |
|---|---|---|---|
| Oberfläche | Avalonia 12 | MIT | Entschieden nach Paket 1.1: Der Prototyp lief auf einem Pixel mit Android 17, .NET MAUI wird nicht gebraucht. |
| Datenbank | SQLite3 Multiple Ciphers | MIT | Verschlüsselt mit ChaCha20-Poly1305, enthält Android-Binärdateien |
| Schlüsselableitung | NSec (libsodium) | MIT | Argon2id. libsodium enthält Android-Binärdateien. |
| PDF | PDFsharp 6.2.4 | MIT | Ab 6.5 unter AGPL-3.0. Version festschreiben oder AGPL bewusst akzeptieren. |
| E-Rechnung | eigener Code | GPL-3.0 | Statt FacturX-csharp, siehe Issue #4. Geprüft mit dem KoSIT-Validator in jedem CI-Lauf. |

Nicht verwenden: **QuestPDF** (keine freie Lizenz, im Paket keine Android-Binärdateien) und **FactoorSharp** (kostenpflichtig).

### Tresor

```
MeineBuchhaltung/
  buch.dbx          Kopf (Salt, Argon2-Parameter, verpackte Schlüssel) + verschlüsselte SQLite-Datenbank
  belege/<id>.bin   einzeln verschlüsselt, zufällige Namen
  backups/          ältere Stände
```

- Ein zufälliger Datenschlüssel verschlüsselt Datenbank und Belege. Er liegt zweimal verpackt im Kopf: einmal mit dem Masterpasswort, einmal mit dem Wiederherstellungsschlüssel. Ein Passwortwechsel braucht so keine Neuverschlüsselung.
- Belege liegen getrennt, damit eine kleine Buchung nicht den gesamten Bestand neu synchronisiert.
- Für Weitergabe und für Speicheranbieter ohne Ordnerzugriff gibt es den Export als eine Datei.

### Speichern und Abgleich

- Die App arbeitet immer auf einer verschlüsselten lokalen Kopie, nie direkt auf WebDAV, SMB oder SAF.
- Jeder Stand trägt eine ID und die ID seines Vorgängers.
- Vor dem Zurückschreiben prüft die App, ob der Zielstand noch der erwartete ist. Wenn nicht, bleiben beide Stände erhalten und der Benutzer entscheidet. Automatisch zusammengeführt wird nicht.
- Sperrdateien sind nur ein Hinweis, da Syncthing und Clouds sie verzögert übertragen.
- **Rechnungsnummern:** Jedes Gerät erhält einen eigenen Nummernkreis. Sonst könnten zwei Geräte offline dieselbe Nummer vergeben.

### Nachvollziehbarkeit

- Festgeschriebene Buchungen, Rechnungen und Originalbelege werden nicht geändert, nur storniert oder ergänzt.
- Das Änderungsprotokoll ist per Hash verkettet. Das macht nachträgliche Änderungen erkennbar, verhindert aber nicht das Einspielen eines alten Backups.

### Beträge

Beträge werden als ganze Cent gespeichert, nie als Gleitkommazahl. Mengen, Einzelpreise und Steuersätze sind Dezimalzahlen mit festgelegter Rundungsregel.

## 5. Rechtsstand

Aus Sekundärquellen zusammengetragen. Vor der Umsetzung am Gesetzestext prüfen.

| Regel | Stand |
|---|---|
| Kleinunternehmer | 25.000 € im Vorjahr, 100.000 € im laufenden Jahr |
| E-Rechnung empfangen | Pflicht im inländischen B2B seit 01.01.2025, auch für Kleinunternehmer |
| E-Rechnung ausstellen | Ab 01.01.2027 bei Vorjahresumsatz über 800.000 €, ab 01.01.2028 für alle übrigen. Kleinunternehmer sind ausgenommen. |
| Aufbewahrung | Rechnungen und Buchungsbelege 8 Jahre, Bücher und Aufzeichnungen 10 Jahre |
| GWG | 800 € netto, auch 2027. Sammelposten über 250 € bis 1.000 €. |
| Degressive AfA | Anschaffung vom 01.07.2025 bis 31.12.2027. Höchstens das Dreifache des linearen Satzes und höchstens 30 % (§ 7 Abs. 2 EStG, am Gesetzestext geprüft). |
| Jahressteuergesetz 2026 | Bundesrat hat am 18.12.2026 zugestimmt. Verkündung und Auswirkungen vor der Umsetzung prüfen. |

## 6. Verbindliche Regeln

1. Keine Branchenannahmen im Kern.
2. Kein Konto, keine Cloud-Pflicht, keine Telemetrie. Voll nutzbar ohne Internet. Verbindungen nur für den Abgleich mit dem Anbieter, bei dem sich der Benutzer angemeldet hat, und für die Suche nach Updates, die sich abschalten lässt.
3. Keine kostenpflichtigen oder GPL-unverträglichen Abhängigkeiten.
4. Keine eigene Kryptografie.
5. Keine Passwörter, Schlüssel oder Geschäftsdaten in Logs.
6. Kein stilles Überschreiben von Daten.
7. Keine Platzhalterfunktionen in Veröffentlichungen.
8. Tests entstehen mit jeder Funktion. Jede Steuerregel hat Beispielrechnungen mit Quellenangabe.
9. Jede Änderung am Datenbankschema hat eine getestete Migration.

## 7. Phasen

| Phase | Inhalt | Fertig, wenn |
|---|---|---|
| 1 | Grundsystem | Tresor auf Windows und Android nutzbar, Konflikte und Backup getestet |
| 2 | Kernbuchhaltung | Ein Monat echter Einnahmen und Ausgaben samt Belegen ist erfasst |
| 3 | Rechnungen | E-Rechnungen bestehen die Prüfung mit dem KoSIT-Validator |
| 4 | Zahlungen und Steuern | EÜR und Umsatzsteuer stimmen mit geprüften Beispielfällen überein |
| 5 | Veröffentlichung 1.0 | Fachkundige Prüfung und Sicherheitsprüfung abgeschlossen |
| 6 | Version 1.x | Siehe Abschnitt 3 |

Stand 31.12.2026: Die Phasen 1 bis 4 sind umgesetzt und automatisch getestet. Offen sind der Praxistest mit einem echten Monat (Phase 2) und die fachkundige Prüfung der Steuerfälle (Phasen 4 und 5, Issue #1).

## 8. Phase 1: Arbeitspakete

### 1.1 Prototyp Android und Windows
Wegwerf-Prototyp mit Avalonia: Tabelle mit 5.000 Zeilen, Formular mit Bildschirmtastatur, Kamera, Biometrie, Ordnerauswahl über SAF, verschlüsselte Datenbank öffnen.
**Fertig, wenn:** alles auf einem echten Android-Gerät läuft und die Entscheidung Avalonia oder MAUI schriftlich feststeht.

### 1.2 Projektgerüst
Projekte nach Abschnitt 4, Dependency Injection, GPLv3, automatischer Build und Tests für beide Plattformen.
**Fertig, wenn:** beide Apps leer starten und ein Test verbotene Verweise zwischen Schichten erkennt.
**Braucht:** 1.1

### 1.3 Schlüsselverwaltung
Argon2id, Datenschlüssel, Masterpasswort, Wiederherstellungsschlüssel, Passwortwechsel.
**Fertig, wenn:** Öffnen mit beiden Schlüsseln klappt und falsche Passwörter sowie ein veränderter Kopf sauber abgewiesen werden.
**Braucht:** 1.2

### 1.4 Datenbank
Verschlüsselte SQLite-Datenbank, Migrationen, Transaktionen, Änderungsprotokoll mit Hash-Kette.
**Fertig, wenn:** kein Klartext in der Datei steht, ein Absturz beim Schreiben keine Daten beschädigt und Manipulation am Protokoll auffällt.
**Braucht:** 1.3

### 1.5 Belegspeicher
Belege einzeln verschlüsseln, Prüfsumme des Originals, verwaiste und fehlende Dateien erkennen.
**Fertig, wenn:** ein Beleg bitgenau zurückkommt und eine beschädigte Datei gemeldet wird.
**Braucht:** 1.3, 1.4

### 1.6 Speicherorte und Abgleich
Einheitliche Schnittstelle, Windows-Dateisystem, Android-SAF, lokale Arbeitskopie, Konflikterkennung.
**Fertig, wenn:** zwei Geräte mit abweichenden Ständen beide Fassungen behalten und ein Abbruch beim Hochladen den alten Stand nicht zerstört.
**Braucht:** 1.4, 1.5

### 1.7 Backup und Wiederherstellung
Automatische Stände, Aufräumregel, Export und Import als eine Datei.
**Fertig, wenn:** ein Backup auf einem anderen Gerät vollständig wiederhergestellt wurde, auch von Windows nach Android.
**Braucht:** 1.6

### 1.8 Oberfläche des Grundsystems
Einrichtung, Entsperren, Biometrie, automatische Sperre, Navigation, helles und dunkles Design, Konfliktdialog.
**Fertig, wenn:** ein neuer Benutzer ohne Anleitung einen Tresor anlegt, sperrt und wieder öffnet.
**Braucht:** 1.6, 1.7

## 9. Größte Risiken

| Risiko | Gegenmaßnahme |
|---|---|
| Falsche Steuerwerte | Beispielfälle, fachkundige Prüfung, Quelle je Regel |
| Voller Umfang auf Android bei einem Entwickler | Paket 1.1 zuerst, gemeinsame ViewModels, eigene Layouts nur für kleine Bildschirme |
| Eigene E-Rechnung hält mit neuen Fassungen der Norm nicht Schritt | Eigene Schnittstelle, Prüfung mit dem KoSIT-Validator |
| Datenverlust beim Abgleich | Konflikttests ab Phase 1, beide Stände behalten |
| Passwort verloren | Wiederherstellungsschlüssel bei der Einrichtung verpflichtend anzeigen |

## 10. Quellen zum Rechtsstand

- E-Rechnung: [IHK Rhein-Neckar](https://www.ihk.de/rhein-neckar/recht/steuerrecht/umsatzsteuer/e-rechnungspflicht-5931752), [IHK Frankfurt](https://www.frankfurt-main.ihk.de/recht/frage-der-woche/muss-ich-ab-2027-eine-e-rechnung-ausstellen--7251698), [Haufe](https://www.haufe.de/steuern/steuerwissen-tipps/umsatzsteuer-2027/die-gesetzlichen-aenderungen-im-umsatzsteuerrecht-2026-2027_170_702784.html)
- Aufbewahrung: [IHK Freiburg](https://www.ihk.de/freiburg/unternehmen-beraten/recht-steuern/steuerrecht/aufbewahrung-von-geschaeftsunterlagen-6784604)
- GWG: [countingon.de](https://countingon.de/ratgeber/gwg/)
- Degressive AfA: [Buhl](https://www.buhl.de/steuer/ratgeber/afa-gwg/) (25 %), [Börse Express](https://www.boerse-express.com/news/articles/abschreibungsregeln-2026-75-fuer-e-dienstwagen-neue-bmf-klarstellungen-928243) (30 %)
- Jahressteuergesetz 2026: [KPMG](https://kpmg.com/de/de/themen/2026/05/jstg2026.html)
- Kleinunternehmergrenzen: § 19 UStG, bei dieser Recherche nicht gesondert nachgeschlagen

# Handbuch

## Einrichten

1. **Tresor anlegen** und ein Passwort wählen. Den Wiederherstellungsschlüssel aufschreiben und getrennt vom Gerät aufbewahren. Ohne Passwort und Schlüssel sind die Daten verloren.
2. **Unternehmen** eintragen: Name, Anschrift, Steuernummer oder USt-IdNr.
3. **Steuerstatus** wählen: Kleinunternehmer oder Regelbesteuerung, Ist oder Soll, Voranmeldung monatlich, vierteljährlich oder gar nicht. Bei einem Wechsel einen neuen Status mit Datum anlegen, nicht den alten ändern.
4. **Geldkonto** mit Anfangsbestand anlegen.

Die Übersicht führt durch diese Schritte.

## Laufend

- **Ausgaben und Einnahmen:** In der Übersicht „+ Ausgabe“ oder „+ Einnahme“. Beleg als Datei oder Foto anhängen. Der gebuchte Tag ist der Tag der Zahlung.
- **Rechnungen:** Entwurf schreiben, festschreiben, als PDF mit ZUGFeRD oder als XRechnung speichern. Festgeschriebene Rechnungen lassen sich nicht ändern, nur stornieren.
- **Angebote:** Unter Rechnungen, „Angebote“. „Rechnung daraus machen“ legt einen Rechnungsentwurf mit denselben Posten an.
- **Mahnen:** In der überfälligen Rechnung „Mahnen“. Erst eine Zahlungserinnerung ohne Kosten, dann Mahnungen mit Kosten und Zinsen, falls du welche verlangst. Das Verschicken bleibt bei dir.
- **Belege wiederfinden:** Die Suche unter Belege findet auch Wörter aus dem Beleg selbst, etwa den Laden oder einen Artikel. Neue Belege liest die App im Hintergrund, bei Fotos und Scans dauert das einen Moment. Die Texterkennung läuft auf dem Gerät und kann sich verlesen, vor allem bei Handschrift und schlechtem Licht. Unter Windows nutzt sie die Texterkennung des Systems. Fehlt dort Deutsch, füge es in den Windows-Einstellungen unter „Sprache und Region“ hinzu.
- **Belege auslesen:** Beim Buchen eines Belegs trägt die App Betrag, Datum und Lieferant ein, soweit sie sie erkennt. Das geht aus der Belegansicht mit „Ausgabe buchen“ und beim Anhängen an eine neue Buchung. Sie füllt nur leere Felder. Vergleiche die Angaben immer mit dem Beleg, auch den Tag der Zahlung: Bei einer Rechnung steht dort zunächst das Rechnungsdatum. Kategorie und Steuersatz wählst du selbst, einen Beleg mit 7 % und 19 % teilst du mit „+ Aufteilen“ auf.
- **E-Rechnungen von Lieferanten:** Unter Belege aufnehmen, öffnen, „Als Ausgabe übernehmen“.
- **Kontoumsätze:** Im Onlinebanking als CAMT.053 (XML oder ZIP), CSV, Excel (XLSX) oder PDF herunterladen, unter Bank einlesen, Spalten prüfen. CAMT ist am genauesten, weil dort nichts geraten werden muss. PDF ist am ungenauesten: Die App rechnet die Kontostände nach und sagt dir vor dem Einlesen, ob alles aufgeht. Eingescannte Auszüge ohne Text gehen nicht. Schon bekannte Umsätze werden übersprungen. Auf Android kannst du den Auszug auch direkt aus der Bank-App mit OwnLedger öffnen oder an OwnLedger teilen. Bei einem PDF fragt die App, ob es ein Kontoauszug oder ein Beleg ist. Erkennt sie keine Umsätze, legt sie es als Beleg ab. Vorschläge einzeln oder alle auf einmal übernehmen. Gebühren in einer eigenen Spalte, wie bei Revolut und PayPal, werden eigene Umsätze. Zeilen in fremder Währung und nicht ausgeführte Zahlungen bleiben außen vor.

## Steuern

Unter Steuern stehen EÜR und Umsatzsteuer. Ein Tippen auf eine Zeile zeigt, aus welchen Buchungen sie besteht. Die Werte trägst du selbst in ELSTER ein.

Von Hand nötig sind:

- **Private Nutzung** von Anlagegütern: als Einnahme ohne Geldkonto.
- **Umsatzsteuerzahlungen um den Jahreswechsel:** Die App weist darauf hin, das Steuerjahr stellst du in der Buchung ein.
- **Umsatzsteuererklärung für das Jahr:** Die Summen stehen da, die Zeilen des Formulars nicht.

### Zusammenfassende Meldung

Wer an Unternehmen in anderen EU-Ländern liefert oder leistet, findet unter Steuern die Ansicht „Zusammenfassende Meldung (EU)“, je Kunde summiert. Dafür braucht der Kontakt eine USt-IdNr. Die Meldung gibst du selbst beim Bundeszentralamt für Steuern oder über ELSTER ab. Dreiecksgeschäfte und Konsignationslager kennt OwnLedger nicht.

### Übergabe an eine Steuerkanzlei (DATEV)

Unter Steuern „DATEV-Export für die Kanzlei“. Kontenrahmen, Berater- und Mandantennummer nennt dir die Kanzlei. Jede Kategorie hat ein vorgegebenes Konto, das du ändern kannst. Fehlt eines, sagt die App welches. Der Stapel enthält die Zahlungen des Zeitraums, ohne Belege und ohne Abschreibungen aus dem Anlagenverzeichnis. Hinweise über dem Knopf nennen, was die Kanzlei ergänzen muss. Probiert den ersten Import gemeinsam aus.

### Anlagen und Abschreibung

Was mehr als 800 € netto kostet und länger als ein Jahr genutzt wird, buchst du mit der Kategorie „Anschaffung von Anlagegütern“. Danach erscheint es unter Anlagen, wo du Nutzungsdauer und Methode wählst. Die Abschreibung steht dann von allein in der EÜR. Beim Verkauf den Abgang eintragen, dann kommt der Restbuchwert dazu, und den Erlös als Einnahme buchen.

## Mehrere Geräte

In den Einstellungen unter „Synchronisieren“ auf „Verbinden“ tippen und einen Weg wählen. Auf dem zweiten Gerät beim Start „Aus Cloud oder Server holen“ oder „Aus einem Ordner holen“, dann mit dem gewohnten Passwort öffnen. Immer nur auf einem Gerät gleichzeitig arbeiten. Gibt es trotzdem zwei Stände, bleiben beide erhalten und die App fragt nach.

**Wann synchronisiert wird:** nach dem Entsperren, sofort nach jeder Änderung, beim Wechsel in eine andere App (Android), beim Sperren und mit „Jetzt synchronisieren“ in den Einstellungen. Nach dem Entsperren und nach jeder Änderung wartet die App mit einem Fenster, bis alles übertragen ist. Ein Balken zeigt dabei, wie viele Belege und wie viel MB übertragen sind und wie lange es etwa noch dauert. Dauert es länger als 15 Sekunden, kannst du es im Hintergrund fortsetzen. Das Ergebnis steht als Meldung am unteren Rand. Ohne Netz arbeitest du nach einem Hinweis normal weiter, synchronisiert wird später. Auch der im Hintergrund erkannte Text von Belegen hält dich nicht auf.

**Abbrechen** geht jederzeit, beim Hochladen wie beim Laden. Auf dem Gerät bleibt alles gespeichert, und am Speicherort gilt weiter der letzte vollständige Stand. Schon übertragene Belege gehen nicht noch einmal hinaus, das nächste Synchronisieren macht dort weiter. Hältst du das Laden der Belege an, ruht es, bis du von Hand synchronisierst oder die App neu entsperrst.

**Welcher Weg passt?**

| Weg | Was du brauchst |
|---|---|
| OneDrive | Ein Microsoft-Konto. Anmeldung im Browser. |
| Google Drive | Ein Google-Konto. Unter Windows Anmeldung im Browser, auf Android wählst du ein Konto des Geräts. |
| Nextcloud | Nur die Adresse deiner Nextcloud, mit https. Anmeldung im Browser. |
| S3 | Einen Bucket, zum Beispiel bei Hetzner, Wasabi, Cloudflare R2, AWS oder auf eigenem MinIO. Dazu Adresse (Endpunkt), Zugriffsschlüssel und geheimen Schlüssel vom Anbieter. |
| SFTP | Einen Server mit SSH, einen NAS oder eine Storage Box. Passwort oder privater Schlüssel. |
| FTP | Webspace mit FTP. Kann der Server SFTP, nimm lieber das. |
| Ordner | Einen Ordner, den Syncthing, eine andere Cloud oder ein Netzlaufwerk auf deine Geräte überträgt. |

Bei SFTP, und bei FTP ohne beglaubigtes Zertifikat, zeigt OwnLedger beim ersten Mal den Fingerabdruck des Servers. Vergleiche ihn mit dem, den dein Anbieter nennt. Ändert er sich später, überträgt OwnLedger nichts und fragt nach einer neuen Anmeldung. Lege für OwnLedger einen eigenen Ordner oder Bucket an.

Die Anmeldung bleibt verschlüsselt auf dem Gerät. „Synchronisieren beenden“ und „Vom Gerät entfernen“ löschen sie, wenn kein anderer Tresor sie braucht. Die Dateien sind verschlüsselt, der Anbieter sieht aber den Namen des Tresors, die Größe und den Zeitpunkt.

**OneDrive und Google Drive:** OwnLedger sieht dort nur, was es selbst angelegt hat, nicht deine anderen Dateien. Den Zugriff ganz entziehen kannst du in deinem Microsoft- oder Google-Konto, bei Nextcloud dort unter „Sicherheit“.

**Belege auf dem Gerät:** Ein neues Gerät holt zuerst nur die Buchhaltung, du kannst also gleich arbeiten. Ein Beleg wird geladen, wenn du ihn öffnest. Auch die Suche nach Text in Belegen geht sofort, ohne dass die Belege auf dem Gerät liegen.

Unter „Einstellungen“ → „Synchronisieren“ → „Belege auf diesem Gerät“ stellst du ein, wann Belege wieder vom Gerät verschwinden: nach 1, 7, 30 oder 90 Tagen oder nach einem Jahr, in denen du sie nicht geöffnet hast. Auf Android sind 30 Tage voreingestellt, auf Windows „Alle behalten“.

- Entfernt wird nur, was in voller Größe am Speicherort liegt. Aus der Buchhaltung verschwindet nichts.
- Zum Öffnen eines freigegebenen Belegs brauchst du Internet.
- „Alle behalten“ lädt fehlende Belege im Hintergrund. Stelle das auf mindestens einem Gerät ein, am besten auf dem PC. Sonst liegen ältere Belege nur noch am Speicherort.
- Für einen Export und vor „Synchronisieren beenden“ lädt die App alle fehlenden Belege. Plane dafür Zeit und Speicherplatz ein.

**Wenn etwas nicht klappt:** In den Einstellungen unter „Fehlerprotokoll“ kannst du technische Angaben ansehen, kopieren oder als Datei speichern und einer Fehlermeldung beilegen. Beträge, Namen und Passwörter stehen nicht darin. Auf der Sperrseite geht es auch ohne offenen Tresor.

**Einen Tresor vom Gerät entfernen:** Auf der Sperrseite den Tresor wählen, dann „Vom Gerät entfernen“ und das Passwort eingeben. OwnLedger synchronisiert ein letztes Mal. Am Speicherort bleibt alles, über „Weiteren Tresor hinzufügen“ holst du den Tresor zurück. Liegt etwas nur auf diesem Gerät, warnt OwnLedger und bietet zuerst einen Export an.

Nutze für einen Tresor auf allen Geräten denselben Weg.

**Zu einem anderen Anbieter umziehen:**

1. Alle Geräte noch einmal synchronisieren, damit jedes den neuesten Stand hat.
2. Am besten am PC in den Einstellungen „Synchronisieren beenden“. Dabei lädt OwnLedger alle fehlenden Belege. Dann „Verbinden“ und den neuen Weg wählen.
3. Auf den anderen Geräten ebenso. Dort fragt OwnLedger einmal, welcher Stand gelten soll: „Stand vom Speicherort übernehmen“.

Die alten Dateien löschst du beim bisherigen Anbieter selbst, sobald am neuen Ort alles angekommen ist.

**Andere Clouds auf Android:** Viele Cloud-Apps bieten in der Ordnerauswahl keine Ordner an. Dann hilft ein Ordner auf dem Gerät, den eine Synchronisier-App überträgt. Ohne Cloud geht es mit Syncthing.

## Updates

Einmal am Tag sucht OwnLedger nach einer neuen Version. Abschalten und von Hand suchen kannst du in den Einstellungen unter „Updates“.

- **Windows:** Das Update wird im Hintergrund geladen und eingesetzt, wenn du OwnLedger beendest. Mit „Jetzt installieren“ geht es sofort, das Programm startet dann neu. Der Dateiname bleibt, auch wenn darin noch die alte Version steht. Das Programm muss in einem Ordner liegen, in dem du schreiben darfst.
- **Android:** OwnLedger fragt vor dem Download. Beim ersten Mal musst du erlauben, dass OwnLedger Apps installieren darf. Während der Installation schließt sich die App, öffne sie danach wieder.

Ältere Versionen als 0.7.0 können das noch nicht, dort installierst du einmal von Hand.

## Sicherung

Die App legt täglich eine Sicherung auf dem Gerät an. Gegen Verlust des Geräts hilft nur „Als Datei exportieren“ an einen anderen Ort. Der Vollexport ist für andere Programme gedacht und **nicht verschlüsselt**.

## Betriebsprüfung

Der Vollexport in den Einstellungen enthält alle Tabellen als CSV, die Belege im Original und eine `index.xml`, mit der Prüfprogramme der Finanzverwaltung die Tabellen einlesen. „Vorlage Verfahrensdokumentation“ speichert ein Dokument, das sich in jeder Textverarbeitung öffnen lässt. Was OwnLedger tut, steht schon darin. Deine eigenen Abläufe ergänzt du an den Stellen in eckigen Klammern.

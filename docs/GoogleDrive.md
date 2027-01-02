# Google Drive einrichten

Nur für alle, die OwnLedger bauen oder veröffentlichen. Wer die App benutzt, braucht das nicht.

Google verlangt, dass sich jede App einmal registriert. Solange beim Bauen der Clientschlüssel fehlt, zeigt OwnLedger Google Drive nicht an. Das kostet nichts.

## Registrieren

1. Unter https://console.cloud.google.com anmelden und ein Projekt `OwnLedger` anlegen.
2. „APIs und Dienste“, „Bibliothek“: **Google Drive API** aktivieren.
3. „Google Auth Platform“ einrichten: Name `OwnLedger`, Zielgruppe **Extern**, E-Mail-Adresse für den Support. Diese Adresse sieht jeder, der sich anmeldet. Nimm deshalb eine, die öffentlich sein darf.
4. „Datenzugriff“: nur `https://www.googleapis.com/auth/drive.file` hinzufügen. Damit sieht OwnLedger allein die Dateien, die es selbst angelegt hat. Google stuft das Recht als nicht sensibel ein, eine Prüfung der App ist dafür nicht nötig.
5. „Zielgruppe“: **App veröffentlichen**, also Status „In Produktion“. Im Status „Test“ müsste man sich alle 7 Tage neu anmelden.
6. „Clients“, zwei Stück im selben Projekt anlegen:
   - **Desktop-App** für Windows. Google zeigt eine Client-ID und einen „Clientschlüssel“.
   - **Android** mit dem Paketnamen `de.ownledger.app` und diesem SHA-1-Fingerabdruck des Signaturzertifikats:
     `D7:D0:D9:86:78:2C:BB:37:75:94:5B:64:5E:9F:88:AD:BE:F6:C8:AD`

Der Android-Client braucht keinen Eintrag im Code: Google erkennt die App an Paketname und Zertifikat. Mit einem anderen Signaturschlüssel, auch dem zum Testen, klappt die Anmeldung auf Android deshalb nicht.

## Eintragen

Die Client-ID der **Desktop-App** steht in `src/Storage/Cloud/GoogleDrive.cs` (`GoogleZugang`). Der Clientschlüssel gehört nicht ins Repo, sondern in die Datei `.ownledger\google-clientschluessel.txt` im Benutzerordner, als einzige Zeile. Von dort kommt er beim Bauen in beide Apps. Google verlangt den Clientschlüssel auch bei Programmen auf dem PC, behandelt ihn dort aber nicht als Geheimnis, weil ihn jeder aus dem Programm auslesen kann. Die Anmeldung sichert stattdessen PKCE.

## Danach prüfen

Ein Tresor, den der PC anlegt, muss auf dem Handy erscheinen und umgekehrt. Beide Clients gehören zum selben Projekt und sehen dieselben Dateien. Unter Windows ist die Anmeldung mit echten Kennungen erprobt, ebenso Hochladen, Laden und der Abgleich zweier Geräte. Wiederholen mit `EchteServerTests` und `OWNLEDGER_GOOGLE="an=1"`. Auf einem Pixel sind Anmeldung und Hochladen erprobt, und der PC hat den Tresor des Handys geholt und geöffnet. Der umgekehrte Weg, vom PC auf das Handy, steht noch aus.

Auf Android meldet OwnLedger mit der Kontenverwaltung des Systems an. Googles eigene Bibliothek dafür ist nicht frei und verträgt sich nicht mit der GPL.

Quellen: [Desktop-Apps](https://developers.google.com/identity/protocols/oauth2/native-app), [Rechte für Drive](https://developers.google.com/workspace/drive/api/guides/api-specific-auth), [Kontenverwaltung von Android](https://developer.android.com/reference/android/accounts/AccountManager)

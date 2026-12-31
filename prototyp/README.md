# Prototyp zu Paket 1.1

Wegwerf-Prototyp. Er beantwortet eine Frage: Trägt Avalonia die Buchhaltungs-Suite auf Windows und Android? **Nur Testdaten eingeben.**

## Testen

Auf Windows `publish/windows/Prototyp.Desktop.exe` starten, auf Android (ab Version 11) `publish/android/Prototyp.apk` installieren. Beide Pakete sind nicht für die Verteilung signiert, daher warnen die Systeme beim ersten Start.

| Nr. | Bereich | Schritte | Erwartet |
|---|---|---|---|
| 1 | Tresor | Testpasswort eingeben, „Neu anlegen“ | „Tresor ist offen.“ |
| 2 | Tresor | Sperren, falsches Passwort, dann das richtige | Falsches wird abgewiesen, richtiges öffnet |
| 3 | Tresor | Biometrie einrichten, sperren, biometrisch öffnen | Fingerabdruck oder Windows Hello öffnet den Tresor |
| 4 | Buchungen | Von Hand scrollen, dann „Scrollen messen“ als Liste und als Tabelle | Flüssig, Messwert im Protokoll |
| 5 | Erfassen | Alle Felder ausfüllen und speichern | Tastatur verdeckt das aktive Feld nicht, Komma lässt sich eingeben |
| 6 | Gerät | Design umstellen, App neu starten | Hell und dunkel auf beiden Geräten gleich, Auswahl bleibt |
| 7 | Gerät | Foto aufnehmen (Android), Bild wählen (Windows) | Bild erscheint |
| 8 | Gerät | Ordner wählen (nicht „Download“, das sperrt Android), App neu starten, gemerkten Ordner prüfen | Zugriff besteht nach dem Neustart |
| 9 | Protokoll | „Protokoll kopieren“ und zurückschicken | |

Bitte auch notieren, wie lange der App-Start auf dem Handy dauert.

## Entscheidungsregel

Avalonia bleibt, wenn auf einem echten Android-Gerät die Schritte 1 bis 8 gelingen und die Liste mindestens 50 Bilder/s erreicht. Scheitert ein Punkt ohne vertretbare Lösung, wird derselbe Prototyp mit .NET MAUI gebaut.

## Bauen

```
export AVALONIA_TELEMETRY_OPTOUT=1   # Avalonia sendet beim Bauen sonst Nutzungsdaten
dotnet test tests/Prototyp.Tests
dotnet publish src/Prototyp.Desktop -c Release -f net10.0-windows10.0.19041.0 -r win-x64 --self-contained
dotnet build src/Prototyp.Android -c Release -t:SignAndroidPackage -p:AndroidSdkDirectory=<Pfad zum Android-SDK>
```

## Bewusste Abkürzungen

- Windows Hello fragt nur ab. Der Schlüssel ist per DPAPI geschützt, nicht an die Hardware gebunden. Auf Android ist er an den Keystore gebunden.
- Kein Wiederherstellungsschlüssel, keine automatische Sperre, kein Abgleich. Das folgt in den Paketen 1.3 bis 1.8.
- Die Kamera-App legt das Foto kurz unverschlüsselt im privaten Zwischenspeicher ab. Danach wird es gelöscht.

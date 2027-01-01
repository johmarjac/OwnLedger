# Signaturschlüssel sichern und wiederherstellen

Android nimmt ein Update nur an, wenn es mit demselben Schlüssel signiert ist wie die installierte App. Geht der Schlüssel oder sein Kennwort verloren, sind keine Updates mehr möglich: Alle müssten ihre Daten exportieren, die App deinstallieren und neu installieren.

Mit demselben Schlüssel unterschreibt `werkzeuge/veroeffentlichen.ps1` die Prüfsummen (`SHA256SUMS.sig`). Nur so nehmen Windows- und Android-App ein Update an. Der öffentliche Teil steht in `src/Storage/Updates.cs`.

**Schlüssel und Kennwort gehören nie ins Repository, in ein Issue oder in einen Chat.**

## Was wo liegt

Beides liegt außerhalb des Projekts unter `%USERPROFILE%\.ownledger`. Ein anderer Ort lässt sich mit der Umgebungsvariable `OWNLEDGER_SIGNATUR` angeben.

| Datei | Inhalt | Sichern? |
|---|---|---|
| `signatur.jks` | Der Schlüssel, Alias `ownledger` | Ja |
| `kennwort.txt` | Das Kennwort dazu, verschlüsselt für das Windows-Konto auf diesem PC | Nein. Auf einem anderen PC oder nach einer Neuinstallation ist die Datei unbrauchbar. Gesichert wird das Kennwort im Klartext. |

Alle Befehle hier brauchen PowerShell 7 (`pwsh`).

## Sichern

1. `signatur.jks` an einen sicheren Ort kopieren, zum Beispiel als Anhang in den Passwortmanager oder auf einen USB-Stick.
2. Das Kennwort anzeigen und im Passwortmanager speichern:

   ```powershell
   Get-Content "$HOME\.ownledger\kennwort.txt" | ConvertTo-SecureString | ConvertFrom-SecureString -AsPlainText
   ```

3. Die Sicherung prüfen. Den Pfad durch den der gesicherten Datei ersetzen und das gesicherte Kennwort eingeben:

   ```powershell
   & (Get-ChildItem "$HOME\android-dev\jdk\*\bin\keytool.exe")[0] -list -alias ownledger -keystore "D:\signatur.jks"
   ```

   Der angezeigte SHA-256-Fingerabdruck muss dieser sein. Er ist nicht geheim, er steht in jeder APK:

   ```text
   75:7D:84:C7:46:40:4B:57:D9:7A:91:BC:98:62:57:7E:E7:3B:99:15:51:61:BA:06:FD:26:46:F4:CB:E8:68:F0
   ```

Die beiden Dateien im Ordner `.ownledger` bleiben liegen, das Release-Skript liest sie bei jeder Version.

## Auf einem anderen PC wiederherstellen

Mit dem Windows-Konto ausführen, das später die Releases baut.

1. Ordner anlegen und die gesicherte `signatur.jks` hineinkopieren:

   ```powershell
   New-Item -ItemType Directory -Force "$HOME\.ownledger"
   ```

2. Den Ordner nur für das eigene Konto freigeben:

   ```powershell
   icacls "$HOME\.ownledger" /inheritance:r /grant:r "${env:USERDOMAIN}\${env:USERNAME}:(OI)(CI)F"
   ```

3. `kennwort.txt` neu erzeugen. Das Kennwort bei der Abfrage einfügen, es wird nicht angezeigt:

   ```powershell
   Read-Host "Kennwort" -AsSecureString | ConvertFrom-SecureString | Set-Content "$HOME\.ownledger\kennwort.txt"
   ```

4. Mit dem Befehl aus „Sichern“, Schritt 2, prüfen, ob das Kennwort genau stimmt, ohne Leerzeichen am Anfang oder Ende.

## Werkzeuge zum Bauen

Das Release-Skript erwartet sie unter `%USERPROFILE%\android-dev`, ein anderer Ort geht mit der Umgebungsvariable `OWNLEDGER_WERKZEUGE`:

- `dotnet`: .NET SDK 10 mit der Android-Workload
- `jdk`: JDK 21, in einem eigenen Unterordner
- `sdk`: Android SDK mit Plattform 36 und Build-Tools 36

Außerdem muss `gh` installiert und bei GitHub angemeldet sein.

Ein Probelauf im Projektordner zeigt, ob alles zusammenpasst. Er testet, baut, signiert und prüft, veröffentlicht aber nichts:

```powershell
pwsh werkzeuge/veroeffentlichen.ps1 -Notizen README.md -NurBauen
```

Am Ende steht hinter „Zertifikat“ derselbe Fingerabdruck wie oben, dort klein und ohne Doppelpunkte geschrieben.

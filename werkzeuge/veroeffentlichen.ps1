#requires -Version 7
<#
.SYNOPSIS
Baut OwnLedger für Android und Windows auf diesem PC und veröffentlicht beides als Release auf GitHub.
.DESCRIPTION
Die Version kommt aus Directory.Build.props. Werkzeuge liegen unter OWNLEDGER_WERKZEUGE (sonst ~\android-dev: dotnet, jdk, sdk).
Der Signaturschlüssel liegt unter OWNLEDGER_SIGNATUR (sonst ~\.ownledger): signatur.jks und kennwort.txt,
das Kennwort mit ConvertFrom-SecureString für das Windows-Konto verschlüsselt.
Googles Clientschlüssel liegt immer in ~\.ownledger\google-clientschluessel.txt, siehe docs/GoogleDrive.md.
.PARAMETER Notizen
Datei mit den Änderungen in Markdown.
.PARAMETER NurBauen
Testet und baut, veröffentlicht aber nichts.
#>
param([Parameter(Mandatory)][string]$Notizen, [switch]$NurBauen)
$ErrorActionPreference = 'Stop'
$env:AVALONIA_TELEMETRY_OPTOUT = $env:DOTNET_CLI_TELEMETRY_OPTOUT = 1
$repo = Split-Path $PSScriptRoot
$Notizen = (Resolve-Path $Notizen).Path
Set-Location $repo

function Test-Erfolg($was) { if ($LASTEXITCODE -ne 0) { throw "$was ist fehlgeschlagen." } }

$version = ([xml](Get-Content Directory.Build.props)).SelectSingleNode('//Version').InnerText
if ($version -notmatch '^\d+\.\d{1,2}\.\d{1,2}$') { throw "Unerwartete Version: $version" }
$tag = "v$version"
"OwnLedger $version"

if (-not $NurBauen) {
    git fetch -q origin main --tags; Test-Erfolg 'git fetch'
    if (git status --porcelain) { throw 'Es gibt Änderungen, die nicht committet sind.' }
    if ((git rev-parse HEAD) -ne (git rev-parse origin/main)) { throw 'Der Stand ist nicht gepusht.' }
    if (git tag -l $tag) { throw "$tag gibt es schon. Erhöhe die Version in Directory.Build.props." }
}

$w = $env:OWNLEDGER_WERKZEUGE ?? "$HOME\android-dev"
$env:DOTNET_ROOT = "$w\dotnet"
$dotnet = "$w\dotnet\dotnet.exe"
$jdk = (Get-ChildItem "$w\jdk" -Directory)[0].FullName
$env:JAVA_HOME = $jdk
$bauwerkzeuge = (Get-ChildItem "$w\sdk\build-tools" -Directory | Sort-Object { [version]$_.Name })[-1].FullName
$geheim = $env:OWNLEDGER_SIGNATUR ?? "$HOME\.ownledger"
$schluessel = "$geheim\signatur.jks"
if (-not (Test-Path $schluessel)) { throw "Der Signaturschlüssel fehlt: $schluessel" }
$google = "$HOME\.ownledger\google-clientschluessel.txt"
if (-not (Test-Path $google) -or (Get-Content $google -Raw).Trim() -notmatch '^GOCSPX-[\w-]+$') { throw "Googles Clientschlüssel fehlt oder ist unvollständig: $google" }

$aus = "$repo\publish\$version"
if (Test-Path $aus) { Remove-Item -Recurse -Force $aus }
New-Item -ItemType Directory $aus | Out-Null

'Tests …'
& $dotnet build Tests.slnf -c Release -v q --nologo | Out-Host; Test-Erfolg 'Der Build der Tests'
$laeufe = Get-ChildItem tests -Directory | ForEach-Object {
    Start-Process $dotnet "test `"$($_.FullName)`" -c Release --no-build --nologo" -NoNewWindow -PassThru -RedirectStandardOutput "$aus\$($_.Name).log"
}
$laeufe | ForEach-Object { $null = $_.Handle }
$laeufe | Wait-Process
Get-Content "$aus\*.Tests.log" | Select-String '(Bestanden|Fehler|Passed|Failed)!' | ForEach-Object Line | Out-Host
if ($laeufe | Where-Object ExitCode -ne 0) { throw "Tests sind fehlgeschlagen, siehe $aus" }

'Android …'
try {
    $env:OWNLEDGER_KENNWORT = Get-Content "$geheim\kennwort.txt" | ConvertTo-SecureString | ConvertFrom-SecureString -AsPlainText
    & $dotnet publish src/App.Android -c Release -r android-arm64 -p:RuntimeIdentifiers= "-p:AndroidSdkDirectory=$w\sdk" "-p:JavaSdkDirectory=$jdk" `
        -p:AndroidKeyStore=true "-p:AndroidSigningKeyStore=$schluessel" -p:AndroidSigningKeyAlias=ownledger `
        -p:AndroidSigningKeyPass=env:OWNLEDGER_KENNWORT -p:AndroidSigningStorePass=env:OWNLEDGER_KENNWORT -v q --nologo | Out-Host
    Test-Erfolg 'Der Android-Build'
    $erwartet = (& "$jdk\bin\keytool.exe" -exportcert -keystore $schluessel -alias ownledger -storepass:env OWNLEDGER_KENNWORT -rfc 2>$null) -join "`n"
    Test-Erfolg 'Das Lesen des Zertifikats'
    $signierer = [System.Security.Cryptography.X509Certificates.X509CertificateLoader]::LoadPkcs12FromFile($schluessel, $env:OWNLEDGER_KENNWORT)
}
finally { Remove-Item Env:OWNLEDGER_KENNWORT -ErrorAction Ignore }
$apk = "$aus\OwnLedger-$version-android.apk"
Copy-Item src\App.Android\bin\Release\net10.0-android\android-arm64\publish\de.ownledger.app-Signed.apk $apk

'Windows …'
& $dotnet publish src/App.Windows -c Release -f net10.0-windows10.0.19041.0 -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=none -o "$aus\win" -v q --nologo | Out-Host
Test-Erfolg 'Der Windows-Build'
$exe = "$aus\OwnLedger-$version-windows.exe"
Copy-Item (Get-ChildItem "$aus\win\*.exe")[0] $exe

'Prüfen …'
$angaben = (& "$bauwerkzeuge\aapt2.exe" dump badging $apk) -join "`n"
$t = $version.Split('.')
$nummer = [int]$t[0] * 10000 + [int]$t[1] * 100 + [int]$t[2]
if ($angaben -notmatch "name='de\.ownledger\.app' versionCode='$nummer' versionName='$([regex]::Escape($version))'") { throw "Die APK trägt eine falsche Kennung oder Version: $($angaben.Split("`n")[0])" }
$zertifikat = [System.Security.Cryptography.X509Certificates.X509Certificate2]::CreateFromPem($erwartet)
$soll = $zertifikat.GetCertHashString('SHA256').ToLowerInvariant()
$signatur = (& "$bauwerkzeuge\apksigner.bat" verify --print-certs $apk 2>$null) -join "`n"
Test-Erfolg 'Die Prüfung der Signatur'
if ($signatur -notmatch $soll) { throw 'Die APK ist nicht mit dem erwarteten Schlüssel signiert.' }
$dateiversion = (Get-Item $exe).VersionInfo.ProductVersion
if ($dateiversion -notlike "$version*") { throw "Die EXE trägt die Version $dateiversion." }
"APK $version ($nummer), Zertifikat $soll"
"EXE $dateiversion"
$pruefsummen = "$aus\SHA256SUMS"
Get-Item $apk, $exe | ForEach-Object { "$((Get-FileHash $_).Hash.ToLowerInvariant())  $($_.Name)" } | Set-Content $pruefsummen
# Die App installiert nur Updates, deren Prüfsummen mit diesem Schlüssel unterschrieben sind.
$pss = [System.Security.Cryptography.RSASignaturePadding]::Pss
$sha = [System.Security.Cryptography.HashAlgorithmName]::SHA256
$privat = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($signierer)
$unterschrift = "$pruefsummen.sig"
[Convert]::ToBase64String($privat.SignData([IO.File]::ReadAllBytes($pruefsummen), $sha, $pss)) | Set-Content $unterschrift
$privat.Dispose(); $signierer.Dispose()
if ((Get-Content src\Storage\Updates.cs -Raw) -notmatch '"(MII[A-Za-z0-9+/=]{300,})"') { throw 'Der öffentliche Schlüssel für Updates fehlt im Quelltext.' }
$pruefer = [System.Security.Cryptography.RSA]::Create()
$gelesen = 0
$pruefer.ImportSubjectPublicKeyInfo([Convert]::FromBase64String($Matches[1]), [ref]$gelesen)
if (-not $pruefer.VerifyData([IO.File]::ReadAllBytes($pruefsummen), [Convert]::FromBase64String((Get-Content $unterschrift)), $sha, $pss)) { throw 'Die App würde dieses Update ablehnen: Der Schlüssel im Quelltext passt nicht.' }
if ($NurBauen) { "Fertig, nicht veröffentlicht: $aus"; return }

'Veröffentlichen …'
# Solange die Hauptversion 0 ist, gilt alles als Vorabversion.
$vorab = $version.StartsWith('0.') ? @('--prerelease') : @()
gh release create $tag $apk $exe $pruefsummen $unterschrift --target (git rev-parse HEAD) --title "OwnLedger $version" --notes-file $Notizen @vorab
Test-Erfolg 'Das Anlegen des Release'
gh workflow run website.yml --ref main
Test-Erfolg 'Das Aktualisieren der Website'
git fetch -q --tags

#!/usr/bin/env bash
# Stellt die Lizenztexte aller ausgelieferten Bausteine aus dem NuGet-Cache zusammen.
# Nach jeder Änderung an Directory.Packages.props ausführen, vorher beide Apps bauen.
set -euo pipefail
cd "$(dirname "$0")/.."
cache="${NUGET_PACKAGES:-$HOME/.nuget/packages}"
ziel=src/Presentation/Lizenzen/Lizenzen.txt
{
  echo "OwnLedger ist freie Software unter der GNU General Public License, Version 3. Der Text steht am Ende."
  echo
  echo "Diese Bausteine sind enthalten:"
  echo
  python3 -I - "$cache" <<'P'
import json, pathlib, re, sys
cache = pathlib.Path(sys.argv[1])
pakete = {}
for app in ("App.Windows", "App.Android"):
    daten = json.loads(pathlib.Path(f"src/{app}/obj/project.assets.json").read_text())
    for name, p in daten["libraries"].items():
        if p["type"] == "package": pakete[name] = p["path"]
for name, pfad in sorted(pakete.items(), key=lambda x: x[0].lower()):
    nuspec = next((cache / pfad).glob("*.nuspec")).read_text(errors="replace")
    def feld(muster):
        t = re.search(muster, nuspec, re.S)
        return re.sub(r"\s+", " ", t.group(1)).strip() if t else ""
    lizenz = feld(r"<license [^>]*expression[^>]*>([^<]*)") or "siehe unten"
    print(f"{name.replace('/', ' ')}: {lizenz}. {feld(r'<copyright>([^<]*)')}".rstrip())
P
  echo "Schrift Inter 4.1: SIL Open Font License 1.1"
  echo "Farbprofil sRGB2014: International Color Consortium"
  echo "gdpdu-01-09-2004.dtd: Beschreibungsstandard für die Datenträgerüberlassung, vom Bundesfinanzministerium empfohlen, unverändert beigelegt"
  echo "Tesseract 5 mit deutschem Sprachmodell (tessdata_fast), nur Android: Apache-2.0"
  echo "Leptonica (BSD-2-Clause), libjpeg-turbo (IJG und BSD), libpng (libpng License), libtiff (libtiff License), nur Android"
  text() { printf '\n\n%s\n%s\n\n' "======== $1" "========"; tr -d '\r' < "$2" | sed 's/^\xef\xbb\xbf//'; }
  neu() { ls -d "$cache/$1"/*/ | sort -V | tail -1; }
  text "MIT-Lizenz (NSec und alle oben mit MIT genannten Pakete, mit dem dort genannten Rechteinhaber)" "$(neu nsec.cryptography)LICENSE"
  text "libsodium" "$(neu libsodium)LICENSE"
  text "NSec, weitere Hinweise" "$(neu nsec.cryptography)NOTICE"
  text "ANGLE" "$(neu avalonia.angle.windows.natives)LICENSE"
  text "Schrift Inter" src/Infrastructure/Schriften/OFL.txt
  text "CommunityToolkit, weitere Hinweise" "$(neu communitytoolkit.mvvm)ThirdPartyNotices.txt"
  text "AndroidX und Apache-2.0" "$(neu xamarin.androidx.core)THIRD-PARTY-NOTICES.txt"
  text "Skia und HarfBuzz" "$(neu skiasharp.nativeassets.android)THIRD-PARTY-NOTICES.txt"
  text "Leptonica" werkzeuge/lizenztexte/leptonica.txt
  text "libjpeg-turbo. This software is based in part on the work of the Independent JPEG Group." werkzeuge/lizenztexte/libjpeg-turbo.txt
  text "libjpeg" werkzeuge/lizenztexte/libjpeg-ijg.txt
  text "libpng" werkzeuge/lizenztexte/libpng.txt
  text "libtiff" werkzeuge/lizenztexte/libtiff.txt
  text ".NET" "$(neu microsoft.extensions.dependencyinjection)THIRD-PARTY-NOTICES.TXT"
  text "GNU General Public License, Version 3" LICENSE
} > "$ziel"
wc -c "$ziel"

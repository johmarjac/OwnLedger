#!/usr/bin/env bash
# Baut die Website und trägt die neueste Veröffentlichung ein. Braucht gh.
# Aufruf: werkzeuge/website.sh <Zielordner>
set -euo pipefail
ziel=$1
cd "$(dirname "$0")/.."
werte=$(gh api "repos/${GITHUB_REPOSITORY:-johmarjac/OwnLedger}/releases?per_page=10" --jq '
  [.[] | select(.draft | not)][0] as $r | ($r.tag_name | ltrimstr("v")) as $v
  | "s|{{VERSION}}|\($v)|g",
    ({EXE: "windows.exe", APK: "android.apk"} | to_entries[] | .key as $k | "OwnLedger-\($v)-\(.value)" as $n
     | $r.assets[] | select(.name == $n)
     | "s|{{\($k)}}|\(.browser_download_url)|g", "s|{{\($k)_MB}}|\(.size / 1000000 | round)|g", "s|{{\($k)_SHA}}|\(.digest | ltrimstr("sha256:"))|g")')
mkdir -p "$ziel"
cp -r website/. "$ziel"
sed -i -f <(tr -d '\r' <<< "$werte") "$ziel/index.html"
if grep -rn '{{' "$ziel" --include='*.html'; then echo 'Nicht alles wurde eingesetzt.'; exit 1; fi
echo "Website gebaut: $ziel"

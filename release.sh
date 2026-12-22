#!/bin/sh
# Usage: ./release.sh 1.0.0
set -eu
cd "$(dirname "$0")"
V="${1:?usage: ./release.sh 1.0.0}"
if ! printf '%s\n' "$V" | grep -Eq '^[0-9]+\.[0-9]+\.[0-9]+$'; then
    echo "error: version must match X.Y.Z (got '$V')" >&2
    exit 1
fi
if [ -n "$(git status --porcelain)" ]; then
    echo "error: working tree is not clean" >&2
    exit 1
fi
if git rev-parse "v$V" >/dev/null 2>&1; then
    echo "error: tag v$V already exists" >&2
    exit 1
fi

VERSION="$V.0"
ZIP="season-badge_$VERSION.zip"
REPO="M0l0k0plv5/jellyfin-season-badge"
export PATH="/usr/local/share/dotnet:$HOME/.dotnet:$PATH"

cleanup() {
    rm -rf out "$ZIP" manifest.json
}
trap cleanup EXIT

cleanup
# No CI: run every check locally before anything is tagged or uploaded
npm test
dotnet test tests/Jellyfin.Plugin.SeasonBadge.Tests
dotnet build src/Jellyfin.Plugin.SeasonBadge -c Release -p:JellyfinVersion='12.*'
dotnet publish src/Jellyfin.Plugin.SeasonBadge -c Release -o out -p:Version="$VERSION"
(cd out && zip -q "../$ZIP" Jellyfin.Plugin.SeasonBadge.dll)
python3 - "$VERSION" "$ZIP" "$REPO" "v$V" <<'PY'
import datetime, hashlib, json, sys
version, zip_name, repo, tag = sys.argv[1:5]
with open(zip_name, "rb") as f:
    checksum = hashlib.md5(f.read()).hexdigest()
with open("manifest.json", "w", encoding="utf-8") as f:
    json.dump([{
        "guid": "4298b1d5-858b-4417-98aa-bb6c6895b61c",
        "name": "Season Badge",
        "overview": "Completeness badges on season and series posters",
        "description": "Shows on season and series posters whether all aired episodes are in your library, highlights missing episodes and lists incomplete series (optionally searching them in Sonarr). Requires the File Transformation plugin.",
        "owner": repo.split("/")[0],
        "category": "General",
        "imageUrl": f"https://raw.githubusercontent.com/{repo}/main/icon.png",
        "versions": [{
            "version": version,
            "changelog": f"https://github.com/{repo}/releases/tag/{tag}",
            "targetAbi": "12.0.0.0",
            "sourceUrl": f"https://github.com/{repo}/releases/download/{tag}/{zip_name}",
            "checksum": checksum,
            "timestamp": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        }],
    }], f, indent=2)
PY
git tag "v$V"
git push -q origin "v$V"
gh release create "v$V" "$ZIP" manifest.json --title "v$V" --generate-notes

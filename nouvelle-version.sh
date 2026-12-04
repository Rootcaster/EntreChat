#!/usr/bin/env bash
# Prépare une nouvelle version du plugin : met le numéro dans le projet, compile,
# et vérifie que l'archive porte bien ce numéro.
#
#   ./nouvelle-version.sh 0.2.0.0
#
# Ne met rien en ligne : la publication (commit, étiquette) reste à faire ensuite.
set -euo pipefail
cd "$(dirname "$0")"

version="${1:-}"
if [[ ! "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
  echo "Usage : $0 X.Y.Z.W   (quatre nombres, par exemple 0.2.0.0)" >&2
  exit 1
fi

sed -i "s#<Version>[^<]*</Version>#<Version>${version}</Version>#" EntreChat.csproj

if ! grep -q "^## ${version}\b" CHANGELOG.md; then
  echo "Attention : CHANGELOG.md n'a pas de section « ## ${version} ». Ajoute les notes de version avant de publier." >&2
fi

dotnet build -c Release --nologo -v quiet

zip="bin/Release/EntreChat/latest.zip"
construit=$(python3 -c "import json,zipfile,sys; print(json.loads(zipfile.ZipFile(sys.argv[1]).read('EntreChat.json'))['AssemblyVersion'])" "$zip")
if [[ "$construit" != "$version" ]]; then
  echo "Attention : l'archive contient la version $construit au lieu de $version." >&2
  exit 1
fi

echo
echo "Version $version prête."
echo "Ensuite : git add -A && git commit -m \"Version $version\" && git tag v$version && git push origin main v$version"
echo "Le dépôt commun DalamudPlugins reprend la nouvelle version dans l'heure."

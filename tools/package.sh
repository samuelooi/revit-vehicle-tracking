#!/usr/bin/env bash
# Builds the add-in and makes the team package:
#   dist/VehicleTracking-<version>-team.zip  (+ .sha256)
# Usage: tools/package.sh [version]     (default: deploy/VERSION)
set -euo pipefail
cd "$(dirname "$0")/.."
VERSION="${1:-$(head -1 deploy/VERSION | tr -d '[:space:]')}"
VERSION="${VERSION#v}"
NAME="VehicleTracking-$VERSION"
OUT="dist"
STAGE="$OUT/stage/$NAME"

rm -rf "$OUT"; mkdir -p "$STAGE/bin"
dotnet build src/VehicleTracking.Revit -c Release -p:Version="$VERSION" --nologo -v q
dotnet run --project tests/VehicleTracking.Tests -c Release -p:Version="$VERSION"

cp install.ps1 deploy/Install.cmd deploy/Uninstall.cmd deploy/Office-Vehicles-template.xml deploy/README-TEAM.md "$STAGE/"
echo "$VERSION" > "$STAGE/VERSION"
sed -i "s/^# Vehicle Tracking for Revit [0-9.]*:/# Vehicle Tracking for Revit $VERSION:/; s/VehicleTracking-[0-9][0-9.]*[0-9]\\\\/$NAME\\\\/g" "$STAGE/README-TEAM.md"
for tfm in net48 net8.0-windows; do
  mkdir -p "$STAGE/bin/$tfm"
  cp -r "src/VehicleTracking.Revit/bin/Release/$tfm/." "$STAGE/bin/$tfm/"
  rm -f "$STAGE/bin/$tfm/"*.pdb
done

( cd "$OUT/stage" && zip -qr "../$NAME-team.zip" "$NAME" )
( cd "$OUT" && sha256sum "$NAME-team.zip" > "$NAME-team.zip.sha256" )
rm -rf "$OUT/stage"
echo "Package: $OUT/$NAME-team.zip"

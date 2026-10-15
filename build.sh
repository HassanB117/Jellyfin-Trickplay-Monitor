#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
OUT="$ROOT/publish"
SOLUTION="$ROOT/Jellyfin.Plugin.TrickplayMonitor.sln"
PROJECT="$ROOT/Jellyfin.Plugin.TrickplayMonitor/Jellyfin.Plugin.TrickplayMonitor.csproj"

rm -rf "$OUT"

dotnet restore "$SOLUTION"
dotnet build "$SOLUTION" -c Release --no-restore --warnaserror
dotnet test "$SOLUTION" -c Release --no-build --no-restore
dotnet format "$SOLUTION" --verify-no-changes --no-restore
node --test "$ROOT/tests/dashboard.test.cjs"
dotnet publish "$PROJECT" \
  -c Release \
  --no-restore \
  -o "$OUT"

echo
echo "Built plugin:"
ls -lh "$OUT/Jellyfin.Plugin.TrickplayMonitor.dll"

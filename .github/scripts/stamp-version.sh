#!/usr/bin/env bash
# Writes the version onto the loading screen, which shows before the app's own code can say what version it is.
# Usage: stamp-version.sh <index.html> <version>
set -euo pipefail

sed -i "s|\(<div class=\"loading-version\">\)[^<]*<|\1Version $2<|" "$1"
grep -q "<div class=\"loading-version\">Version $2</div>" "$1" || { echo "Failed to set the loading screen version" >&2; exit 1; }

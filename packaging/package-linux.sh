#!/usr/bin/env bash
# Packs a self-contained Linux publish folder into the portable archive App Launcher installs.
#
#   package-linux.sh <publish folder> <version> <rid> <output folder>
#
# The archive is named Snipnova-<version>-<rid>.tar.gz and holds the files at its top level, with the
# "Snipnova" executable among them. App Launcher finds the archive by that name and the app by that file.
set -euo pipefail

publish="${1:?usage: package-linux.sh <publish folder> <version> <rid> <output folder>}"
version="${2:?version is missing}"
rid="${3:?runtime identifier is missing}"
out="${4:?output folder is missing}"

if [ ! -f "$publish/Snipnova" ]; then
  echo "package-linux: $publish/Snipnova is missing (publish src/Snipnova.Desktop for $rid first)." >&2
  exit 1
fi

chmod +x "$publish/Snipnova"
mkdir -p "$out"
archive="$out/Snipnova-$version-$rid.tar.gz"
# Fixed owner and order: the same publish folder always gives the same archive.
tar --sort=name --owner=0 --group=0 --numeric-owner -C "$publish" -czf "$archive" .
echo "$archive"

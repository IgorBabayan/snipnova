#!/usr/bin/env bash
# Packs a natively compiled Linux publish folder into the portable archive App Launcher installs.
#
#   package-linux.sh <publish folder> <version> <rid> <output folder>
#
# The archive is named Snipnova-<version>-<rid>.tar.gz and holds the files at its top level, with the
# "Snipnova" executable among them. App Launcher finds the archive by that name and the app by that file.
# Debug symbols (*.pdb, *.dbg) are left out: nothing reads them on the user's machine.
set -euo pipefail

publish="${1:?usage: package-linux.sh <publish folder> <version> <rid> <output folder>}"
version="${2:?version is missing}"
rid="${3:?runtime identifier is missing}"
out="${4:?output folder is missing}"

if [ ! -f "$publish/Snipnova" ]; then
  echo "package-linux: $publish/Snipnova is missing (publish src/Snipnova.Desktop for $rid first)." >&2
  exit 1
fi

# A publish without Native AOT has the application in Snipnova.dll, beside a host and the whole .NET runtime.
if [ -f "$publish/Snipnova.dll" ]; then
  echo "package-linux: $publish holds Snipnova.dll, so it is not a Native AOT publish (was PublishAot switched off?)." >&2
  exit 1
fi

chmod +x "$publish/Snipnova"
mkdir -p "$out"
archive="$out/Snipnova-$version-$rid.tar.gz"
# Fixed owner and order: the same publish folder always gives the same archive.
tar --sort=name --owner=0 --group=0 --numeric-owner --exclude='*.pdb' --exclude='*.dbg' -C "$publish" -czf "$archive" .
echo "$archive"

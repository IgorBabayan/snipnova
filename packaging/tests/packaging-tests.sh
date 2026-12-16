#!/usr/bin/env bash
# Tests of the release packaging: the version of the next release, the Linux archive and the names App Launcher
# looks for (AppCatalog in the game-dock repository). Run from anywhere: bash packaging/tests/packaging-tests.sh
set -uo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
failed=0

check() { # check <name> <expected> <actual>
  if [ "$2" = "$3" ]; then
    echo "ok   $1"
  else
    echo "FAIL $1: expected '$2', got '$3'"
    failed=1
  fi
}

props() { # props <version> -> path of a Directory.Build.props with that <Version>
  printf '<Project>\n  <PropertyGroup>\n    <Version>%s</Version>\n  </PropertyGroup>\n</Project>\n' "$1" > "$work/props.xml"
  echo "$work/props.xml"
}

next() { # next <configured version> <released tags...>
  local configured="$1"; shift
  printf '%s\n' "$@" | bash "$root/packaging/next-version.sh" "$(props "$configured")" 2>/dev/null
}

# --- next-version.sh ---
check "first release uses the configured version"       "0.1.0"  "$(next 0.1.0)"
check "a released version gives the next patch"         "0.1.1"  "$(next 0.1.0 v0.1.0)"
check "the next patch follows the highest release"      "0.1.11" "$(next 0.1.0 v0.1.2 v0.1.10 v0.1.9)"
check "a raised version wins over the releases"         "0.2.0"  "$(next 0.2.0 v0.1.7)"
check "a release above the configured version counts"   "1.0.1"  "$(next 0.2.0 v1.0.0 v0.1.7)"
check "tags without v and with CRLF are understood"     "0.1.3"  "$(next 0.1.0 $'0.1.2\r')"
check "tags that are not versions are ignored"          "0.1.1"  "$(next 0.1.0 v0.1.0 v0.2.0-beta nightly)"
check "the repository's own version is readable"        "0"      "$(bash "$root/packaging/next-version.sh" "$root/Directory.Build.props" < /dev/null > /dev/null 2>&1; echo $?)"
check "a version that is not Major.Minor.Patch fails"   "1"      "$(next 0.1 > /dev/null; echo $?)"

# --- package-linux.sh ---
publish="$work/publish"
mkdir -p "$publish/sub"
printf '#!/bin/sh\n' > "$publish/Snipnova"   # not executable on purpose
echo lib > "$publish/sub/libSkiaSharp.so"

archive="$(bash "$root/packaging/package-linux.sh" "$publish" 0.1.5 linux-x64 "$work/dist")"
check "the archive path is printed"                     "$work/dist/Snipnova-0.1.5-linux-x64.tar.gz" "$archive"
# PlatformInfo.LinuxBuildPattern("Snipnova-") in App Launcher, for linux-x64 and linux-arm64.
[[ "$(basename "$archive")" =~ ^Snipnova-.*-linux-(x64|arm64)\.tar\.gz$ ]]
check "App Launcher finds the archive by its name"      "0" "$?"

mkdir -p "$work/unpacked"
tar -xzf "$archive" -C "$work/unpacked"
[ -x "$work/unpacked/Snipnova" ]
check "the executable is at the top level and runnable" "0" "$?"
[ -f "$work/unpacked/sub/libSkiaSharp.so" ]
check "sub folders are packed"                          "0" "$?"

bash "$root/packaging/package-linux.sh" "$work/dist" 0.1.5 linux-x64 "$work/dist2" > /dev/null 2>&1
check "a folder without the executable fails"           "1" "$?"

# --- installer/Snipnova.iss ---
iss="$root/installer/Snipnova.iss"
check "the installer keeps App Launcher's AppId"        "1" "$(grep -c '^AppId={{322D06F2-4DE3-4201-8E92-7F2753A24A71}$' "$iss")"
check "the installer is named as App Launcher expects"  "1" "$(grep -c '^OutputBaseFilename=Snipnova-{#AppVersion}-win-x64-setup$' "$iss")"
check "the installer installs Snipnova.exe"             "1" "$(grep -c '^#define AppExeName "Snipnova.exe"$' "$iss")"

exit "$failed"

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
echo symbols > "$publish/Snipnova.dbg"
echo symbols > "$publish/Snipnova.Core.pdb"
echo symbols > "$publish/sub/libSkiaSharp.pdb"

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

check "debug symbols are left out of the archive"       "0" "$(find "$work/unpacked" \( -name '*.pdb' -o -name '*.dbg' \) | wc -l | tr -d ' ')"
check "nothing else is left out"                        "2" "$(find "$work/unpacked" -type f | wc -l | tr -d ' ')"

bash "$root/packaging/package-linux.sh" "$work/dist" 0.1.5 linux-x64 "$work/dist2" > /dev/null 2>&1
check "a folder without the executable fails"           "1" "$?"

# A publish that was not compiled ahead of time: the application is a .dll beside its host.
cp -r "$publish" "$work/publish-jit"
echo il > "$work/publish-jit/Snipnova.dll"
bash "$root/packaging/package-linux.sh" "$work/publish-jit" 0.1.5 linux-x64 "$work/dist3" > /dev/null 2>&1
check "a publish without Native AOT fails"              "1" "$?"
[ ! -e "$work/dist3" ]
check "and leaves no archive"                           "0" "$?"

# --- glibc-floor.sh ---
floor() { # floor <limit> <lines of objdump -T ...> -> the printed version
  local limit="$1"; shift
  printf '%s\n' "$@" | bash "$root/packaging/glibc-floor.sh" "$limit" 2>/dev/null
}
sym() { printf '0000000000000000      DF *UND*  0000000000000000 (%s) %s' "$1" "$2"; }
check "the newest glibc version is printed"             "2.38" "$(floor 2.39 "$(sym GLIBC_2.2.5 read)" "$(sym GLIBC_2.38 fmod)" "$(sym GLIBC_2.34 dlopen)")"
check "versions compare as numbers, not as text"        "2.34" "$(floor 2.39 "$(sym GLIBC_2.4 a)" "$(sym GLIBC_2.34 b)" "$(sym GLIBC_2.9 c)")"
check "the limit itself is allowed"                     "0"    "$(floor 2.39 "$(sym GLIBC_2.39 a)" > /dev/null; echo $?)"
check "a newer glibc than the limit fails"              "1"    "$(floor 2.39 "$(sym GLIBC_2.17 a)" "$(sym GLIBC_2.41 b)" > /dev/null; echo $?)"
check "and still says which one it is"                  "2.41" "$(floor 2.39 "$(sym GLIBC_2.17 a)" "$(sym GLIBC_2.41 b)")"
check "other libraries' versions do not count"          "2.17" "$(floor 2.39 "$(sym GLIBC_2.17 a)" "$(sym GLIBCXX_3.4.30 b)" "$(sym GCC_3.0 c)" "$(sym GLIBC_PRIVATE d)")"
check "input without glibc versions fails"              "1"    "$(floor 2.39 "not a dynamic object" > /dev/null; echo $?)"
check "a limit that is not a version fails"             "1"    "$(floor latest "$(sym GLIBC_2.17 a)" > /dev/null; echo $?)"

# --- smoke-test.sh ---
fake() { # fake <folder> <file name> <what --background does> <what --quit does>: a stand-in for the application
  mkdir -p "$1"
  printf '#!/bin/sh\nflag="$(dirname "$0")/quit"\ncase "$1" in\n  --background) %s ;;\n  --quit) %s ;;\nesac\n' "$3" "$4" > "$1/$2"
  chmod +x "$1/$2"
}
smoke() { # smoke <folder> [timeout in seconds, 1]
  SMOKE_SETTLE_SECONDS=0.3 SMOKE_TIMEOUT_SECONDS="${2:-1}" bash "$root/packaging/smoke-test.sh" "$1" > /dev/null 2>&1; echo $?
}
until_quit='while [ ! -f "$flag" ]; do sleep 0.05; done'

fake "$work/app-good" Snipnova "$until_quit; exit 0" ': > "$flag"'
check "an application that starts and quits passes"     "0" "$(smoke "$work/app-good")"
fake "$work/app-exe" Snipnova.exe "$until_quit; exit 0" ': > "$flag"'
check "Snipnova.exe is started on Windows"              "0" "$(smoke "$work/app-exe")"
fake "$work/app-crash" Snipnova "exit 134" ': > "$flag"'
check "an application that dies at the start fails"     "1" "$(smoke "$work/app-crash")"
fake "$work/app-badexit" Snipnova "$until_quit; exit 3" ': > "$flag"'
check "a failing exit code after --quit fails"          "1" "$(smoke "$work/app-badexit")"
fake "$work/app-noquit" Snipnova "exec sleep 600" 'exit 3'
check "a second launch that never gets through fails"   "1" "$(smoke "$work/app-noquit")"
# A slow start: the first launches with --quit find nobody listening yet, exit with code 1 and are tried again.
fake "$work/app-slow" Snipnova "$until_quit; exit 0" \
  'n=$(($(cat "$flag.tries" 2>/dev/null || echo 0) + 1)); echo $n > "$flag.tries"; [ $n -ge 3 ] || exit 1; : > "$flag"'
check "an application that answers late passes"         "0" "$(smoke "$work/app-slow" 10)"
check "and is asked until it answers"                   "3" "$(cat "$work/app-slow/quit.tries")"
fake "$work/app-early" Snipnova "sleep 0.6; exit 0" 'exit 1'
check "an application that exits by itself fails"       "1" "$(smoke "$work/app-early")"
# What a broken single instance looks like: the second launch takes itself for the first and exits quietly.
fake "$work/app-deaf" Snipnova "echo \$\$ > \"\$flag.pid\"; exec sleep 600" 'exit 0'
check "an application that never hears --quit fails"    "1" "$(smoke "$work/app-deaf")"
kill -0 "$(cat "$work/app-deaf/quit.pid")" 2>/dev/null
check "and is not left running"                         "1" "$?"
mkdir -p "$work/app-none"
check "a folder without the application fails"          "1" "$(smoke "$work/app-none")"

# --- installer/Snipnova.iss ---
iss="$root/installer/Snipnova.iss"
check "the installer keeps App Launcher's AppId"        "1" "$(grep -c '^AppId={{322D06F2-4DE3-4201-8E92-7F2753A24A71}$' "$iss")"
check "the installer is named as App Launcher expects"  "1" "$(grep -c '^OutputBaseFilename=Snipnova-{#AppVersion}-win-x64-setup$' "$iss")"
check "the installer installs Snipnova.exe"             "1" "$(grep -c '^#define AppExeName "Snipnova.exe"$' "$iss")"
check "the installer leaves the debug symbols out"      "1" "$(grep -c '^Source: "{#SourceDir}\\\*"; DestDir: "{app}"; Excludes: "\*\.pdb"; ' "$iss")"

# --- Native AOT: the project, and the workflows that publish it ---
csproj="$root/src/Snipnova.Desktop/Snipnova.Desktop.csproj"
ci="$root/.github/workflows/ci.yml"
released="$root/.github/workflows/release.yml"
check "the application is published with Native AOT"    "1" "$(grep -c '^ *<PublishAot>true</PublishAot>$' "$csproj")"
check "the native symbols stay out of the publish"      "1" "$(grep -c '^ *<CopyOutputSymbolsToPublishDirectory>false</CopyOutputSymbolsToPublishDirectory>$' "$csproj")"
# Every library the application is made of runs the trimming and AOT analyzers when it is built.
for project in "$root"/src/*/*.csproj; do
  [ "$project" = "$csproj" ] && continue
  check "$(basename "$project" .csproj) is analyzed for AOT" "1" "$(grep -c '^ *<IsAotCompatible>true</IsAotCompatible>$' "$project")"
done
check "no publish switches Native AOT off"              "0" "$(cat "$ci" "$released" | grep -cE 'dotnet publish.*(PublishAot=false|--self-contained|--no-self-contained)')"
check "all three packages are published"                "2" "$(grep -cE '^ +run: dotnet publish src/Snipnova.Desktop -c Release -r (win-x64|\$\{\{ matrix.rid \}\}) ' "$released")"
check "linux-arm64 is built on an Arm runner"           "1" "$(grep -A1 -- '- rid: linux-arm64$' "$released" | grep -c 'os: ubuntu-24.04-arm$')"
check "linux-x64 is built on a fixed image"             "1" "$(grep -A1 -- '- rid: linux-x64$' "$released" | grep -c 'os: ubuntu-24.04$')"
check "no package is built on a moving Linux image"     "0" "$(sed -n '/^  package-linux:/,/^  publish:/p' "$released" | grep -cE '(runs-on|os): ubuntu-latest')"
check "both package jobs start the application"         "2" "$(grep -c 'bash packaging/smoke-test.sh publish$' "$released")"
after() { # after <file> <text> <later text>: 0 when the later text first appears below the other
  local first second
  first="$(grep -n -m1 -- "$2" "$1" | cut -d: -f1)"
  second="$(grep -n -m1 -- "$3" "$1" | cut -d: -f1)"
  [ -n "$first" ] && [ -n "$second" ] && [ "$first" -lt "$second" ]; echo $?
}
check "Windows is started before the installer is built" "0" "$(after "$released" 'bash packaging/smoke-test.sh publish$' 'ISCC.exe')"
check "Linux is started before the archive is packed"   "0" "$(after "$released" 'xvfb-run -a bash packaging/smoke-test.sh publish$' 'package-linux.sh publish')"
check "the glibc of the release is checked"             "0" "$(after "$released" 'glibc-floor.sh 2.39' 'package-linux.sh publish')"
check "CI checks against the same glibc"                "1" "$(grep -c 'glibc-floor.sh 2.39$' "$ci")"
check "CI starts the application on both systems"       "2" "$(grep -c 'bash packaging/smoke-test.sh publish$' "$ci")"
check "CI publishes on Windows and on the release images" "1" "$(grep -c '^ *os: \[windows-latest, ubuntu-24.04, ubuntu-24.04-arm\]$' "$ci")"

# --- .github/workflows/release.yml: update signing ---
release="$root/.github/workflows/release.yml"
line() { grep -n -m1 -- "$1" "$release" | cut -d: -f1; } # line <text> -> number of its first line, empty if absent
check_line="$(line 'update-signing.sh check')"
build_line="$(line 'package-windows:')"
sums_line="$(line 'sha256sum \* > SHA256SUMS.txt')"
sign_line="$(line 'update-signing.sh sign dist')"
create_line="$(line 'gh release create')"
[ -n "$check_line" ] && [ -n "$build_line" ] && [ "$check_line" -lt "$build_line" ]
check "the keys are checked before anything is built"   "0" "$?"
[ -n "$sums_line" ] && [ -n "$sign_line" ] && [ "$sums_line" -lt "$sign_line" ]
check "the checksums are written, then signed"          "0" "$?"
[ -n "$sign_line" ] && [ -n "$create_line" ] && [ "$sign_line" -lt "$create_line" ]
check "the files are signed before the release"         "0" "$?"
check "the release uploads the signatures too"          "1" "$(grep -c 'gh release create "\$TAG" dist/\* ' "$release")"
check "both steps get the signing key"                  "2" "$(grep -c 'UPDATE_SIGNING_KEY: \${{ secrets.UPDATE_SIGNING_KEY }}$' "$release")"
check "both steps get the public key"                   "2" "$(grep -c 'UPDATE_PUBLIC_KEY: \${{ secrets.UPDATE_PUBLIC_KEY || vars.UPDATE_PUBLIC_KEY }}$' "$release")"
# --- .github/workflows: action runtimes ---
# GitHub warns on every job that uses an action built for Node.js 20. These are the last majors that were:
# checkout v4, setup-dotnet v4, upload-artifact v5 and download-artifact v6.
workflows="$root/.github/workflows"
check "the workflows use actions"                       "0" "$(cat "$workflows"/*.yml | grep -qE '^ +- uses: actions/'; echo $?)"
check "no workflow uses a Node.js 20 action"            "0" "$(cat "$workflows"/*.yml | grep -cE 'uses: actions/(checkout@v[1-4]|setup-dotnet@v[1-4]|upload-artifact@v[1-5]|download-artifact@v[1-6])([^0-9]|$)')"

# A .sig must never be taken for a package: App Launcher's patterns end at the package extension.
[[ "Snipnova-0.1.5-linux-x64.tar.gz.sig" =~ ^Snipnova-.*-linux-(x64|arm64)\.tar\.gz$ ]]
check "a signature is not taken for the archive"        "1" "$?"

exit "$failed"

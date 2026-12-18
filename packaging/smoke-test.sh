#!/usr/bin/env bash
# Starts a published Snipnova and asks it to quit: the published application is compiled ahead of time, and
# what the compiler could not see (a type only reached through reflection, a missing native library) only
# shows when it runs.
#
#   smoke-test.sh <publish folder>
#
# The application is started with --background, has to keep running, and has to exit with code 0 after a
# second launch hands it --quit; that covers the start of the user interface, the settings, the shortcuts, the
# tray and the single instance pipe. It needs a display: on Linux without one, run it under xvfb-run.
# Not while your own Snipnova is running: there is one instance per user, and this test would be handed to it.
#
# SMOKE_SETTLE_SECONDS (3): how long the application has to stay up before it is asked to quit.
# SMOKE_TIMEOUT_SECONDS (20): how long it may take to exit after that.
set -uo pipefail

publish="${1:?usage: smoke-test.sh <publish folder>}"
settle="${SMOKE_SETTLE_SECONDS:-3}"
timeout="${SMOKE_TIMEOUT_SECONDS:-20}"

app="$publish/Snipnova"
[ -f "$app.exe" ] && app="$app.exe"
if [ ! -f "$app" ]; then
  echo "smoke-test: $publish/Snipnova is missing (publish src/Snipnova.Desktop first)." >&2
  exit 1
fi

work="$(mktemp -d)"
pid=""
cleanup() {
  [ -n "$pid" ] && kill -9 "$pid" 2> /dev/null
  rm -rf "$work"
}
trap cleanup EXIT

fail() { # fail <message>: prints it with everything the application wrote
  echo "smoke-test: $1" >&2
  cat "$work/primary.log" "$work/quit.log" 2> /dev/null | sed 's/^/  | /' >&2
  exit 1
}

# Its own settings folder on Linux, so the test starts like a first run and leaves nothing behind.
export XDG_CONFIG_HOME="$work/config"

"$app" --background > "$work/primary.log" 2>&1 &
pid=$!

sleep "$settle"
if ! kill -0 "$pid" 2> /dev/null; then
  wait "$pid"
  code=$?
  pid=""
  fail "the application exited with code $code right after it was started."
fi

"$app" --quit > "$work/quit.log" 2>&1 || fail "the second launch (--quit) failed with code $?."

waited=0
while kill -0 "$pid" 2> /dev/null; do
  if [ "$waited" -ge "$((timeout * 10))" ]; then
    fail "the application was still running $timeout seconds after --quit."
  fi
  sleep 0.1
  waited=$((waited + 1))
done

wait "$pid"
code=$?
pid=""
[ "$code" -eq 0 ] || fail "the application exited with code $code after --quit."
echo "smoke-test: $(basename "$app") started and quit cleanly."

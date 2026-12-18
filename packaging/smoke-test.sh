#!/usr/bin/env bash
# Starts a published Snipnova and asks it to quit: the published application is compiled ahead of time, and
# what the compiler could not see (a type only reached through reflection, a missing native library) only
# shows when it runs.
#
#   smoke-test.sh <publish folder>
#
# The application is started with --background, has to keep running, and has to exit with code 0 once a second
# launch has handed it --quit; that covers the start of the user interface, the settings, the shortcuts, the
# tray and the single instance pipe. A second launch that finds nobody to hand --quit to exits with code 1 and is
# tried again, so a slow machine (a fresh runner that first builds its font cache) only makes the test slower.
# It needs a display: on Linux without one, run it under xvfb-run.
# Not while your own Snipnova is running: there is one instance per user, and this test would be handed to it.
#
# SMOKE_SETTLE_SECONDS (1): how long the application has to stay up before it is asked to quit.
# SMOKE_TIMEOUT_SECONDS (60): how long, from then, it may take to take --quit and exit.
set -uo pipefail

publish="${1:?usage: smoke-test.sh <publish folder>}"
settle="${SMOKE_SETTLE_SECONDS:-1}"
timeout="${SMOKE_TIMEOUT_SECONDS:-60}"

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

fail() { # fail <message>: prints it with what the application wrote and, on Linux, what it was doing
  echo "smoke-test: $1" >&2
  echo "  output of the application:" >&2
  sed 's/^/  | /' "$work/primary.log" >&2
  if [ -s "$work/quit.log" ]; then
    echo "  output of the launches with --quit:" >&2
    sort "$work/quit.log" | uniq -c | sed 's/^/  | /' >&2
  fi
  if [ -n "$pid" ] && [ -d "/proc/$pid/task" ]; then
    echo "  threads of the application (name, state, wait channel):" >&2
    for task in /proc/"$pid"/task/*; do
      printf '  | %-20s %s %s\n' "$(cat "$task/comm" 2> /dev/null)" \
        "$(awk '{print $3}' "$task/stat" 2> /dev/null)" "$(cat "$task/wchan" 2> /dev/null)" >&2
    done
    echo "  single instance pipes:" >&2
    ls -l "${TMPDIR:-/tmp}"/CoreFxPipe_* 2>&1 | sed 's/^/  | /' >&2
  fi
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

started=$SECONDS
deadline=$((SECONDS + timeout))
attempts=0
handed=""
while kill -0 "$pid" 2> /dev/null; do
  if [ "$SECONDS" -ge "$deadline" ]; then
    if [ -n "$handed" ]; then
      fail "the application was still running $timeout seconds after it was handed --quit."
    fi
    fail "no launch could hand --quit to the application in $timeout seconds ($attempts tried)."
  fi
  if [ -z "$handed" ]; then
    attempts=$((attempts + 1))
    # Each launch waits up to three seconds for the running application before it gives up with code 1.
    if "$app" --quit >> "$work/quit.log" 2>&1; then
      handed="yes"
    else
      sleep 0.5
      continue
    fi
  fi
  sleep 0.1
done

wait "$pid"
code=$?
pid=""
[ -n "$handed" ] || fail "the application exited with code $code before it was handed --quit."
[ "$code" -eq 0 ] || fail "the application exited with code $code after --quit."
echo "smoke-test: $(basename "$app") started and quit cleanly ($attempts launch(es) with --quit, $((SECONDS - started)) s)."

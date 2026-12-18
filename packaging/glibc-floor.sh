#!/usr/bin/env bash
# Prints the newest glibc version the given dynamic symbols ask for, and fails when it is above the limit.
#
#   objdump -T publish/Snipnova | glibc-floor.sh <highest allowed version>
#
# A natively compiled executable is linked against the glibc of the machine that builds it, and then does not
# start on a distribution with an older one ("version `GLIBC_2.xx' not found"). The printed version is the
# oldest glibc the release runs on; the limit keeps a newer build image from raising it unnoticed.
set -euo pipefail

limit="${1:?usage: objdump -T <binary> | glibc-floor.sh <highest allowed version>}"
pattern='^[0-9]+(\.[0-9]+)+$'
if [[ ! "$limit" =~ $pattern ]]; then
  echo "glibc-floor: the limit must be a version such as 2.39 (found '$limit')." >&2
  exit 1
fi

# GLIBC_PRIVATE and the versions of other libraries (GLIBCXX_3.4, GCC_3.0) do not count.
floor="$({ grep -oE '(^|[^A-Za-z_])GLIBC_[0-9]+(\.[0-9]+)+' || true; } | sed 's/.*GLIBC_//' | sort -uV | tail -n 1)"
if [ -z "$floor" ]; then
  echo "glibc-floor: no GLIBC_x.y symbol version was found. Pipe the output of 'objdump -T <binary>' in." >&2
  exit 1
fi

echo "$floor"
if [ "$(printf '%s\n%s\n' "$floor" "$limit" | sort -V | tail -n 1)" != "$limit" ]; then
  echo "glibc-floor: the build needs glibc $floor, which is newer than the allowed $limit." >&2
  exit 1
fi

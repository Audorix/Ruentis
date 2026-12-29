#!/usr/bin/env bash
# Runs one part of the integration tests, so that GitHub can run the parts side by side (.github/workflows/ci.yml).
#
#   scripts/integration-tests-part.sh 1 4     # part 1 of 4
#
# Build the solution in Release first. The parts are made from the list of test classes in the built program: every
# class is in exactly one part, new ones too. A test that runs for more than five minutes is named in the output.
set -euo pipefail

part=${1:?part}; parts=${2:?number of parts}
cd "$(dirname "$0")/../tests/Audorix.Ruentis.IntegrationTests"
program=bin/Release/net10.0/Audorix.Ruentis.IntegrationTests
[ -x "$program" ] || program=$program.exe

mapfile -t classes < <("$program" -list classes | tr -d '\r' | grep '^Audorix\.' | sort)
arguments=()
for i in "${!classes[@]}"; do
  if [ $((i % parts)) -eq $((part - 1)) ]; then arguments+=(-class "${classes[$i]}"); fi
done
if [ "${#arguments[@]}" -eq 0 ]; then echo "No test classes in part $part of $parts" >&2; exit 1; fi

echo "Part $part of $parts: $((${#arguments[@]} / 2)) of ${#classes[@]} test classes"
exec "$program" "${arguments[@]}" -longRunning 300

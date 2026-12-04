#!/bin/sh
# Is the C# simulation still the web version's, number for number?
#
#   unity/Tools/parity/check.sh [ticks]          (from anywhere; needs node and dotnet)
#
# Plays the same scripted match in both, in each kind of game, and compares every number of
# every tick. The web version's own sines and cosines are taped and handed to the C# (no two
# machines agree on those to the last digit), so nothing is allowed to differ. See unity/README.md.
set -e
cd "$(dirname "$0")/../../.."
ticks="${1:-7200}"
out=unity/Tools/parity/out
mkdir -p "$out"
npx vite build --ssr apple/Tools/parity/dump.ts --outDir "$out" --logLevel error
dotnet build unity/Tools/SimDump -c Release -v q --nologo | grep -E "error|Warn|Error" | grep -v " 0 " || true
failed=0
for run in "deathmatch 1337" "royale 1337" "teams 99" "duos 4242" "royale 7"; do
  set -- $run
  PIT_TAPE="$out/tape" node "$out/dump.js" "$1" "$ticks" "$2" > "$out/web.jsonl"
  PIT_TAPE="$out/tape" dotnet unity/Tools/SimDump/bin/Release/net11.0/SimDump.dll "$1" "$ticks" "$2" > "$out/unity.jsonl" 2> "$out/tape.txt"
  printf '%-10s seed %-5s ' "$1" "$2"
  python3 unity/Tools/parity/exact.py "$out/web.jsonl" "$out/unity.jsonl" || failed=1
  grep -q ", 0 questions" "$out/tape.txt" || { cat "$out/tape.txt"; failed=1; }
done
rm -f "$out/tape"
exit $failed

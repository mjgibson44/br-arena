#!/bin/sh
# Is the C# synthesiser still the native one, sample for sample?
#
#   unity/Tools/AudioDump/parity/check.sh [out-dir]      (from anywhere; needs dotnet, and swiftc on a Mac)
#
# AudioDump writes down every take it makes as a script: the calls, the blocks, the numbers exact.
# The same scripts are played to apple/ThePit/Audio/Synth.swift, compiled here by itself (no Xcode
# project, no audio hardware), and AudioDump is run again with what that put out to set its own
# against. The two share a seed, so nothing is left to chance: on one machine they agree to the
# last bit. The .wav files, the scripts and the native samples are left in out-dir.
set -e
cd "$(dirname "$0")/../../../.."
out="${1:-${TMPDIR:-/tmp}/pit-audio}"
mkdir -p "$out/native"
dotnet build unity/Tools/AudioDump -c Release -v q --nologo | grep -E "error|Warn|Error" | grep -v " 0 " || true
dotnet unity/Tools/AudioDump/bin/Release/net11.0/AudioDump.dll "$out" --scripts
swiftc -O -module-cache-path "$out/native/modules" -o "$out/native/play" \
  apple/ThePit/Audio/Synth.swift unity/Tools/AudioDump/parity/Stubs.swift unity/Tools/AudioDump/parity/main.swift
"$out/native/play" "$out/script" "$out/native"
dotnet unity/Tools/AudioDump/bin/Release/net11.0/AudioDump.dll "$out" --ref "$out/native"

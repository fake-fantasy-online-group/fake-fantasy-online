#!/usr/bin/env bash
# Source Documentation/tools/activate-dotnet-test-toolchain.sh first. No Unity process/build.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
: "${FFO_MONO_ROOT:?Activate managed toolchain}"
: "${FFO_CSC:?Activate managed toolchain}"
: "${FFO_FRAMEWORK_DIR:?Activate managed toolchain}"
R="$ROOT/Assets/FakeFantasyOnline/Runtime"
OUT="$(mktemp -d)"; trap 'rm -rf "$OUT"' EXIT
find "$FFO_FRAMEWORK_DIR" "$FFO_FRAMEWORK_DIR/Facades" -maxdepth 1 -name '*.dll' 2>/dev/null | sort | sed 's/^/-r:/' > "$OUT/framework.rsp"
"$FFO_MONO_ROOT/bin/mono" "$FFO_CSC" -noconfig -nostdlib+ @"$OUT/framework.rsp" -nologo -langversion:9.0 -out:"$OUT/Contract.exe" \
 "$R/Foundation/Result.cs" "$R/Foundation/ClientLogFileStore.cs" "$R/Foundation/ClientLogRedactor.cs" \
 "$R/Foundation/ClientLogReportCommand.cs" "$R/Foundation/ClientLogReportBuilder.cs" "$R/Foundation/PlayerLogFilter.cs" \
 "$R/Application/IClientLogReportCommands.cs" "$R/Protocol/PrivateServerClientLogCodec.cs" \
 "$ROOT/Tests/ClientLogReport/ClientLogReportContract.cs"
"$FFO_MONO_ROOT/bin/mono" "$OUT/Contract.exe" "$ROOT"

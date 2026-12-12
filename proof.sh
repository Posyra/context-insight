#!/bin/zsh
# Usage: ./proof.sh [--dashboard]; builds and runs the proof harness, writing PNGs to ./proof-out.
export PATH="$HOME/.dotnet:$PATH" DOTNET_ROOT="$HOME/.dotnet" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
cd "$(dirname "$0")"
dotnet build tests/ContextInsight.Proof/ContextInsight.Proof.csproj -c Debug 2>&1 | grep -E ' error |warning CS' | sed -E "s#$PWD/##g; s# \[/Users.*\$##" | sort -u | head -40
[ ${pipestatus[1]} -ne 0 ] && { echo "proof build failed"; exit 1; }
dotnet tests/ContextInsight.Proof/bin/Debug/net11.0/ContextInsight.Proof.dll "$PWD/proof-out" "$@" 2>&1 | grep -E '^(PASS|FAIL|SHOT|ERROR|ALL|[0-9]+ FAIL|      |   at )' | head -80
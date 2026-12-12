#!/bin/zsh
# Usage: ./build.sh [Debug|Release] [extra msbuild args]; prints only diagnostics.
export PATH="$HOME/.dotnet:$PATH" DOTNET_ROOT="$HOME/.dotnet" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
cd "$(dirname "$0")"
dotnet build ContextInsight.csproj -c "${1:-Debug}" "${@:2}" 2>&1 | grep -E 'error|warning CS|PackageCreated' | sed -E "s#$PWD/##g; s# \[/Users.*\$##" | sort -u | head -${LINES_MAX:-60}
echo "build exit: ${pipestatus[1]}"

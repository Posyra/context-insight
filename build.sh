#!/usr/bin/env sh
# Usage: ./build.sh [Debug|Release] [dotnet build arguments...]
set -eu
cd "$(dirname "$0")"
if ! command -v dotnet >/dev/null 2>&1 && [ -x "$HOME/.dotnet/dotnet" ]; then
    export DOTNET_ROOT="$HOME/.dotnet" PATH="$HOME/.dotnet:$PATH"
fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
configuration=${1:-Debug}
if [ "$#" -gt 0 ]; then shift; fi
exec dotnet build ContextInsight.csproj -c "$configuration" --nologo "$@"

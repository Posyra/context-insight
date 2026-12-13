#!/usr/bin/env sh
# Usage: ./proof.sh [--dashboard] [--integration] [--bundle] [--examples] [--english] [--replay]
set -eu
cd "$(dirname "$0")"
if ! command -v dotnet >/dev/null 2>&1 && [ -x "$HOME/.dotnet/dotnet" ]; then
    export DOTNET_ROOT="$HOME/.dotnet" PATH="$HOME/.dotnet:$PATH"
fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
for option in "$@"; do
    if [ "$option" = --integration ] || [ "$option" = --bundle ]; then
        ./build.sh Release -t:EverywherePack
        break
    fi
done
exec dotnet run --project tests/ContextInsight.Proof/ContextInsight.Proof.csproj -c Debug -- "$PWD/proof-out" "$@"

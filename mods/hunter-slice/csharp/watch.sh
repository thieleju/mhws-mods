#!/bin/sh
# Rebuilds on save and deploys the merged plugin, which REFramework hot-reloads.
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_WATCH_SUPPRESS_EMOJIS=1
cd "$(dirname "$0")" && exec "$DOTNET_ROOT/dotnet" watch --no-hot-reload build -nologo

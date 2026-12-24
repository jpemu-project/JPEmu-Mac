#!/bin/bash
cd "$(dirname "$0")/../../src"; export AVALONIA_TELEMETRY_OPTOUT=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
timeout 110 dotnet build -r win-x64 --no-restore 2>&1 | grep -E "error|成功" | sort -u | sed 's/\[C:.*//;s/.*JPEmu-Mac.src.//' | cut -c1-260 | head -40

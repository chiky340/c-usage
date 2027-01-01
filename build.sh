#!/usr/bin/env bash
# Compiles ClaudeUsage.exe with the compiler built into Windows, into %LOCALAPPDATA%\ClaudeUsage.
# Quit the running app first (right-click the icon > Quit), or the .exe will be locked.
set -euo pipefail
cd "$(dirname "$0")"

local_app_data=$(cd /mnt/c && cmd.exe /c 'echo %LOCALAPPDATA%' 2>/dev/null | tr -d '\r')
out=$(wslpath "$local_app_data")/ClaudeUsage
mkdir -p "$out"
cp ClaudeUsage.cs "$out/ClaudeUsage.cs"
echo "static class Config { public const string Distro = \"$WSL_DISTRO_NAME\"; }" > "$out/Config.cs"

cd "$out"
/mnt/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe /nologo /codepage:65001 /optimize /warn:4 \
  /target:winexe /out:ClaudeUsage.exe \
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll \
  ClaudeUsage.cs Config.cs
rm ClaudeUsage.cs Config.cs
echo "Built $local_app_data\\ClaudeUsage\\ClaudeUsage.exe"

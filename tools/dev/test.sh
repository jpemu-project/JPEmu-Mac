#!/bin/bash
# テストを2組に分けて同時に流す。保存フォルダ（data）は実行ファイルの隣にできるので、片方は写しのフォルダで流す（同じ所だと、たがいのファイルを消し合う）
cd "$(dirname "$0")/../.."; export DOTNET_CLI_TELEMETRY_OPTOUT=1
B=tests/JPEmuRenamer.Tests/bin/Debug/net8.0/win-x64; C=tests/JPEmuRenamer.Tests/bin/Debug/net8.0/win-x64-2; O="${1:-work}"; mkdir -p "$O"
dotnet build tests/JPEmuRenamer.Tests -v q 2>&1 | grep -E " error |エラー" | sort -u
rm -rf "$C"; cp -r "$B" "$C"; rm -rf "$C/data"
dotnet vstest "$C/JPEmuRenamer.Tests.dll" --TestCaseFilter:"FullyQualifiedName~DebugRound" > "$O/tt1.txt" 2>&1 &
dotnet vstest "$B/JPEmuRenamer.Tests.dll" --TestCaseFilter:"FullyQualifiedName!~DebugRound" > "$O/tt2.txt" 2>&1 & wait
grep -hE "成功!|失敗|中止" "$O/tt1.txt" "$O/tt2.txt"

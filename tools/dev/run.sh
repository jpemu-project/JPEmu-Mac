#!/bin/bash
# 使い方: run.sh <出力フォルダ> <手順> [秒]。win-x64 版で画面の動きを確かめる（JPEMU_HOME は試験用のフォルダ）
S="${JPEMU_SCRATCH:-$(cd "$(dirname "$0")/../.." && pwd)/work/dev}"
B="$(cd "$(dirname "$0")/../.." && pwd)/src/bin/Debug/net8.0/win-x64/JPEmuMac.exe"
export JPEMU_HOME="$(cygpath -w "${HOMEDIR:-$S/home}")" JPEMU_DEV_OUT="$(cygpath -w "$S/$1")" JPEMU_DEV="$2"
mkdir -p "$S/$1"; timeout ${3:-60} "$B"; echo "exit $?"
grep -v "dev: " "${HOMEDIR:-$S/home}/data/log.txt" | tail -${LINES_:-30}

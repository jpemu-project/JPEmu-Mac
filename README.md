# JPEmu Renamer for Mac (beta)

**English** — A free emulator launcher for Mac that manages, renames (by CRC32 against No-Intro / OfflineList DATs) and plays your own ROM dumps with built-in libretro cores. This is the Mac edition of [JPEmu Renamer for Windows](https://github.com/jpemu-project/JPEmu-Renamer).

- **Download:** https://jpemu-project.github.io/en/#download-mac
- **Requires:** macOS 12 or later on a Mac with Apple silicon (M1 or later). Intel Macs are not supported.
- **First launch:** macOS blocks the app. Open it once, close the warning, then go to System Settings → Privacy & Security and click **Open Anyway**.
- **Beta:** demanding 3D systems may not work, because OpenGL on the Mac stops at version 4.1. Sega ST-V is not supported (its core has no Mac build). Back up important ROMs and saves first.
- **Not included:** ROMs, BIOS files and cores. Cores are downloaded from libretro (buildbot.libretro.com) when you ask for them.

---

自分で吸い出した ROM を **管理・リネーム・起動** まで1本で扱う、無料のエミュレーターランチャーです。[Windows 版](https://github.com/jpemu-project/JPEmu-Renamer)と同じ機能を、Mac で使えるようにしたものです（ベータ版）。

- ダウンロード：https://jpemu-project.github.io/#download-mac
- 必要なもの：macOS 12 以降、Apple シリコンの Mac（M1 以降）。インテルの Mac では動きません
- 開き方と使い方：[はじめにお読みください.html](はじめにお読みください.html)

ROM・BIOS・コアは含みません。

## Windows 版との違い

- セガ ST-V は、Mac 用のコア（Kronos）が無いので遊べません
- 音の「排他モード」（WASAPI）はありません
- 外部エミュレーターは、Mac 用のアプリを指定します
- 設定とセーブは `~/Library/Application Support/JPEmuRenamer/data` に入ります。アプリの隣に `data` フォルダを作っておくと、そちらに入ります

## 作り方 / Build

.NET 8 SDK で次を実行します。`nuget.config` は手元の部品だけを使う設定なので、`--source` で nuget.org を指定します。

```
dotnet publish src/JPEmuMac.csproj -c Release -r osx-arm64 --self-contained -o publish --source https://api.nuget.org/v3/index.json
```

- 配布用の zip は `python tools/package.py` で作ります（Windows の上で動きます）。`downloads/nuget` に部品、`downloads/rcodesign` に [rcodesign](https://github.com/indygreg/apple-platform-rs) 0.29.0、Python に Pillow が要ります。出来上がった zip は `python tools/check_package.py <zip>` で点検します
- テストは Windows の上で動かします：`dotnet test tests/JPEmuRenamer.Tests`（部品を nuget.org から取るときは、先に `dotnet restore tests/JPEmuRenamer.Tests --source https://api.nuget.org/v3/index.json`）

## ライセンス / License

GPL-3.0-or-later（[LICENSE](LICENSE)）。同梱している部品は [THIRD-PARTY.md](THIRD-PARTY.md) を見てください。

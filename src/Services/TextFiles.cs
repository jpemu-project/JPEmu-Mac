// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using System.Text.RegularExpressions;

namespace JPEmuRenamer.Services;

/// <summary>文字コードの分からないテキスト（古い DAT など）の読み方を決める</summary>
public static class TextFiles
{
    public static Encoding ShiftJis
    {
        get
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(932);
        }
    }

    /// <summary>
    /// 印（BOM）があればそれに従う。無ければ、UTF-8 として正しければ UTF-8、日本語の並びが出てくれば Shift-JIS、どちらでもなければ欧文の古い文字コード。
    /// ほとんどが正しい UTF-8 で一部だけ壊れているファイルは、全部が化けないように UTF-8 のまま読む
    /// </summary>
    public static Encoding Detect(ReadOnlySpan<byte> data)
    {
        if (Bom(data) is { } bom) return bom;
        var all = data;
        int good = 0, bad = 0;
        while (!data.IsEmpty)
        {
            // 英数字は、どちらでも同じ
            int skip = data.IndexOfAnyExceptInRange((byte)0, (byte)0x7F);
            if (skip < 0) break;
            data = data[skip..];
            if (Rune.DecodeFromUtf8(data, out _, out int used) == System.Buffers.OperationStatus.Done) good++; else bad++;
            data = data[Math.Max(1, used)..];
        }
        if (bad == 0 || good > bad) return Encoding.UTF8;
        // "Pokémon" のような欧文を漢字に化けさせないように、日本語の文字が続いて出てくるときだけ Shift-JIS とみなす
        var text = ShiftJis.GetString(all);
        return Regex.Matches(text, "[\u3000-\u9FFF]{2,}").Any(m => LooksJapanese(m.Value)) && text.Count(c => c is '\uFFFD' or '\u30FB') <= bad ? ShiftJis : Encoding.GetEncoding(1252);
    }

    /// <summary>"préférée" は「é＋英字」の組が3つの漢字に見える。欧文のアクセント付きの字は 0xC0 以上なので、
    /// 続いた2文字の1バイト目がどちらも 0x9F 以下（かなと、よく使う漢字）で、どちらかの2バイト目が 0x80 以上のときだけ、日本語とみなす。
    /// かなは2バイト目が英数字の範囲のものばかり続くことがある（「ポパイ」）ので、1バイト目が2つとも 0x82・0x83（欧文ではまず続かない ‚ と ƒ）なら日本語とみなす（Windows版と同じ）</summary>
    private static bool LooksJapanese(string run)
    {
        var bytes = ShiftJis.GetBytes(run);
        for (int i = 0; i + 3 < bytes.Length; i += 2)
            if ((bytes[i] is 0x82 or 0x83) && (bytes[i + 2] is 0x82 or 0x83) || bytes[i] <= 0x9F && bytes[i + 2] <= 0x9F && (bytes[i + 1] >= 0x80 || bytes[i + 3] >= 0x80)) return true;
        return false;
    }

    /// <summary>XML の読み方。宣言（encoding="…"）に従い、宣言が無い・知らない名前・UTF-8 と書いてあるのに違うときは、中身から決める</summary>
    public static Encoding DetectXml(ReadOnlySpan<byte> data)
    {
        if (Bom(data) is { } bom) return bom;
        var head = Encoding.Latin1.GetString(data[..Math.Min(data.Length, 300)]);
        var name = Regex.Match(head, @"^\s*<\?xml[^>]*?\bencoding\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase).Groups[1].Value.Trim().ToLowerInvariant();
        // .NET の知らない、Shift-JIS の別の名前
        if (name is "windows-31j" or "ms932" or "cp932" or "windows-932" or "x-ms932") return ShiftJis;
        if (name.Length == 0 || name.StartsWith("utf")) return Detect(data);
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(name);
        }
        catch (ArgumentException) { return Detect(data); }
    }

    private static Encoding? Bom(ReadOnlySpan<byte> d) =>
        d.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? Encoding.UTF8
        : d.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) ? Encoding.Unicode
        : d.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]) ? Encoding.BigEndianUnicode : null;
}

// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;

namespace JPEmuRenamer.Services;

/// <summary>
/// あいうえお順に並べるための読み（ひらがな）。漢字は macOS の言葉の区切り（CFStringTokenizer）で読みを求める。
/// それが使えないときは、文字そのもの（カタカナはひらがなにそろえる）で並べる。
/// </summary>
public static class JapaneseReading
{
    private static readonly Dictionary<string, string> cache = new(StringComparer.Ordinal);
    /// <summary>IME で求めた読み（data\readings.json に保存し、次に起動したときも使う）</summary>
    private static readonly Dictionary<string, string> readings = new(StringComparer.Ordinal);
    private static bool loaded, dirty;

    private static string ReadingsPath => System.IO.Path.Combine(Storage.DataDir, "readings.json");

    /// <summary>並べ替え用のキー（ひらがな・全角半角をそろえたもの）。結果は覚えておく</summary>
    public static string Key(string title)
    {
        if (string.IsNullOrEmpty(title)) return "";
        bool needs = NeedsReading(title);
        lock (cache)
        {
            if (cache.TryGetValue(title, out var k)) return k;
            EnsureLoaded();
            if (needs && readings.TryGetValue(title, out var saved))
            {
                k = Normalize(saved);
                cache[title] = k;
                return k;
            }
        }
        // IME への問い合わせは時間がかかるので、ロックの外で行う
        string? phonetic = needs ? Phonetic(title) : null;
        var key = Normalize(phonetic ?? title);
        lock (cache)
        {
            cache[title] = key;
            if (phonetic != null)
            {
                readings[title] = phonetic;
                dirty = true;
            }
        }
        return key;
    }

    /// <summary>
    /// もう求めてある読み（<see cref="Key"/> と同じ形）。まだなら null。
    /// 検索は1文字ごとに全部の題名を見るので、ここで新しく求めて画面を止めない。
    /// </summary>
    public static string? KnownKey(string title)
    {
        lock (cache) return cache.TryGetValue(title, out var k) ? k : null;
    }

    /// <summary>検索で比べる形にそろえる（ひらがな・カタカナ、全角・半角、大文字・小文字、濁点が分かれた形の違いをなくす）</summary>
    public static string Fold(string s)
    {
        try { return Normalize(s); }
        catch (ArgumentException) { return s.ToLowerInvariant(); } // 壊れた文字を含むファイル名など
    }

    /// <summary>
    /// 一覧を出す前に、裏のスレッドで読みを求めておく（初めて開く機種でも、画面が止まらないように）。
    /// 新しく求めた読みは保存する。
    /// </summary>
    public static void Prefetch(IEnumerable<string> titles)
    {
        foreach (var t in titles) Key(t);
        Save();
    }

    /// <summary>新しく求めた読みがあれば data\readings.json に保存する</summary>
    public static void Save()
    {
        string json;
        lock (cache)
        {
            if (!dirty) return;
            json = System.Text.Json.JsonSerializer.Serialize(readings, new System.Text.Json.JsonSerializerOptions
            {
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });
            dirty = false;
        }
        try
        {
            var tmp = ReadingsPath + "." + Environment.CurrentManagedThreadId + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, ReadingsPath, true);
        }
        catch { }
    }

    private static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        try
        {
            if (File.Exists(ReadingsPath))
            {
                var d = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(ReadingsPath));
                if (d != null) foreach (var kv in d) readings[kv.Key] = kv.Value;
            }
        }
        catch { }
    }

    private static bool NeedsReading(string s) => s.Any(c => c >= 0x4E00 && c <= 0x9FFF || c == '々');

    private static readonly object phoneticLock = new();
    private static volatile bool phoneticFailed;

    /// <summary>漢字の読みを求める方法（テストで差し替える）。使えない環境では null</summary>
    public static Func<string, string?>? Source { get; set; } = OperatingSystem.IsMacOS() ? Platform.MacNative.Reading : null;

    private static string? Phonetic(string s)
    {
        if (phoneticFailed || Source is not { } source) return null;
        try
        {
            lock (phoneticLock) return source(s);
        }
        catch (Exception ex)
        {
            Platform.AppLog.Write("reading: " + ex.Message);
            phoneticFailed = true;
            return null;
        }
    }

    /// <summary>全角英数を半角に、カタカナをひらがなに、英字を小文字にそろえる</summary>
    private static string Normalize(string s)
    {
        s = s.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) sb.Append(c >= 'ァ' && c <= 'ヶ' ? (char)(c - 0x60) : c);
        return sb.ToString();
    }

    /// <summary>日本語の照合順（ひらがな・カタカナ、全角・半角の違いは無視）</summary>
    public static readonly CompareInfo Compare = CultureInfo.GetCultureInfo("ja-JP").CompareInfo;
    public const CompareOptions Options = CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth | CompareOptions.IgnoreCase;
}

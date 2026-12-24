using System.Reflection;
using System.Text.RegularExpressions;
using JPEmuRenamer.Services;
using Xunit;

namespace JPEmuRenamer.Tests;

/// <summary>Mac 版の言い方に直っているか（全言語・全文）</summary>
public class MacTests
{
    private static readonly string[] Langs = { "ja", "en", "zh", "zh-Hant", "ko", "fr", "it", "es", "pt", "ru", "de", "pl", "tr", "id", "vi", "th" };
    private static Dictionary<string, Dictionary<string, string>> Tables()
    {
        var p = typeof(Loc).GetMembers(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        foreach (var m in p)
        {
            var v = m is PropertyInfo q ? q.GetValue(null) : null;
            if (v is Dictionary<string, Dictionary<string, string>> t) return t;
        }
        throw new InvalidOperationException();
    }

    [Fact]
    public void NoWindowsOnlyWords()
    {
        var bad = new Regex(@"(?<![A-Za-z.])exe(?![A-Za-z])|Windows|Ctrl|Strg|APPDATA|WASAPI|XInput|DirectInput|Recycle Bin|(?<![A-Za-z])Alt(?![A-Za-z])|\w\\\w");
        var found = new List<string>();
        foreach (var l in Langs)
        {
            foreach (var (k, v) in Tables()[l])
                if (!k.StartsWith("Wasapi") /* Mac では使わない */ && bad.IsMatch(v)) found.Add($"{l} {k}: {v.Replace("\n", " ")}");
            foreach (var (n, t) in new[] { ("Play", HelpContent.Play(l)), ("Rename", HelpContent.Rename(l)) })
            {
                int i = 0;
                foreach (var line in t.Split('\n')) { i++; if (!line.StartsWith("#") && bad.IsMatch(line)) found.Add($"{l} {n}:{i} {line}"); }
            }
        }
        var all = Environment.GetEnvironmentVariable("JPEMU_TEXT_ALL");
        if (all != null) File.WriteAllText(all, string.Join("\n", Langs.SelectMany(l => Tables()[l].Select(t => $"{l}\t{t.Key}\t{t.Value.Replace("\n", " ")}")
            .Concat(HelpContent.Play(l).Split('\n').Concat(HelpContent.Rename(l).Split('\n')).Select(x => $"{l}\tHELP\t{x}")))));
        var dump = Environment.GetEnvironmentVariable("JPEMU_TEXT_DUMP");
        if (dump != null) File.WriteAllText(dump, string.Join("\n", found));
        // トルコ語の Alt は「下の」。
        Assert.Empty(found.Where(f => !(f.StartsWith("tr ") && Regex.IsMatch(f, @"\bAlt (klas|kı)"))));
    }

    [Fact]
    public void EveryLanguageHasMacOwnWords()
    {
        foreach (var l in Langs)
            foreach (var k in new[] { "Yes", "No", "EditCut", "EditCopy", "EditPaste", "CopyReport", "ReportCopied" })
                Assert.False(string.IsNullOrEmpty(Tables()[l].GetValueOrDefault(k)), l + " " + k);
    }
}

/// <summary>Mac のドライブやファイル名のくせで、CD の組やセーブを見失わないか</summary>
public class MacFileNameTests
{
    [Fact]
    public void SheetNamesAreComposed()
    {
        var dir = Path.Combine(Path.GetTempPath(), "jpemu-nfd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // NTFS は2つの書き方を別の名前として扱うので、まとめた名前のファイルも置いて Mac と同じ見え方にする
            var nfc = Path.Combine(dir, "ガンダム.bin");
            File.WriteAllText(nfc, "x");
            var sheet = Path.Combine(dir, "a.cue");
            File.WriteAllText(sheet, "FILE \"" + "ガンダム.bin".Normalize(System.Text.NormalizationForm.FormD) + "\" BINARY\n");
            Assert.Equal(nfc, Assert.Single(SheetFiles.References(sheet)));
            Assert.Equal(sheet, Assert.Single(SheetFiles.For(new[] { nfc }).SheetsOf(nfc)));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void BackslashInSheet()
    {
        var dir = Path.Combine(Path.GetTempPath(), "jpemu-bs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "cd"));
        try
        {
            File.WriteAllText(Path.Combine(dir, "cd", "a.bin"), "x");
            var sheet = Path.Combine(dir, "a.cue");
            File.WriteAllText(sheet, "FILE \"cd\\a.bin\" BINARY\n");
            Assert.Equal(Path.Combine(dir, "cd", "a.bin"), Assert.Single(SheetFiles.References(sheet)));
        }
        finally { Directory.Delete(dir, true); }
    }
}

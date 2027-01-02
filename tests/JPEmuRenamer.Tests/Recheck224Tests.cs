// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;
using System.Text;
using JPEmuRenamer.Models;
using JPEmuRenamer.Services;

namespace JPEmuRenamer.Tests;

/// <summary>2.2.4 の再デバッグで見つかったもの：DAT の文字化け、英語のエラー文、保存の守り</summary>
public class Recheck224Tests : IDisposable
{
    private readonly string language = Loc.Instance.Language;
    public void Dispose() => Loc.Instance.Language = language;

    private const string Title = "ドラゴンクエストⅢ 表示ソ能 (Japan)";
    private const string Clr = "clrmamepro (\n\tname \"テスト\"\n)\ngame (\n\tname \"" + Title + "\"\n\trom ( name \"" + Title + ".nes\" size 4 crc 12345678 )\n)\n";
    private static string Xml(string declaration) => declaration + "<datafile><game name=\"" + Title + "\"><rom name=\"a.nes\" size=\"4\" crc=\"12345678\"/></game></datafile>";

    public static TheoryData<string, string, string> Dats => new()
    {
        { "clr", "", "shift_jis" }, { "clr", "", "utf-8" }, { "clr", "", "utf-16" },
        { "xml", "", "shift_jis" }, { "xml", "", "utf-8" }, { "xml", "", "utf-16" },
        { "xml", "<?xml version=\"1.0\"?>", "shift_jis" },
        { "xml", "<?xml version=\"1.0\" encoding=\"Windows-31J\"?>", "shift_jis" },
        { "xml", "<?xml version=\"1.0\" encoding='Shift_JIS'?>", "shift_jis" },
        { "xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?>", "shift_jis" },
        { "xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?>", "utf-8" },
        { "xml", "<?xml version=\"1.0\" encoding=\"euc-jp\"?>", "euc-jp" },
        { "xml", "<?xml version=\"1.0\" encoding=\"no-such-name\"?>", "utf-8" },
    };

    [Theory, MemberData(nameof(Dats))]
    public void Dat_titles_are_read_in_the_right_encoding(string kind, string declaration, string encoding)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var t = new TempDir();
        var enc = Encoding.GetEncoding(encoding);
        var title = encoding == "euc-jp" ? Title.Replace("Ⅲ", "3") : Title;
        var data = enc.GetPreamble().Concat(enc.GetBytes((kind == "clr" ? Clr : Xml(declaration)).Replace(Title, title))).ToArray();
        var path = t.File("a.dat", data);
        var e = Assert.Single(DatParser.Parse(path));
        Assert.Equal(title, e.Title);
        Assert.Equal(0x12345678u, e.Crc);
        Assert.Equal(title, Assert.Single(DatParser.Parse(t.Zip("a.zip", "a.dat", data))).Title);
    }

    [Theory]
    [InlineData("Pokémon - Edición Roja (Spain)")]
    [InlineData("Ma chanson préférée (France)")]
    [InlineData("Le “Éàb” (France)")]
    [InlineData("Rock ’n’Roll (Europe)")]
    [InlineData("Über Österreich – Spaß (Germany)")]
    public void Old_western_dats_do_not_turn_into_kanji(string title)
    {
        using var t = new TempDir();
        var w = TextFiles.ShiftJis is null ? null! : Encoding.GetEncoding(1252);
        Assert.Equal(title, Assert.Single(DatParser.Parse(t.File("a.dat", w.GetBytes(Clr.Replace("テスト", "x").Replace(Title, title))))).Title);
        Assert.Equal(title, Assert.Single(DatParser.Parse(t.File("b.dat", w.GetBytes(Xml("").Replace(Title, title))))).Title);
    }

    [Theory]
    [InlineData("三國志")]
    [InlineData("ポパイ")]
    [InlineData("スターゲイト")]
    [InlineData("がんばれゴエモン")]
    [InlineData("信長の野望")]
    public void Short_japanese_dats_are_still_read_as_shift_jis(string title)
    {
        using var t = new TempDir();
        Assert.Equal(title, Assert.Single(DatParser.Parse(t.File("a.dat", TextFiles.ShiftJis.GetBytes(Clr.Replace("テスト", "x").Replace(Title, title))))).Title);
    }

    [Fact]
    public void A_mostly_utf8_dat_stays_utf8()
    {
        using var t = new TempDir();
        var data = Encoding.UTF8.GetBytes(Clr).Concat(new byte[] { 0xE9 }).ToArray();
        Assert.Equal(Title, Assert.Single(DatParser.Parse(t.File("a.dat", data))).Title);
    }

    [Fact]
    public void Reasons_are_shown_in_the_chosen_language()
    {
        using var t = new TempDir();
        static Exception Catch(Action a) { try { a(); } catch (Exception ex) { return ex; } throw new InvalidOperationException("no exception"); }
        var zip = t.Zip("b.zip", "b.nes", Enumerable.Range(0, 5000).Select(i => (byte)(i * 7919 >> 3)).ToArray());
        var bytes = File.ReadAllBytes(zip);
        for (int i = 60; i < 200; i++) bytes[i] ^= 0x5A;
        File.WriteAllBytes(zip, bytes);
        var cases = new (Exception ex, string key)[]
        {
            (Catch(() => File.ReadAllBytes(Path.Combine(t.Path, "none.nes"))), "ErrNotFound"),
            (Catch(() => File.ReadAllBytes(Path.Combine(t.Path, "none", "none.nes"))), "ErrNotFound"),
            (Catch(() => Archives.Read(t.File("c.zip", bytes[..300]), "b.nes", s => s.CopyTo(Stream.Null))), "ErrBroken"),
            (Catch(() => Archives.Read(zip, "b.nes", s => s.CopyTo(Stream.Null))), "ErrBroken"),
            (Catch(() => Archives.Read(t.File("d.7z", bytes[..300]), "b.nes", s => s.CopyTo(Stream.Null))), "ErrBroken"),
            (Catch(() => DatParser.Parse(t.File("e.dat", Encoding.UTF8.GetBytes(Xml("")[..60])))), "ErrBroken"),
            (Catch(() => DatParser.Parse(t.File("f.dat", Encoding.UTF8.GetBytes("hello")))), "DatNotDat"),
            (Catch(() => System.Diagnostics.Process.Start(Path.Combine(t.Path, "none.exe"))), "ErrNotFound"),
            (new HttpRequestException("No such host is known."), "ErrNetwork"),
            (new AggregateException(new IOException("x", new System.Net.Sockets.SocketException(10054))), "ErrNetwork"),
            (new DllNotFoundException("x"), "ErrDll"),
            
        };
        foreach (var (code, _) in Loc.Languages)
        {
            Loc.Instance.Language = code;
            foreach (var (ex, key) in cases.Where(c => c.key != "DatNotDat")) Assert.Equal(Loc.T(key), Loc.Error(ex));
            Assert.Equal(Loc.F("ErrOther", "InvalidOperationException"), Loc.Error(new InvalidOperationException("Sequence contains no elements")));
            Assert.Equal(Loc.F("ErrServer", 404), Loc.Error(new HttpRequestException("Not Found", null, System.Net.HttpStatusCode.NotFound)));
        }
        // 自分で書いた文は、そのまま出る
        Loc.Instance.Language = language;
        Assert.Equal(Loc.T("DatNotDat"), Loc.Error(cases.Single(c => c.key == "DatNotDat").ex));
    }

    [Theory]
    [InlineData(28, false, "ErrDiskFull")]
    [InlineData(35, false, "ErrInUse")]
    [InlineData(30, false, "ErrDenied")]
    [InlineData(6, false, "ErrDevice")]
    [InlineData(112, true, "ErrDiskFull")]
    [InlineData(32, true, "ErrInUse")]
    [InlineData(1167, true, "ErrDevice")]
    public void Io_error_numbers_differ_between_windows_and_mac(int code, bool windows, string key) =>
        Assert.Equal(key, Loc.IoErrorKey(code, windows));

    [Fact]
    public void Every_reason_is_translated()
    {
        foreach (var key in new[] { "ErrNotFound", "ErrBroken", "ErrNetwork", "ErrDevice", "ErrPath", "ErrExists", "ErrServer", "ErrDll", "ErrOther" })
        {
            var all = Loc.Languages.Select(l => { Loc.Instance.Language = l.code; return Loc.T(key); }).ToList();
            Assert.Equal(all.Count, all.Distinct().Count());
            Assert.DoesNotContain(key, all);
        }
    }

    /// <summary>試験用の保存フォルダの大事なファイルを、終わったら元に戻す</summary>
    private static void WithFile(string name, Action<string> body)
    {
        var path = Path.Combine(Storage.DataDir, name);
        var all = new[] { path, path + ".bak", path + ".broken" };
        Directory.CreateDirectory(Storage.DataDir);
        var before = all.Select(f => File.Exists(f) ? File.ReadAllBytes(f) : null).ToArray();
        foreach (var f in all) File.Delete(f);
        try { body(path); }
        finally
        {
            for (int i = 0; i < all.Length; i++)
                if (before[i] is { } b) File.WriteAllBytes(all[i], b); else File.Delete(all[i]);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("\0\0\0\0\0\0")]
    [InlineData("{\"Systems\": [")]
    public void Settings_emptied_by_a_power_cut_come_back_from_the_backup(string left) => WithFile("settings.json", path =>
    {
        Storage.SaveSettings(new AppSettings { Systems = new() { new SystemConfig { Name = "ファミコン" } } });
        Storage.SaveSettings(new AppSettings { Systems = new() { new SystemConfig { Name = "ファミコン" }, new SystemConfig { Name = "PC" } } });
        File.WriteAllText(path, left);
        var back = Storage.LoadSettings();
        Assert.Equal("ファミコン", Assert.Single(back.Systems).Name);
        // 壊れた中身で、正しい控えを上書きしない
        File.SetLastWriteTimeUtc(path + ".bak", DateTime.UtcNow.AddHours(-1));
        Storage.SaveSettings(back);
        Assert.Contains("Systems", File.ReadAllText(path + ".bak"));
        Assert.Equal("ファミコン", Assert.Single(Storage.LoadSettings().Systems).Name);
    });

    [Fact]
    public void Deleted_settings_do_not_come_back() => WithFile("settings.json", path =>
    {
        for (int i = 0; i < 2; i++) Storage.SaveSettings(new AppSettings { Systems = new() { new SystemConfig { Name = "ファミコン" } } });
        File.Delete(path);
        Assert.Empty(Storage.LoadSettings().Systems);
    });

    [Fact]
    public void Ratings_emptied_by_a_power_cut_come_back_from_the_backup() => WithFile("ratings.json", path =>
    {
        for (int i = 0; i < 2; i++) Storage.SaveRatings(new Dictionary<string, int> { ["12345678"] = 3 });
        File.WriteAllText(path, "");
        Assert.Equal(3, Storage.LoadRatings()["12345678"]);
    });
}

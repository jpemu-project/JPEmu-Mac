// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;
using JPEmuRenamer.Emulation;
using JPEmuRenamer.Models;
using JPEmuRenamer.Services;

namespace JPEmuRenamer.Tests;

/// <summary>2027-01-01 の通しデバッグで見つかった不具合</summary>
public class DebugRoundTests
{
    private static string Read(string dir, string name) => Convert.ToHexString(File.ReadAllBytes(Path.Combine(dir, name)));
    private static string Hex(int seed) => Convert.ToHexString(Roms.Data(seed));

    /// <summary>names[i] という名前のファイルの中身が、titles[i] のゲーム</summary>
    private static (SystemConfig sys, List<GameItem> items) Make(TempDir t, string[] names, string[] titles)
    {
        for (int i = 0; i < names.Length; i++) t.File(names[i] + ".nes", Roms.Data(i + 1));
        var sys = Roms.Sys(t.Path);
        return (sys, Roms.ScanAndMatch(sys, titles.Select((x, i) => Roms.Dat(x, Roms.Data(i + 1))).ToList()));
    }

    [Theory]
    [InlineData("Shared")]
    [InlineData("PerSystem")]
    [InlineData("PerGame")]
    public void Two_swapped_names_are_fixed_and_undone_with_their_saves(string mode)
    {
        using var t = new TempDir();
        using var s = new TempDir();
        var (sys, items) = Make(t, ["A", "B"], ["B", "A"]);
        Assert.All(items, i => Assert.Equal(MatchStatus.NameDiff, i.Status));
        var app = new AppSettings();
        app.Play.SaveDir = s.Path;
        app.Play.StateDir = s.Path;
        app.Play.FolderMode = mode;
        string Save(string game, string ext) => Path.Combine(SaveFolders.Resolve(PlaySettings.Resolve(app.Play), sys.Name, game + ".nes").SaveDir, game + ext);
        foreach (var (g, v) in new[] { ("A", (byte)1), ("B", (byte)2) })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Save(g, ""))!);
            File.WriteAllBytes(Save(g, ".srm"), [v]);
            File.WriteAllBytes(Save(g, ".state1"), [v]);
        }
        void Check(string game, byte v)
        {
            Assert.Equal(new[] { v }, File.ReadAllBytes(Save(game, ".srm")));
            Assert.Equal(new[] { v }, File.ReadAllBytes(Save(game, ".state1")));
        }

        var r = Renamer.Execute(items, sys, false, new SaveCarrier(app, sys));

        Assert.Empty(r.Errors);
        Assert.Equal(0, r.Skipped);
        Assert.Equal(2, r.Run.FileCount);
        Assert.Equal(Hex(1), Read(t.Path, "B.nes"));
        Assert.Equal(Hex(2), Read(t.Path, "A.nes"));
        Assert.Equal(2, Directory.GetFiles(t.Path).Length);
        Check("B", 1);
        Check("A", 2);

        var errors = new List<string>();
        Assert.Equal(2, Renamer.Undo(r.Run, errors, new SaveCarrier(app, sys)));
        Assert.Empty(errors);
        Assert.Empty(r.Run.Records);
        Assert.Equal(Hex(1), Read(t.Path, "A.nes"));
        Assert.Equal(Hex(2), Read(t.Path, "B.nes"));
        Check("A", 1);
        Check("B", 2);
        Assert.Equal(4, Directory.GetFiles(s.Path, "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public void Chains_loops_and_separate_files_are_all_renamed_in_one_go()
    {
        using var t = new TempDir();
        // A→B→C→D（D は空いている）、輪が2つ（P→Q→R→P と X⇔Y）、ふつうの1本
        string[] names = ["A", "B", "C", "P", "Q", "R", "X", "Y", "old"], titles = ["B", "C", "D", "Q", "R", "P", "Y", "X", "New"];
        var (sys, items) = Make(t, names, titles);

        var r = Renamer.Execute(items, sys, false);

        Assert.Empty(r.Errors);
        Assert.Equal(names.Length, r.Run.FileCount);
        for (int i = 0; i < names.Length; i++) Assert.Equal(Hex(i + 1), Read(t.Path, titles[i] + ".nes"));
        Assert.Equal(names.Length, Directory.GetFiles(t.Path).Length);
        Assert.Equal(names.Length, Renamer.Undo(r.Run, new()));
        for (int i = 0; i < names.Length; i++) Assert.Equal(Hex(i + 1), Read(t.Path, names[i] + ".nes"));
    }

    [Fact]
    public void Name_held_by_a_file_that_stays_is_still_a_duplicate()
    {
        using var t = new TempDir();
        t.File("C.nes", Roms.Data(50));    // DAT に無い
        var (_, items) = Make(t, ["A", "B"], ["B", "C"]);
        Assert.All(items.Where(i => i.Dat != null), i => Assert.Equal(MatchStatus.Duplicate, i.Status));
    }

    [Theory]
    [InlineData("A")]
    [InlineData("B")]
    [InlineData("C")]
    public void Locked_file_in_a_loop_leaves_every_name_as_it_was(string locked)
    {
        using var t = new TempDir();
        var (sys, items) = Make(t, ["A", "B", "C"], ["B", "C", "A"]);
        Renamer.Result r;
        using (File.Open(Path.Combine(t.Path, locked + ".nes"), FileMode.Open, FileAccess.Read, FileShare.None))
            r = Renamer.Execute(items, sys, false);

        Assert.Equal(0, r.Run.FileCount);
        Assert.Empty(r.Run.Records);
        Assert.NotEmpty(r.Errors);
        Assert.Equal(3, r.Skipped);
        Assert.Equal(3, Directory.GetFiles(t.Path).Length);
        Assert.Equal(Hex(1), Read(t.Path, "A.nes"));
        Assert.Equal(Hex(2), Read(t.Path, "B.nes"));
        Assert.Equal(Hex(3), Read(t.Path, "C.nes"));
    }

    [Fact]
    public void Unchecked_half_of_a_swap_changes_nothing()
    {
        using var t = new TempDir();
        var (sys, items) = Make(t, ["A", "B"], ["B", "A"]);
        items[0].IsChecked = false;
        var r = Renamer.Execute(items, sys, false);
        Assert.Empty(r.Run.Records);
        Assert.Single(r.Errors);
        Assert.Equal(Hex(1), Read(t.Path, "A.nes"));
        Assert.Equal(Hex(2), Read(t.Path, "B.nes"));
    }

    [Fact]
    public void Zip_entries_are_renamed_too_when_swapping()
    {
        using var t = new TempDir();
        t.Zip("A.zip", "A.nes", Roms.Data(1));
        t.Zip("B.zip", "B.nes", Roms.Data(2));
        var sys = Roms.Sys(t.Path);
        var items = Roms.ScanAndMatch(sys, [Roms.Dat("B", Roms.Data(1)), Roms.Dat("A", Roms.Data(2))]);
        var r = Renamer.Execute(items, sys, true);
        Assert.Empty(r.Errors);
        string Inner(string n) { using var z = ZipFile.OpenRead(Path.Combine(t.Path, n)); return z.Entries.Single().Name; }
        Assert.Equal("A.nes", Inner("A.zip"));
        Assert.Equal("B.nes", Inner("B.zip"));
        Assert.Equal(2, Renamer.Undo(r.Run, new()));
        Assert.Equal("A.nes", Inner("A.zip"));
        Assert.Equal(Roms.Crc(Roms.Data(1)), Roms.ScanAndMatch(sys, [Roms.Dat("Z", Roms.Data(1))]).Single(i => i.Title == "Z").Rom!.Crc);
    }

    [Fact]
    public void Many_names_shifted_by_one_finish_quickly()
    {
        using var t = new TempDir();
        const int n = 1500;
        for (int i = 0; i < n; i++) t.File($"G{i:0000}.nes", BitConverter.GetBytes(i));
        var sys = Roms.Sys(t.Path);
        var items = Roms.ScanAndMatch(sys, Enumerable.Range(0, n).Select(i => Roms.Dat($"G{(i + 1) % n:0000}", BitConverter.GetBytes(i))).ToList());
        var r = Renamer.Execute(items, sys, false);
        Assert.Empty(r.Errors);
        Assert.Equal(n, r.Run.FileCount);
        for (int i = 0; i < n; i++) Assert.Equal(i, BitConverter.ToInt32(File.ReadAllBytes(Path.Combine(t.Path, $"G{(i + 1) % n:0000}.nes"))));
    }

    [Fact]
    public void Scan_cache_does_not_keep_the_old_crc_after_a_swap()
    {
        using var t = new TempDir();
        var time = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        foreach (var (n, seed) in new[] { ("A", 1), ("B", 2) }) File.SetLastWriteTimeUtc(t.File(n + ".nes", Roms.Data(seed)), time);
        var sys = Roms.Sys(t.Path);
        sys.Id = "swap-cache-test";
        List<RomFile> Scan()
        {
            var cache = Storage.LoadCache(sys.Id);
            var roms = RomScanner.Scan(sys, false, cache, null, default);
            Storage.SaveCache(sys.Id, roms);
            return roms;
        }
        try
        {
            var r = Renamer.Execute(Matcher.Match([Roms.Dat("B", Roms.Data(1)), Roms.Dat("A", Roms.Data(2))], Scan(), sys), sys, false);
            Storage.ForgetCache(sys.Id, r.Run.Records.SelectMany(x => new[] { x.From, x.To }));
            Assert.Equal(Roms.Crc(Roms.Data(2)), Scan().Single(x => Path.GetFileName(x.Path) == "A.nes").Crc);
        }
        finally { Storage.DeleteCache(sys.Id); }
    }

    [Fact]
    public void Damaged_zip_is_not_extracted_and_stays()
    {
        using var t = new TempDir();
        var data = Roms.Data(1);
        var zip = Path.Combine(t.Path, "a.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var s = z.CreateEntry("a.nes", CompressionLevel.NoCompression).Open()) s.Write(data);
        var bytes = File.ReadAllBytes(zip);
        bytes[bytes.AsSpan().IndexOf(data.AsSpan(0, 16)) + 100] ^= 0xFF;
        File.WriteAllBytes(zip, bytes);

        string? made = null;
        try { made = RomArchiver.Extract(zip); } catch (InvalidDataException) { }

        Assert.Null(made);
        Assert.Equal(new[] { zip }, Directory.GetFiles(t.Path));
    }

    [Fact]
    public void Compressing_a_rom_in_use_leaves_no_temporary_file()
    {
        using var t = new TempDir();
        var rom = t.File("a.nes", Roms.Data(1));
        using (File.Open(rom, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => RomArchiver.Compress(rom));
        Assert.Equal(new[] { rom }, Directory.GetFiles(t.Path));
    }

    [Fact]
    public void Two_windows_share_the_settings_of_one_game()
    {
        const string key = "SHARE001";
        try
        {
            var app = new AppSettings();
            PlayContext Open() => new(app, Roms.Sys("x"), key, "t", () => { });
            var play = Open();
            var main = Open();
            play.Layer("Game").Volume = 30;
            play.Save();
            main.Layer("Game").StateSlots = 5;
            main.Save();
            var saved = Storage.LoadGame(key);
            Assert.Equal(30, saved.Play.Volume);
            Assert.Equal(5, saved.Play.StateSlots);

            // ファイルのほうが変わっていたら、次に開いたときに合わせる
            saved.Play.Volume = 80;
            Storage.SaveGame(key, saved);
            Assert.Equal(80, Open().Layer("Game").Volume);
            Assert.Equal(80, play.Layer("Game").Volume);
            GC.KeepAlive(main);
        }
        finally { Storage.SaveGame(key, new GameOverrides()); }
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("これは買い物のメモです。牛乳(2本)とパン。", false)]
    [InlineData("\0\u0001\u0002PNG", false)]
    [InlineData("<html><body>hello</body></html>", false)]
    [InlineData("<?xml version=\"1.0\"?><datafile><header><name>x</name></header></datafile>", true)]
    [InlineData("<dat><configuration/><games></games></dat>", true)]
    [InlineData("clrmamepro (\n name \"x\"\n)", true)]
    [InlineData("game ( name \"x\" rom ( name \"x.nes\" crc 12345678 ) )", true)]
    public void A_file_that_is_not_a_dat_is_reported(string text, bool isDat)
    {
        using var t = new TempDir();
        var p = t.File("a.dat", System.Text.Encoding.UTF8.GetBytes(text));
        if (isDat) DatParser.Parse(p);
        else Assert.Equal(Loc.T("DatNotDat"), Assert.Throws<InvalidDataException>(() => DatParser.Parse(p)).Message);
    }

    [Theory]
    [InlineData(760, 480, 1.0)]
    [InlineData(1000, 700, 1.0)]
    [InlineData(1366, 768, 1.5)]
    [InlineData(1280, 760, 1.5)]
    [InlineData(1920, 1040, 2.0)]
    [InlineData(2560, 1400, 1.0)]
    public void Main_window_columns_always_fit(double width, double height, double wanted)
    {
        double scale = Views.MainWindow.EffectiveScale(wanted, width, height, 800), body = width / scale;
        Assert.InRange(scale, 0.5, wanted);
        foreach (var detail in new[] { 360, 456 })
        {
            var (sys, det) = Views.MainWindow.ColumnWidths(body, detail);
            Assert.True(sys >= 200 && det >= 280 && sys + 360 + det <= body + 0.01, $"{sys}+{det} / {body}");
        }
        if (width == 2560) Assert.Equal((330, 456), Views.MainWindow.ColumnWidths(body, 456));
    }

    [Theory]
    [InlineData(1900, 330, 456)]
    [InlineData(1280, 290, 456)]   // 今までの既定の幅では変わらない
    [InlineData(1080, 250, 390)]
    [InlineData(960, 200, 320)]
    [InlineData(880, 200, 320)]
    public void Column_widths_are_the_same_as_on_Windows(double body, double system, double detail) =>
        Assert.Equal((system, detail), Views.MainWindow.ColumnWidths(body, 456));

    [Fact]
    public void Narrow_rename_table_hides_columns_and_brings_them_back()
    {
        var c = new Ui.ListColumns { RCrc = new(120) };
        c.RenameExtras = Ui.ListColumns.ExtrasFor(300);
        Assert.Equal((false, true, false), (c.ShowRCrc, c.ShowRSize, c.ShowRFormat));
        Assert.Equal((0, 0), (c.RCrc.Value, c.RCrcMin));
        c.RCrc = new(0);   // 隠れている間に画面から戻ってくる 0 は、覚えない
        c.RenameExtras = Ui.ListColumns.ExtrasFor(500);
        Assert.Equal(120, c.RCrc.Value);
    }

    [Theory]
    [InlineData("B.nes")]
    [InlineData("C.nes")]
    [InlineData("B.srm")]
    [InlineData("C.srm")]
    public void Three_way_loop_is_all_fixed_or_all_left_as_it_was_even_if_a_save_is_locked(string locked)
    {
        using var t = new TempDir();
        byte[] a = Roms.Data(1), b = Roms.Data(2), c = Roms.Data(3);
        var before = new Dictionary<string, byte[]> { ["A.nes"] = b, ["B.nes"] = c, ["C.nes"] = a, ["A.srm"] = new byte[] { 2 }, ["B.srm"] = new byte[] { 3 }, ["C.srm"] = new byte[] { 1 } };
        foreach (var (n, d) in before) t.File(n, d);
        var sys = Roms.Sys(t.Path);
        var app = new AppSettings();
        app.Play.SaveNextToRom = true;
        var dat = new List<DatEntry> { Roms.Dat("A", a), Roms.Dat("B", b), Roms.Dat("C", c) };
        var items = Roms.ScanAndMatch(sys, dat);

        using (File.Open(Path.Combine(t.Path, locked), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var r = Renamer.Execute(items, sys, false, new SaveCarrier(app, sys));
            Assert.NotEmpty(r.Errors);
            Assert.Equal(3, r.Skipped);
            Assert.Empty(r.Run.Records);
        }
        Assert.Equal(before.Keys.Order(), Directory.GetFiles(t.Path).Select(f => Path.GetFileName(f)).Order());
        foreach (var (n, d) in before) Assert.Equal(d, File.ReadAllBytes(Path.Combine(t.Path, n)));

        var ok = Renamer.Execute(Roms.ScanAndMatch(sys, dat), sys, false, new SaveCarrier(app, sys));
        Assert.Empty(ok.Errors);
        Assert.Equal(3, ok.Run.FileCount);
        foreach (var (n, d, s) in new[] { ("A", a, 1), ("B", b, 2), ("C", c, 3) })
        {
            Assert.Equal(d, File.ReadAllBytes(Path.Combine(t.Path, n + ".nes")));
            Assert.Equal(new[] { (byte)s }, File.ReadAllBytes(Path.Combine(t.Path, n + ".srm")));
        }
    }

    [Fact]
    public void Switch_buttons_share_the_width_evenly_or_by_text_length()
    {
        Assert.Equal(new double[] { 100, 100, 100 }, Ui.FitRow.Split(300, [98, 40, 60]));
        Assert.Equal(new double[] { 150, 100, 50 }, Ui.FitRow.Split(300, [120, 80, 40]));
        Assert.Equal(new double[] { 180, 60, 60 }, Ui.FitRow.Split(300, [360, 120, 120]));
    }

    [Theory]
    [InlineData(0, 84, 150, 150)]     // まだ幅が分からない
    [InlineData(700, 84, 150, 150)]   // 広ければ、いちばん長い言葉の幅
    [InlineData(350, 84, 150, 104)]   // 題名に 92 残す
    [InlineData(300, 84, 150, 88)]    // 88 より狭くはしない
    [InlineData(300, 84, 88, 88)]
    public void Status_column_narrows_to_leave_room_for_the_title(double list, double rating, double wanted, double width) =>
        Assert.Equal(width, ViewModels.MainViewModel.StatusWidthFor(list, rating, wanted));

    [Theory]
    [InlineData(330, 900, 300)]   // 広い窓：機種の欄の真ん中（20 + 300 / 2 = 18 + (330 - 26) / 2）
    [InlineData(250, 470, 220)]
    [InlineData(250, 440, 200)]   // 少しせまい：検索欄の 240 を残して左へ
    [InlineData(250, 100, 181)]   // とてもせまい：ロゴの幅まで
    public void Logo_is_centred_over_the_system_pane_and_moves_left_when_narrow(double column, double room, double expected) =>
        Assert.Equal(expected, Views.MainWindow.LogoBoxWidth(column, 177, room));
}

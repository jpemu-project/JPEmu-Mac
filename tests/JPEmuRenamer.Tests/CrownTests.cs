// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Concurrent;
using JPEmuRenamer.Models;
using JPEmuRenamer.Services;
using JPEmuRenamer.ViewModels;

namespace JPEmuRenamer.Tests;

/// <summary>左の一覧の王冠：未所有も未リネームも0本の機種にだけ付く</summary>
public class CrownTests
{
    private static SystemItem Item(SystemConfig sys, List<DatEntry> dat)
    {
        var item = new SystemItem(sys);
        item.SetCounts(Roms.ScanAndMatch(sys, dat));
        return item;
    }

    [Fact]
    public void A_file_waiting_to_be_renamed_takes_the_crown_away()
    {
        using var t = new TempDir();
        t.File("Mario.nes", Roms.Data(1));
        var old = t.File("old name.nes", Roms.Data(2));
        var dat = new List<DatEntry> { Roms.Dat("Mario", Roms.Data(1)), Roms.Dat("Zelda", Roms.Data(2)) };

        var item = Item(Roms.Sys(t.Path), dat);
        Assert.Equal((2, 0, 1), (item.OwnedCount, item.MissingCount, item.RenameCount));
        Assert.False(item.IsComplete);

        File.Move(old, Path.Combine(t.Path, "Zelda.nes"));
        Assert.True(Item(Roms.Sys(t.Path), dat).IsComplete);
    }

    [Fact]
    public void Files_that_cannot_be_renamed_do_not_take_the_crown_away()
    {
        using var t = new TempDir();
        t.File("Mario.nes", Roms.Data(1));
        t.File("Mario copy.nes", Roms.Data(1)); // 重複
        t.File("unknown.nes", Roms.Data(9));    // DATに無い
        Assert.True(Item(Roms.Sys(t.Path), new() { Roms.Dat("Mario", Roms.Data(1)) }).IsComplete);

        // ファイル名を変えない機種（アーケード。ファイル名とDATのセット名で照合する）
        var sys = Roms.Sys(t.Path);
        sys.DisplayRenameOnly = true;
        DatEntry Set(string set, string title) => new() { SetName = set, Title = title };
        Assert.True(Item(sys, new() { Set("Mario", "Another Title"), Set("unknown", "Other") }).IsComplete);
    }

    [Fact]
    public void The_crown_is_never_shown_while_the_counts_are_being_set()
    {
        using var t = new TempDir();
        t.File("old name.nes", Roms.Data(2));
        var item = new SystemItem(Roms.Sys(t.Path));
        bool shown = false;
        item.PropertyChanged += (_, _) => shown |= item.IsComplete;
        item.SetCounts(Roms.ScanAndMatch(item.Config, new() { Roms.Dat("Zelda", Roms.Data(2)) }));
        Assert.False(shown);
    }

    [Fact]
    public void Rename_and_undo_update_the_crown_even_when_another_system_is_open() => OnUiThread(async () =>
    {
        using var t = new TempDir();
        SystemConfig Sys(string id, string file, string title, int seed)
        {
            t.File($"{id}/{file}", Roms.Data(seed));
            var dat = t.File($"{id}.dat", System.Text.Encoding.UTF8.GetBytes(
                $"<?xml version=\"1.0\"?><datafile><game name=\"{title}\"><rom name=\"{title}.nes\" size=\"256\" crc=\"{Roms.Crc(Roms.Data(seed)):X8}\"/></game></datafile>"));
            return new() { Id = id, Name = id, Extensions = new() { ".nes" }, RomFolders = new() { Path.Combine(t.Path, id) }, DatPath = dat };
        }
        var historyBefore = Storage.LoadHistory();
        var settings = new AppSettings { Systems = new() { Sys("crown-a", "old.nes", "Zelda", 2), Sys("crown-b", "Mario.nes", "Mario", 1) }, LastSystemId = "crown-a", BiosDir = Path.Combine(t.Path, "bios") };
        try
        {
            var vm = new MainViewModel(settings) { Confirm = _ => true, Info = _ => { } };
            var (a, b) = (vm.Systems[0], vm.Systems[1]);
            vm.Start();
            await Until(() => a.Counted && b.Counted && !vm.IsBusy);
            Assert.False(a.IsComplete);
            Assert.True(b.IsComplete);

            await vm.RunRenameCommand.ExecuteAsync(null);
            Assert.True(File.Exists(Path.Combine(t.Path, "crown-a", "Zelda.nes")));
            Assert.True(a.IsComplete);

            // 別の機種を開いたまま、元に戻す
            vm.SelectedSystem = b;
            await Until(() => !vm.IsBusy);
            await vm.UndoCommand.ExecuteAsync(null);
            Assert.True(File.Exists(Path.Combine(t.Path, "crown-a", "old.nes")));
            Assert.True(a.Counted);
            Assert.False(a.IsComplete);
            Assert.True(b.IsComplete);
        }
        finally { Storage.SaveHistory(historyBefore); }
    });

    /// <summary>DATを登録していない機種では、所有数を出さない。登録したら出て、外したら消える</summary>
    [Fact]
    public void Counts_are_shown_only_while_a_dat_is_registered() => OnUiThread(async () =>
    {
        using var t = new TempDir();
        SystemConfig Sys(string id)
        {
            t.File($"{id}/Mario.nes", Roms.Data(1));
            return new() { Id = id, Name = id, Extensions = new() { ".nes" }, RomFolders = new() { Path.Combine(t.Path, id) } };
        }
        var dat = t.File("x.dat", System.Text.Encoding.UTF8.GetBytes(
            $"<?xml version=\"1.0\"?><datafile><game name=\"Mario\"><rom name=\"Mario.nes\" size=\"256\" crc=\"{Roms.Crc(Roms.Data(1)):X8}\"/></game></datafile>"));
        var c = Sys("nodat-c");
        c.DatPath = dat;
        var settings = new AppSettings { Systems = new() { Sys("nodat-a"), Sys("nodat-b"), c }, LastSystemId = "nodat-a", BiosDir = Path.Combine(t.Path, "bios") };
        var vm = new MainViewModel(settings) { Confirm = _ => true, Info = _ => { } };
        var (open, back, withDat) = (vm.Systems[0], vm.Systems[1], vm.Systems[2]);
        var shown = new List<string>();
        open.PropertyChanged += (_, _) => shown.Add(open.CountText);
        vm.Start();
        await Until(() => open.Counted && back.Counted && withDat.Counted && !vm.IsBusy);

        // 開いている機種も、裏で数えた機種も、DATが無ければ出さない。ROMは一覧に出る
        Assert.Equal(("", ""), (open.CountText, back.CountText));
        Assert.Equal(Loc.T("Ready"), vm.StatusText);
        Assert.Equal(Loc.F("OwnedMissing", 1, 0), withDat.CountText);
        Assert.False(open.IsComplete);
        Assert.Single(vm.ItemsView.Cast<GameItem>());

        async Task Edit(Action<SystemConfig> change)
        {
            vm.EditSystemDialog = cfg => { change(cfg); return (cfg, false); };
            await vm.EditSystemCommand.ExecuteAsync(null);
            await Until(() => !vm.IsBusy);
        }
        await Edit(cfg => cfg.DatPath = dat);
        Assert.Equal(Loc.F("OwnedMissing", 1, 0), open.CountText);
        Assert.Equal(Loc.F("Loaded", "nodat-a", 1, 0, 0), vm.StatusText);
        Assert.True(open.IsComplete);
        Assert.DoesNotContain(Loc.F("OwnedMissing", 0, 0), shown); // 登録した直後に、前の0本を出さない

        await Edit(cfg => cfg.DatPath = "");
        Assert.Equal("", open.CountText);
        Assert.False(open.IsComplete);

        // DATとROMフォルダをいっぺんに外しても、前の本数と王冠を残さない
        await Edit(cfg => cfg.DatPath = dat);
        Assert.True(open.IsComplete);
        await Edit(cfg => { cfg.DatPath = ""; cfg.RomFolders.Clear(); });
        Assert.Equal("", open.CountText);
        Assert.False(open.IsComplete);
    });

    /// <summary>「表示」：メーカーは、選ぶまでは一覧の幅で決め、選んだあとはそのとおりにする。隠した列の幅は 0</summary>
    [Fact]
    public void List_columns_can_be_turned_off() => OnUiThread(() =>
    {
        var settings = new AppSettings();
        var vm = new MainViewModel(settings) { ListWidth = 500 };
        Assert.False(vm.ShowPublisherColumn);
        vm.ListWidth = 900;
        Assert.True(vm.ShowPublisherColumn && vm.ShowRatingColumn && vm.ShowStatusColumn);

        vm.ShowPublisherColumn = vm.ShowRatingColumn = vm.ShowStatusColumn = false;
        Assert.Equal((0, 0, 0), (Ui.ListColumns.Instance.Publisher.Value, vm.RatingColumnWidth, vm.ListStatusColumnWidth));
        Assert.True(vm.StatusColumnWidth >= 88); // 「リネーム」の表の幅は変えない
        Assert.Equal((false, false, false), (settings.ShowPublisher, settings.ShowRating, settings.ShowStatus));

        vm.ShowPublisherColumn = true;
        vm.ListWidth = 500;
        Assert.True(vm.ShowPublisherColumn); // 自分で出したら、狭くても出す
        vm.ShowRatingColumn = vm.ShowStatusColumn = true;
        // 言語を替えると状態の列の幅が変わるので、メーカーの列も計算し直す
        var told = new List<string?>();
        vm.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        var lang = Services.Loc.Instance.Language;
        Services.Loc.Instance.Language = lang == "de" ? "en" : "de";
        Services.Loc.Instance.Language = lang;
        Assert.Contains(nameof(vm.ShowPublisherColumn), told);
        Assert.Equal(96, Ui.ListColumns.Instance.PublisherMin);
        vm.ListWidth = 310;
        Assert.False(vm.ShowPublisherColumn); // タイトルが読めなくなるほど狭ければ出さない
        vm.ListWidth = 900;
        Assert.True(vm.ShowPublisherColumn);
        return Task.CompletedTask;
    });

    /// <summary>入りきらない文字だけ縮める。下限より小さくはしない</summary>
    [Fact]
    public void Text_shrinks_only_when_it_does_not_fit() => OnUiThread(() =>
    {
        (double width, double scale) Fit(double need, double room)
        {
            var child = new Avalonia.Controls.Border { Width = need, Height = 20 };
            var box = new Ui.ShrinkToFit { Child = child };
            box.Measure(new Avalonia.Size(room, 100));
            box.Arrange(new Avalonia.Rect(0, 0, room, 100));
            return (box.DesiredSize.Width, child.RenderTransform?.Value.M11 ?? 1);
        }
        Assert.Equal((80, 1), Fit(80, 100));
        var (w, k) = Fit(123, 100);
        Assert.Equal(0.8, k, 6);
        Assert.InRange(w, 90, 100);
        Assert.Equal((100, 0.7), Fit(400, 100));

        // 中身の幅があとから変わっても（文字サイズや名前を替えたとき）、縮めるかを決め直す
        var text = new Avalonia.Controls.Border { Width = 100, Height = 20 };
        var shrink = new Ui.ShrinkToFit { Child = text };
        double Scale()
        {
            shrink.InvalidateMeasure();
            shrink.Measure(new Avalonia.Size(160, 100));
            shrink.Arrange(new Avalonia.Rect(0, 0, 160, 100));
            return text.RenderTransform?.Value.M11 ?? 1;
        }
        Assert.Equal(1, Scale());
        text.Width = 200;
        Assert.InRange(Scale(), 0.7, 0.99);
        text.Width = 100;
        Assert.Equal(1, Scale());
        return Task.CompletedTask;
    });

    /// <summary>機種の欄は、広い窓でだけ広げる</summary>
    [Theory]
    [InlineData(984, 250)]
    [InlineData(1270, 280)]
    [InlineData(1900, 330)]
    public void System_column_grows_with_the_window(double body, double width) => Assert.Equal(width, Views.MainWindow.SystemColumnWidth(body));

    /// <summary>本数は、どの言語でも「所有」と「未所有」の間で分ける</summary>
    [Fact]
    public void Count_text_splits_between_owned_and_missing()
    {
        var before = Services.Loc.Instance.Language;
        try
        {
            foreach (var (code, _) in Services.Loc.Languages)
            {
                Services.Loc.Instance.Language = code;
                var text = Services.Loc.F("OwnedMissing", 1234, 5);
                Assert.Equal(1, text.Count(c => c is '／' or '/'));
            }
        }
        finally { Services.Loc.Instance.Language = before; }
    }

    /// <summary>ヘルプに出す版の番号は、どの言語でも csproj の Version と同じになる</summary>
    [Fact]
    public void Help_shows_the_version()
    {
        Assert.Matches(@"^[1-9]\d*\.\d\.\d$", Views.HelpWindow.AppVersion);
        var before = Services.Loc.Instance.Language;
        try
        {
            foreach (var (code, _) in Services.Loc.Languages)
            {
                Services.Loc.Instance.Language = code;
                Assert.EndsWith(" " + Views.HelpWindow.AppVersion, Services.Loc.F("HelpVersion", Views.HelpWindow.AppVersion));
            }
        }
        finally { Services.Loc.Instance.Language = before; }
    }

    /// <summary>選べるフォントは、どれもファイルがそろっていて、名前も合っている（名前の間違いだと、黙って標準で表示されてしまう）</summary>
    [Fact]
    public void Bundled_fonts_can_be_loaded() => OnUiThread(() =>
    {
        foreach (var (key, family, _) in Ui.FontManager.Fonts.Skip(1))
        {
            // フォントごとにフォルダを分ける。ほかのフォントが混ざると、無い字がそれで補われてしまう（ベトナム語がロゴの筆記体になった）
            var files = Directory.GetFiles(Path.Combine(FontsFolder(), key), "*.ttf").Select(f => SkiaSharp.SKTypeface.FromFile(f)).ToList();
            Assert.True(files.Count > 0 && files.All(f => f.FamilyName == family), key);
            Assert.True(files.All(f => f.ContainsGlyphs("あ漢ア亜A1")), key);
        }
        Assert.Empty(Directory.GetFiles(FontsFolder(), "*.ttf"));
        // ほかのフォントに無い字を補うので、ヨーロッパの言語とベトナム語の字がそろっていること
        foreach (var file in Directory.GetFiles(Path.Combine(FontsFolder(), "MPlusRounded"), "*.ttf"))
            Assert.True(SkiaSharp.SKTypeface.FromFile(file).ContainsGlyphs("łąńćęśżźŻŁşğŞİđĐơưăũĩẽớềộấổ"), file);
        Assert.Equal(Ui.FontManager.Get("").ToString(), Ui.FontManager.Get("知らないキー").ToString());
        return Task.CompletedTask;
    });

    private static string FontsFolder()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !Directory.Exists(Path.Combine(dir, "src", "Assets", "Fonts"))) dir = Path.GetDirectoryName(dir);
        return Path.Combine(dir!, "src", "Assets", "Fonts");
    }

    private static async Task Until(Func<bool> done)
    {
        for (int i = 0; i < 500 && !done(); i++) await Task.Delay(20);
        Assert.True(done());
    }

    /// <summary>画面と同じように、1つのスレッドで順に動かす</summary>
    private static void OnUiThread(Func<Task> body)
    {
        Exception? error = null;
        var th = new Thread(() =>
        {
            var queue = new Queue();
            SynchronizationContext.SetSynchronizationContext(queue);
            Task task;
            try { task = body(); }
            catch (Exception ex) { task = Task.FromException(ex); } // ここで投げると、テスト全体が途中で止まり、残りが動かない
            task.ContinueWith(_ => queue.Finish(), TaskScheduler.Default);
            queue.Run();
            error = task.Exception?.InnerException;
        });
        th.Start();
        Assert.True(th.Join(60000));
        if (error != null) throw new Xunit.Sdk.XunitException(error.ToString());
    }

    private sealed class Queue : SynchronizationContext
    {
        private readonly BlockingCollection<(SendOrPostCallback call, object? state)> work = new();
        public override void Post(SendOrPostCallback d, object? state) { try { work.Add((d, state)); } catch (InvalidOperationException) { } }
        public void Finish() => work.CompleteAdding();
        public void Run() { foreach (var (call, state) in work.GetConsumingEnumerable()) call(state); }
    }
}

// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using JPEmuRenamer.ViewModels;
using JPEmuRenamer.Views;
#if DEVTOOLS
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JPEmuRenamer.Emulation;
using JPEmuRenamer.Services;
using JPEmuRenamer.Ui;
#endif

namespace JPEmuRenamer.Platform;

/// <summary>
/// 開発のときの動作確認。環境変数 JPEMU_DEV に書いた手順（; 区切り）を順に行い、画面を画像に保存する。
/// 配るもの（osx-arm64）には入れない
/// </summary>
internal static class DevTools
{
#if !DEVTOOLS
    public static bool Start(MainViewModel vm, MainWindow window) => false;
#else
    public static bool OffScreen { get; } = Environment.GetEnvironmentVariable("JPEMU_DEV") is { Length: > 0 };

    public static bool Start(MainViewModel vm, MainWindow window)
    {
        if (Environment.GetEnvironmentVariable("JPEMU_DEV") is not { Length: > 0 } script) return false;
        // 作業のじゃまにならないよう、画面の外に開く
        window.Position = new PixelPoint(-6000, 100);
        _ = Run(vm, window, script);
        return true;
    }

    private static readonly string Out = Environment.GetEnvironmentVariable("JPEMU_DEV_OUT") ?? ".";

    private static async Task Run(MainViewModel vm, MainWindow window, string script)
    {
        try
        {
            await Task.Delay(1500);
            foreach (var step in script.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var a = step.Split('=', 2);
                var arg = a.Length > 1 ? a[1] : "";
                AppLog.Write("dev: " + step);
                await Step(vm, window, a[0], arg);
            }
        }
        catch (Exception ex) { AppLog.Write("dev FAILED: " + ex); }
        foreach (var w in App.Windows.Where(w => w != window).ToList()) w.Close();
        await Task.Delay(300);
        window.Close();
    }

    private static async Task Step(MainViewModel vm, MainWindow window, string name, string arg)
    {
        var top = App.Windows.LastOrDefault(w => w.IsVisible) ?? window;
        switch (name)
        {
            case "wait": await Task.Delay(int.Parse(arg)); break;
            case "lang": Loc.Instance.Language = arg; await Task.Delay(250); break;
            case "theme": ThemeManager.Apply(arg); await Task.Delay(150); break;
            case "drag":
            {
                // マウスで押して動かして離す（drag=x1,y1,x2,y2。同じ場所なら、ただのクリック）
                var v = arg.Split(',').Select(int.Parse).ToArray();
                var h = top.TryGetPlatformHandle()!.Handle;
                void Send(uint m, int x, int y, int keys) => PostMessage(h, m, keys, y << 16 | x);
                Send(0x200, v[0], v[1], 0); Send(0x201, v[0], v[1], 1);
                await Task.Delay(100);
                for (int i = 1; i <= 20; i++) { Send(0x200, v[0] + (v[2] - v[0]) * i / 20, v[1] + (v[3] - v[1]) * i / 20, 1); await Task.Delay(30); }
                Send(0x202, v[2], v[3], 0);
                await Task.Delay(400);
                AppLog.Write($"機種の並び：{string.Join("／", vm.Systems.Select(x => x.Config.Name))}　選択={vm.SelectedSystem?.Config.Name}・{vm.SelectedItem?.Title}　列={vm.ShowPublisherColumn},{vm.ShowRatingColumn},{vm.ShowStatusColumn}");
                break;
            }
            case "columns": { var v = arg.Split(',').Select(x => x == "1").ToArray(); vm.ShowPublisherColumn = v[0]; vm.ShowRatingColumn = v[1]; vm.ShowStatusColumn = v[2]; await Task.Delay(300); break; }
            case "font": Ui.FontManager.Apply(arg); vm.Settings.UiFont = arg; await Task.Delay(200); break;
            case "scale": vm.UiScale = double.Parse(arg, System.Globalization.CultureInfo.InvariantCulture); await Task.Delay(300); break;
            case "menushot":
            {
                // ボタンを押して開いたメニューを写す（menushot=ColumnsButton:名前）。選択欄なら、開いた一覧を写す
                var v = arg.Split(':');
                var c = top.FindControl<Control>(v[0])!;
                Control? inside = null;
                using var watch = ContextMenu.IsOpenProperty.Changed.Subscribe(new Avalonia.Reactive.AnonymousObserver<AvaloniaPropertyChangedEventArgs<bool>>(e => { if (e.Sender is ContextMenu { IsOpen: true } m) inside = m; }));
                if (c is ComboBox combo) { combo.IsDropDownOpen = true; await Task.Delay(400); inside = combo.ContainerFromIndex(0); }
                else { c.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); await Task.Delay(400); }
                if (TopLevel.GetTopLevel(inside) is { } host) Shot(host, v[1]);
                if (c is ComboBox open) open.IsDropDownOpen = false; else (inside as ContextMenu)?.Close();
                await Task.Delay(200);
                break;
            }
            case "size": { var v = arg.Split('x'); top.Width = double.Parse(v[0]); top.Height = double.Parse(v[1]); await Task.Delay(300); break; }
            case "manage": vm.IsManageMode = arg != "0"; await Task.Delay(400); break;
            case "system": vm.SelectedSystem = vm.Systems[int.Parse(arg)]; await Task.Delay(1500); break;
            case "select": vm.SelectedItem = vm.ItemsView.FirstOrDefault(i => i.Rom != null && (arg == "" || i.Title.Contains(arg))) ?? vm.ItemsView.First(); await Task.Delay(300); break;
            case "search": { var sw = System.Diagnostics.Stopwatch.StartNew(); vm.SearchText = arg; sw.Stop(); AppLog.Write($"検索「{arg}」 {vm.ItemsView.Count()}件 {sw.Elapsed.TotalMilliseconds:0}ms {string.Join(" / ", vm.ItemsView.Take(3).Select(i => i.Title))}"); await Task.Delay(300); break; }
            case "launch": Dispatcher.UIThread.Post(() => vm.LaunchCommand.Execute(null)); await Task.Delay(2500); break;
            case "shot": Shot(top, arg); break;
            case "mainshot": Shot(window, arg); break;
            case "close": top.Close(); await Task.Delay(500); break;
            case "clip": Clip(top, arg); break;
            case "open":
                Dispatcher.UIThread.Post(() => Open(vm, window, arg));
                await Task.Delay(900);
                break;
            case "key":
            {
                foreach (var k in arg.Split(','))
                {
                    var key = Enum.Parse<Avalonia.Input.Key>(k);
                    top.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = key, Source = top });
                    await Task.Delay(80);
                    top.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyUpEvent, Key = key, Source = top });
                    await Task.Delay(120);
                }
                break;
            }
            case "tab":
                foreach (var t in top.GetVisualDescendants().OfType<TabControl>().Take(1)) t.SelectedIndex = int.Parse(arg);
                await Task.Delay(400);
                break;
            case "cheatadd":
            {
                if (top is not CheatWindow) throw new InvalidOperationException("cheat window");
                top.FindControl<TextBox>("CodeBox")!.Text = arg.Replace("|", "\n");
                await Task.Delay(300);
                var add = top.FindControl<Button>("AddButton")!;
                Dispatcher.UIThread.Post(() => add.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)));
                await Task.Delay(900);
                break;
            }
            case "call":
            {
                // 遊ぶ画面の処理を直接呼ぶ（call=OnHotkey:Menu など）
                var play = App.Windows.OfType<PlayWindow>().Last();
                var c = arg.Split(':', 2);
                var m = typeof(PlayWindow).GetMethod(c[0], System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                Dispatcher.UIThread.Post(() => m.Invoke(play, c.Length > 1 ? new object[] { c[1] } : null));
                await Task.Delay(900);
                break;
            }
            case "text": { var t = arg.Split(':', 2); top.FindControl<TextBox>(t[0])!.Text = t[1]; await Task.Delay(400); break; }
            case "topcall":
            {
                // いちばん前の画面の処理を呼ぶ（topcall=OnOk、topcall=SetHotkey:Pause:88 など）
                var c = arg.Split(':');
                var m = top.GetType().GetMethod(c[0], System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                var args = c.Length == 3 ? new object?[] { c[1], true, Models.InputBinding.Key(int.Parse(c[2])) } : new object?[m.GetParameters().Length];
                Dispatcher.UIThread.Post(() => m.Invoke(top, args));
                await Task.Delay(900);
                break;
            }
            case "closeplay": Dispatcher.UIThread.Post(() => App.Windows.OfType<PlayWindow>().Last().Close()); await Task.Delay(1500); break;
            case "rename":
            {
                // 機種の編集で名前だけを変えて OK を押したのと同じ
                var edit = vm.EditSystemDialog;
                vm.EditSystemDialog = c => { c!.Name = arg; return (c, false); };
                await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)vm.EditSystemCommand).ExecuteAsync(null);
                vm.EditSystemDialog = edit;
                await Task.Delay(1500);
                break;
            }
            case "playstate":
            {
                var play = App.Windows.OfType<PlayWindow>().LastOrDefault();
                object? F(string f) => typeof(PlayWindow).GetField(f, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(play);
                AppLog.Write(arg + " " + (play == null ? "閉じている" : "メニュー=" + play.FindControl<Control>("MenuLayer")!.IsVisible + " 操作=" + ((DispatcherTimer)F("navTimer")!).IsEnabled + " 停止=" + ((Emulation.EmulatorSession)F("session")!).MenuPaused + " 窓=" + string.Join(",", App.Windows.Where(w => w.IsVisible).Select(w => w.GetType().Name))));
                break;
            }
            case "hold":
            case "unhold":
                // キーを押しっぱなしにする・離す（hold=Tab）
                top.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = name == "hold" ? Avalonia.Input.InputElement.KeyDownEvent : Avalonia.Input.InputElement.KeyUpEvent, Key = Enum.Parse<Avalonia.Input.Key>(arg), Source = top });
                await Task.Delay(200);
                break;
            case "speed":
            {
                // 2秒の間に進んだコマの数を、ふつうの速さの何倍かで記録する
                var play = App.Windows.OfType<PlayWindow>().Last();
                var ses = (Emulation.EmulatorSession)typeof(PlayWindow).GetField("session", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(play)!;
                object? S(string f) => typeof(Emulation.EmulatorSession).GetField(f, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(ses);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                long from = Convert.ToInt64(S("frameCount")), shown = Convert.ToInt64(S("frameSerial"));
                await Task.Delay(2000);
                double sec = sw.Elapsed.TotalSeconds;
                AppLog.Write($"{arg} 速さ={(Convert.ToInt64(S("frameCount")) - from) / sec / ses.Fps:0.00}倍 写したコマ={(Convert.ToInt64(S("frameSerial")) - shown) / sec:0}/秒 印={(play.FindControl<Control>("SpeedBorder")!.IsVisible ? play.FindControl<TextBlock>("SpeedText")!.Text : "なし")} 音の残り={((Emulation.AudioOutput?)S("audio"))?.BufferedMs:0}ms");
                break;
            }
            case "menu":
            {
                // 遊ぶ画面のメニューの項目を選んで決める（menu=Fast）
                var play = App.Windows.OfType<PlayWindow>().Last();
                var list = play.FindControl<ListBox>("MenuList")!;
                list.SelectedItem = list.Items.First(i => (string)i!.GetType().GetProperty("Key")!.GetValue(i)! == arg);
                Dispatcher.UIThread.Post(() => typeof(PlayWindow).GetMethod("ActivateMenuItem", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(play, null));
                await Task.Delay(400);
                AppLog.Write("メニュー：" + list.SelectedItem + " 選択=" + list.SelectedIndex);
                break;
            }
            case "tap":
            {
                // キーをごく短く、決まった間隔で押す（tap=F9:20 は20ミリ秒を9回）。押した回数だけ効くかを見る
                var t = arg.Split(':');
                for (int i = 0; i < 9; i++)
                {
                    foreach (var ev in new[] { Avalonia.Input.InputElement.KeyDownEvent, Avalonia.Input.InputElement.KeyUpEvent })
                    {
                        top.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = ev, Key = Enum.Parse<Avalonia.Input.Key>(t[0]), Source = top });
                        await Task.Delay(ev == Avalonia.Input.InputElement.KeyDownEvent ? int.Parse(t[1]) : 90);
                    }
                }
                var ses = (Emulation.EmulatorSession)typeof(PlayWindow).GetField("session", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(App.Windows.OfType<PlayWindow>().Last())!;
                AppLog.Write("tap " + arg + " スロット=" + ses.Slot);
                break;
            }
            case "state":
            {
                // 窓の状態を変える（state=Maximized）。空なら、いまの状態を記録するだけ
                var w = (Window)top;
                if (arg != "") { w.WindowState = Enum.Parse<WindowState>(arg); await Task.Delay(700); }
                AppLog.Write($"窓の状態={w.WindowState} {w.ClientSize}");
                break;
            }
            case "gameset":
            {
                // 遊ぶ画面とメイン画面の両方で、同じゲームの設定を変える（gameset=音量:スロットの数）。保存された中身を記録する
                var v = arg.Split(':').Select(int.Parse).ToArray();
                var play = App.Windows.OfType<PlayWindow>().Last();
                var inPlay = (PlayContext)typeof(PlayWindow).GetField("context", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(play)!;
                inPlay.Layer("Game").Volume = v[0];
                inPlay.Save();
                var inMain = new PlayContext(vm.Settings, vm.SelectedSystem!.Config, vm.SelectedItem!.Rom!.Crc.ToString("X8"), "", vm.Save);
                inMain.Layer("Game").StateSlots = v[1];
                inMain.Save();
                var saved = Storage.LoadGame(inMain.GameKey!).Play;
                AppLog.Write($"保存された設定：音量={saved.Volume} スロットの数={saved.StateSlots}");
                ((Emulation.EmulatorSession)typeof(PlayWindow).GetField("session", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(play)!).ApplySettings(inPlay.Resolve());
                await Task.Delay(500);
                break;
            }
            case "rows":
            {
                // リネームの表の行の列が、見出しとそろっているかを調べる
                var list = top.FindControl<ListBox>("RenameList")!;
                foreach (var g in list.GetVisualDescendants().OfType<ListBoxItem>().Select(i => i.GetVisualDescendants().OfType<Grid>().First()).Take(5))
                    AppLog.Write($"行 幅={g.Bounds.Width:0} 求めた幅={g.DesiredSize.Width:0} 列={string.Join(",", g.ColumnDefinitions.Select(c => c.ActualWidth.ToString("0")))}");
                break;
            }
            case "titles":
            {
                // プレイの一覧で、ゲーム名に残る幅と、「状態」の縮み方を、言語×フォントで測る（titles=900x600:1:0）
                var v = arg.Split(':');
                var wh = v[0].Split('x');
                vm.UiScale = double.Parse(v[1], System.Globalization.CultureInfo.InvariantCulture);
                top.Width = double.Parse(wh[0]); top.Height = double.Parse(wh[1]);
                double narrow = 9999, least = 1;
                int rows = 0, trimmed = 0, over = 0;
                string worst = "";
                foreach (var font in Ui.FontManager.Fonts.Select(f => f.key))
                {
                    Ui.FontManager.Apply(font);
                    foreach (var lang in Loc.Languages.Select(l => l.code).Where((_, n) => v.Length < 3 || n % 2 == int.Parse(v[2])))
                    {
                        Loc.Instance.Language = lang;
                        await Task.Delay(60);
                        top.UpdateLayout();
                        foreach (var g in top.FindControl<ListBox>("GameList")!.GetVisualDescendants().OfType<ListBoxItem>().Select(i => i.GetVisualDescendants().OfType<Grid>().First(x => x.ColumnDefinitions.Count == 5)).Take(12))
                        {
                            rows++;
                            double w = g.ColumnDefinitions[1].ActualWidth - 12; // 12 は、右のすき間
                            if (w < narrow) { narrow = w; worst = lang + " " + font; }
                            foreach (var box in g.GetVisualDescendants().OfType<Ui.ShrinkToFit>())
                            {
                                var t = (TextBlock)box.Child!;
                                double scale = (t.RenderTransform as Avalonia.Media.ScaleTransform)?.ScaleX ?? 1;
                                var free = new TextBlock { Text = t.Text, FontFamily = t.FontFamily, FontSize = t.FontSize, FontWeight = t.FontWeight };
                                free.Measure(Size.Infinity);
                                least = Math.Min(least, scale);
                                if (free.DesiredSize.Width > t.Bounds.Width + 0.6) { trimmed++; AppLog.Write($"省略 {lang} {font} {t.Text} {free.DesiredSize.Width * scale:0.0} > {t.Bounds.Width * scale:0.0} 倍率={scale:0.00}"); }
                                var badge = box.FindAncestorOfType<Ui.SkinBorder>()!;
                                double left = box.TranslatePoint(default, badge)!.Value.X;
                                if (left < 0 || left + t.Bounds.Width * scale > badge.Bounds.Width) { over++; AppLog.Write($"はみ出し {lang} {font} {t.Text}"); }
                            }
                        }
                    }
                }
                AppLog.Write($"題名 {arg}：{rows}行 題名の最小の幅={narrow:0}（{worst}） 状態の最小の倍率={least:0.00} 省略={trimmed} はみ出し={over}");
                break;
            }
            case "glyphs":
            {
                // 画面の文言とヘルプの字が、どのフォントで出るかを、言語×フォントで数える（glyphs=ソースの Lang フォルダ）
                var tables = (Dictionary<string, Dictionary<string, string>>)typeof(Loc).GetProperty("Tables", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
                foreach (var lang in Loc.Languages.Select(l => l.code))
                {
                    Loc.Instance.Language = lang;
                    var help = Path.Combine(arg, $"Help.{lang}.cs");
                    var chars = string.Concat(tables[lang].Values) + (File.Exists(help) ? string.Concat(File.ReadAllLines(help).Where(l => !l.TrimStart().StartsWith("//"))) : "");
                    var each = chars.EnumerateRunes().Where(r => !System.Text.Rune.IsWhiteSpace(r) && !System.Text.Rune.IsControl(r)).Distinct().ToList();
                    foreach (var (key, family, _) in Ui.FontManager.Fonts)
                        foreach (var weight in new[] { Avalonia.Media.FontWeight.Normal, Avalonia.Media.FontWeight.Bold })
                        {
                            var face = new Avalonia.Media.Typeface(Ui.FontManager.Get(key), weight: weight);
                            var used = new Dictionary<string, string>();
                            foreach (var r in each)
                                foreach (var run in new Avalonia.Media.TextFormatting.TextLayout(r.ToString(), face, 14, null).TextLines.SelectMany(l => l.TextRuns).OfType<Avalonia.Media.TextFormatting.ShapedTextRun>())
                                {
                                    var drawn = run.GlyphRun.GlyphTypeface.FamilyName;
                                    if (run.GlyphRun.GlyphInfos.Any(g => g.GlyphIndex == 0)) drawn = "なし";
                                    used[drawn] = used.GetValueOrDefault(drawn, "") + r;
                                }
                            AppLog.Write($"字体 {lang} [{key}] {weight}：" + string.Join(" / ", used.OrderByDescending(u => u.Value.Length).Select(u => $"{u.Key}={u.Value.EnumerateRunes().Count()}" + (u.Key != family ? "「" + string.Concat(u.Value.EnumerateRunes().Take(14)) + "」" : ""))));
                        }
                    await Task.Delay(1);
                }
                break;
            }
            case "helpbar":
            {
                // ヘルプの上の帯が、いちばん狭い窓でも並びきるかを、言語×フォントで測る（helpbar=フォント,フォント,…。空は標準）
                foreach (var font in arg.Split(','))
                {
                    Ui.FontManager.Apply(font); vm.Settings.UiFont = font;
                    var results = new List<string>();
                    foreach (var lang in Loc.Languages.Select(l => l.code))
                    {
                        Loc.Instance.Language = lang;
                        var help = new HelpWindow { ShowActivated = false };
                        help.Width = help.MinWidth; help.Height = 500;
                        help.Show(window);
                        await Task.Delay(120);
                        help.UpdateLayout();
                        double X(Control c, double x) => c.TranslatePoint(new Point(x, 0), help)!.Value.X;
                        var support = help.FindControl<Button>("SupportButton")!;
                        var version = help.FindControl<Button>("VersionLink")!;
                        var text = version.GetVisualDescendants().OfType<TextBlock>().First();
                        double gap = X(version, 0) - X(support, support.Bounds.Width);
                        bool bad = gap < 8 || text.TextLayout.TextLines.Count != 1 || !text.Text!.EndsWith(HelpWindow.AppVersion) || support.Bounds.Width + 0.5 < support.DesiredSize.Width - support.Margin.Left;
                        results.Add($"{lang}:{gap:0}{(bad ? "【窮屈】" : "")}");
                        help.Close();
                    }
                    AppLog.Write($"ヘルプの帯 {font}：" + string.Join(" / ", results));
                }
                break;
            }
            case "fits":
            {
                // 今の窓で、折り返さない文字の切れと、部品の右端のはみ出しを探す（fits=印）
                foreach (var t in top.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text) && t.TextWrapping == Avalonia.Media.TextWrapping.NoWrap))
                {
                    var probe = new TextBlock { Text = t.Text, FontFamily = t.FontFamily, FontSize = t.FontSize, FontWeight = t.FontWeight };
                    probe.Measure(Size.Infinity);
                    var cell = t.GetVisualAncestors().OfType<Control>().FirstOrDefault(c => c.GetVisualParent() is Grid);
                    double scale = t.TransformToVisual(top) is { } m ? m.M11 : 1, need = probe.DesiredSize.Width * scale, has = Math.Min(t.Bounds.Width * scale, cell?.Bounds.Width ?? 9999);
                    if (need > has + 1.5) AppLog.Write($"{arg} 切れ {need:0}>{has:0}「{t.Text}」");
                }
                foreach (var c in top.GetVisualDescendants().OfType<Control>().Where(c => c is ComboBox or Button && c.IsEffectivelyVisible && c.GetVisualParent() is Grid or StackPanel))
                {
                    var box = c.GetVisualAncestors().OfType<Control>().FirstOrDefault(x => x is ScrollViewer or Window);
                    if (box != null && c.TranslatePoint(new Point(c.Bounds.Width, 0), box) is { } r && r.X > box.Bounds.Width + 1) AppLog.Write($"{arg} はみ出し {c.GetType().Name} {r.X:0}>{box.Bounds.Width:0}");
                }
                break;
            }
            case "cut":
            {
                // 切り取りで文字が残らないかを、偽のクリップボードで試す（本物には触らない）。cut=遅れ(ms),遅れ,…
                var locator = typeof(AvaloniaLocator).GetProperty("CurrentMutable")!.GetValue(null)!;
                var type = typeof(Avalonia.Input.Platform.IClipboard);
                var fake = System.Reflection.DispatchProxy.Create<Avalonia.Input.Platform.IClipboard, FakeClipboard>();
                var bound = typeof(AvaloniaLocator).GetMethod("Bind")!.MakeGenericMethod(type).Invoke(locator, null)!;
                bound.GetType().GetMethod("ToConstant")!.MakeGenericMethod(type).Invoke(bound, [fake]);
                if (!ReferenceEquals(window.Clipboard, fake)) throw new InvalidOperationException("clipboard");
                var box = window.FindControl<TextBox>("SearchBox")!;
                var mac = (Avalonia.Input.Platform.PlatformHotkeyConfiguration)Activator.CreateInstance(typeof(Avalonia.Input.Platform.PlatformHotkeyConfiguration), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.OptionalParamBinding, null, [Avalonia.Input.KeyModifiers.Meta, Avalonia.Input.KeyModifiers.Shift, Avalonia.Input.KeyModifiers.Alt], null)!;
                AppLog.Write("切り取り Macのキー：" + string.Join(",", mac.Cut));
                foreach (var delay in arg.Split(',').Select(int.Parse))
                {
                    FakeClipboard.Delay = delay; FakeClipboard.Text = null;
                    box.Focus(); box.Text = "one two"; box.SelectionStart = 0; box.SelectionEnd = 4;
                    var g = Application.Current!.PlatformSettings!.HotkeyConfiguration.Cut[0];
                    box.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = g.Key, KeyModifiers = g.KeyModifiers, Source = box });
                    await Task.Delay(delay + 300);
                    var after = box.Text; box.Undo();
                    AppLog.Write($"切り取り 遅れ{delay}：残り「{after}」 写し「{FakeClipboard.Text}」 元に戻す「{box.Text}」" + (after == "two" && FakeClipboard.Text == "one " && box.Text == "one two" ? " よし" : "【だめ】"));
                }
                box.Text = "";
                break;
            }
            case "tvlogo":
            {
                // テレビの下の帯を、テーマごとに大きく描いて残す（tvlogo=倍率）
                int zoom = int.Parse(arg);
                foreach (var theme in new[] { "Light", "Dark", "Aqua", "Metal", "BitterChoco", "StrawberryChoco", "ChinaRed" })
                {
                    ThemeManager.Apply(theme); await Task.Delay(400); top.UpdateLayout();
                    foreach (var (part, file) in new[] { ("TvBox", "tv"), ("LogoBox", "logo") })
                    {
                        var c = window.FindControl<Control>(part)!;
                        using var image = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)c.Bounds.Width * zoom, (int)c.Bounds.Height * zoom), new Vector(96 * zoom, 96 * zoom));
                        image.Render(c);
                        System.IO.Directory.CreateDirectory(Out);
                        image.Save(System.IO.Path.Combine(Out, $"{file}-{theme}.png"));
                    }
                }
                break;
            }
            case "logo":
            {
                // ロゴが機種の欄の真ん中にあるか、上の段が窓に収まっているかを、窓の幅×言語で測る（logo=幅,幅,…:倍率）
                var v = arg.Split(':');
                vm.UiScale = double.Parse(v[1], System.Globalization.CultureInfo.InvariantCulture);
                foreach (var width in v[0].Split(',').Select(double.Parse))
                {
                    top.Width = width; top.Height = 768;
                    var results = new List<string>();
                    foreach (var lang in Loc.Languages.Select(l => l.code))
                    {
                        Loc.Instance.Language = lang;
                        await Task.Delay(120);
                        top.UpdateLayout();
                        double X(Control c, double x) => c.TranslatePoint(new Point(x, 0), top)!.Value.X;
                        var logo = top.FindControl<Grid>("Logo")!;
                        var header = top.FindControl<Grid>("HeaderGrid")!;
                        var card = top.FindControl<Grid>("Columns")!.Children.OfType<ContentControl>().First();
                        var last = header.Children.OfType<Button>().Last();
                        var search = top.FindControl<TextBox>("SearchBox")!;
                        double off = X(logo, logo.Bounds.Width / 2) - X(card, card.Bounds.Width / 2);
                        double plate = X(logo, -14), gap = X(header.Children[1], 0) - X(logo, logo.Bounds.Width + 14);
                        results.Add($"{lang}:ずれ{off:0.0} 検索{search.Bounds.Width:0}" + (X(last, last.Bounds.Width) > top.Bounds.Width || plate < 0 || gap < 0 ? "【はみ出し・重なり】" : ""));
                    }
                    AppLog.Write($"ロゴ {width:0}x{v[1]}：" + string.Join(" / ", results));
                }
                break;
            }
            case "segs":
            {
                // TV の下の4つの切り替えの文字が枠に入っているかを、言語×フォントで測る（segs=1000x700:1、半分だけなら segs=1000x700:1:0）
                var v = arg.Split(':');
                var wh = v[0].Split('x');
                vm.UiScale = double.Parse(v[1], System.Globalization.CultureInfo.InvariantCulture);
                top.Width = double.Parse(wh[0]); top.Height = double.Parse(wh[1]);
                int total = 0, cut = 0, small = 0;
                double least = 1;
                // 一度に1つだけ替える。まとめて替えると、別の理由で並べ直されて、言語だけ・フォントだけを替えたときの崩れを見逃す
                var langs = Loc.Languages.Select(l => l.code).Where((_, n) => v.Length < 3 || n % 2 == int.Parse(v[2])).ToList(); // 3つ目の数で、言語を半分ずつに分けられる
                var fonts = Ui.FontManager.Fonts.Select(f => f.key).ToList();
                var steps = new[] { "Preview", "Boxart", "Title", "Snap" }.SelectMany(shown => fonts.SelectMany(font => langs.Select(lang => (shown, font, lang)))) // 言語だけを替えていく
                    .Concat(langs.SelectMany(lang => fonts.Select(font => (shown: "Preview", font, lang)))) // フォントだけを替えていく
                    .Concat(langs.SelectMany(lang => fonts.SelectMany(font => new[] { "Preview", "Boxart", "Title", "Snap" }.Select(shown => (shown, font, lang))))); // 選ぶボタンだけを替えていく
                {
                    string? lastFont = null;
                    foreach (var (shown, font, lang) in steps)
                    {
                        vm.PreviewDisplay = shown;
                        if (Loc.Instance.Language != lang) Loc.Instance.Language = lang;
                        if (lastFont != font) Ui.FontManager.Apply(lastFont = font);
                        await Task.Delay(30);
                        top.UpdateLayout();
                        var row = top.FindControl<Ui.FitRow>("TvDisplays")!;
                        foreach (var box in row.GetVisualDescendants().OfType<Ui.ShrinkToFit>())
                        {
                            var t = (TextBlock)box.Child!;
                            var button = box.FindAncestorOfType<RadioButton>()!;
                            double scale = (t.RenderTransform as Avalonia.Media.ScaleTransform)?.ScaleX ?? 1;
                            // 画面の文字の幅は、切れたあとの値になることがあるので、同じ文字を別に作って、制限なしで測る
                            var free = new TextBlock { Text = t.Text, FontFamily = t.FontFamily, FontSize = t.FontSize, FontWeight = t.FontWeight };
                            free.Measure(Size.Infinity);
                            double need = free.DesiredSize.Width * scale, room = Math.Min(box.Bounds.Width, t.Bounds.Width * scale);
                            // 文字の真ん中が、ボタンの真ん中から、どれだけずれているか
                            double off = box.TranslatePoint(new Point(need / 2, 0), button)!.Value.X - button.Bounds.Width / 2;
                            total++;
                            if (scale < 1) small++;
                            least = Math.Min(least, scale);
                            if (need > room + 0.6 || Math.Abs(off) > 1.5) { cut++; AppLog.Write($"切れる {lang} {font} {shown} {t.Text} {need:0.0} > {room:0.0} ずれ={off:0.0} 倍率={scale:0.00}"); }
                        }
                    }
                }
                AppLog.Write($"切り替え {arg}：{total}個 切れる・ずれる={cut} 縮めた={small} 最小={least:0.00}");
                break;
            }
            case "dumplog": break;
            default: throw new ArgumentException(name);
        }
    }

    private static void Open(MainViewModel vm, MainWindow window, string what)
    {
        var sys = vm.SelectedSystem!.Config;
        switch (what)
        {
            case "settings": new AppSettingsWindow(vm) { ParentWindow = window }.ShowDialog(); break;
            case "system": new SystemEditWindow(sys) { ParentWindow = window }.ShowDialog(); break;
            case "newsystem": new SystemEditWindow(null) { ParentWindow = window }.ShowDialog(); break;
            case "help": new HelpWindow("Play").Show(window); break;
            case "help2": new HelpWindow("Manage").Show(window); break;
            case "play": new PlaySettingsWindow(new PlayContext(vm.Settings, sys, vm.SelectedItem?.Rom?.Crc.ToString("X8"), vm.SelectedItem?.Title ?? "", vm.Save), "System") { ParentWindow = window }.ShowDialog(); break;
            case "cheat": new CheatWindow(new PlayContext(vm.Settings, sys, vm.SelectedItem?.Rom?.Crc.ToString("X8") ?? "00000000", vm.SelectedItem?.Title ?? "", vm.Save), CoreCatalog.CoreNameFor(sys)) { ParentWindow = window }.ShowDialog(); break;
            case "cores": new CoreDownloadWindow(vm.Settings.Systems) { ParentWindow = window }.ShowDialog(); break;
            case "snaps": new SnapshotBatchWindow(vm.Settings, sys, vm.Items, vm.Save) { ParentWindow = window }.ShowDialog(); break;
            case "thumbs": new ThumbnailBatchWindow(vm.Settings.Systems) { ParentWindow = window }.ShowDialog(); break;
            case "msg": MessageBox.Show(window, Loc.F("ConfirmExtractAll", "NES", 3), "JPEmu Renamer", MessageBoxButton.YesNo, MessageBoxImage.Question); break;
            case "tools":
            {
                var b = window.FindControl<Button>("ToolsButton")!;
                b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                break;
            }
            default: throw new ArgumentException(what);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);

    private static void Shot(TopLevel w, string name)
    {
        w.UpdateLayout();
        System.IO.Directory.CreateDirectory(Out);
        var h = w.TryGetPlatformHandle()!.Handle;
        GetClientRect(h, out var r);
        if (r.R < 1 || r.B < 1) return;
        IntPtr screen = GetDC(IntPtr.Zero), dc = CreateCompatibleDC(screen);
        var info = new BitmapInfo { Size = 40, Width = r.R, Height = -r.B, Planes = 1, Bits = 32 };
        var hb = CreateDIBSection(screen, ref info, 0, out var bits, IntPtr.Zero, 0);
        var old = SelectObject(dc, hb);
        // 画面の外にあっても、実際に画面に出る絵（影なども含む）を写す
        PrintWindow(h, dc, 3);
        var px = new int[r.R * r.B];
        System.Runtime.InteropServices.Marshal.Copy(bits, px, 0, px.Length);
        SelectObject(dc, old); DeleteObject(hb); DeleteDC(dc); ReleaseDC(IntPtr.Zero, screen);
        Snapshots.Save(System.IO.Path.Combine(Out, name + ".png"), px, r.R, r.B, 0, 0);
    }

    private struct Rc { public int L, T, R, B; }
    private struct BitmapInfo { public int Size, Width, Height; public short Planes, Bits; public int A, B, C, D, E, F, G; }
    [System.Runtime.InteropServices.DllImport("user32")] private static extern bool GetClientRect(IntPtr h, out Rc r);
    [System.Runtime.InteropServices.DllImport("user32")] private static extern IntPtr GetDC(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [System.Runtime.InteropServices.DllImport("user32")] private static extern bool PrintWindow(IntPtr h, IntPtr dc, int flags);
    [System.Runtime.InteropServices.DllImport("gdi32")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [System.Runtime.InteropServices.DllImport("gdi32")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo i, int u, out IntPtr bits, IntPtr s, int o);
    [System.Runtime.InteropServices.DllImport("gdi32")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [System.Runtime.InteropServices.DllImport("gdi32")] private static extern bool DeleteObject(IntPtr o);
    [System.Runtime.InteropServices.DllImport("gdi32")] private static extern bool DeleteDC(IntPtr dc);

    /// <summary>文字が欠けている（…になった、または枠からはみ出した）部品を記録する</summary>
    private static void Clip(Window w, string tag)
    {
        w.UpdateLayout();
        foreach (var t in w.GetVisualDescendants().OfType<TextBlock>())
        {
            if (!t.IsEffectivelyVisible || string.IsNullOrWhiteSpace(t.Text ?? t.Inlines?.Text) || t.Bounds.Width < 1) continue;
            var text = (t.Text ?? t.Inlines?.Text)!;
            if (t.FindAncestorOfType<ListBoxItem>() != null && t.FindAncestorOfType<Border>() is { } && tag.EndsWith("main")) continue;
            var why = "";
            if (t.TextLayout.TextLines.Any(l => l.HasCollapsed)) why = "trim";
            var need = t.TextLayout;
            if (why == "" && (need.Height > t.Bounds.Height - t.Padding.Top - t.Padding.Bottom + 1.5 || need.WidthIncludingTrailingWhitespace > t.Bounds.Width + 1.5)) why = "over";
            // 親の枠で切られている
            if (why == "")
                foreach (var p in t.GetVisualAncestors().OfType<Control>().TakeWhile(p => p is not ScrollViewer and not Avalonia.Controls.Presenters.ScrollContentPresenter))
                    if (t.TransformToVisual(p) is { } m && p.Bounds.Width > 0)
                    {
                        var r = new Rect(t.Bounds.Size).TransformToAABB(m);
                        if (r.Right > p.Bounds.Width + 1.5 || r.Bottom > p.Bounds.Height + 1.5 || r.X < -1.5 || r.Y < -1.5) { why = "cut by " + p.GetType().Name + " " + p.Name; break; }
                    }
            if (why != "") System.IO.File.AppendAllText(System.IO.Path.Combine(Out, "clip.txt"), $"{Loc.Instance.Language}\t{tag}\t{why}\t{text.Replace("\n", " ")}\n");
        }
    }
#endif
}

/// <summary>点検用の偽のクリップボード</summary>
public class FakeClipboard : System.Reflection.DispatchProxy
{
    public static int Delay;
    public static string? Text;
    protected override object? Invoke(System.Reflection.MethodInfo? m, object?[]? a) => m!.ReturnType == typeof(Task) ? Put(a) : throw new NotSupportedException(m.Name);
    private static async Task Put(object?[]? a) { await Task.Delay(Delay); Text = a?[0] as string; }
}

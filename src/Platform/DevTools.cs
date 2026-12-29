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

    private static void Shot(Window w, string name)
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

// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;
using JPEmuRenamer.Emulation;
using JPEmuRenamer.Platform;
using JPEmuRenamer.Services;
using JPEmuRenamer.Ui;
using JPEmuRenamer.ViewModels;
using JPEmuRenamer.Views;

namespace JPEmuRenamer;

public partial class App : Application
{
    // 二重起動を防ぐ印（アプリが終わるまで持ち続ける）
    private static Mutex? singleInstance;

    /// <summary>開いているウィンドウ</summary>
    public static IReadOnlyList<Window> Windows =>
        (Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Windows ?? Array.Empty<Window>();

    public static AppBuilder BuildAvaloniaApp()
    {
        var b = AppBuilder.Configure<App>().UseSkia();
        if (OperatingSystem.IsMacOS()) b.UseAvaloniaNative();
        else
        {
            b.UseWin32();
            // 確認用の写真を撮るとき：GPU を通すと、写した絵に小さな黒い点が混ざることがある
            if (Environment.GetEnvironmentVariable("JPEMU_SOFT") == "1") b.With(new Win32PlatformOptions { RenderingMode = new[] { Win32RenderingMode.Software } });
        }
        return b.With(new FontManagerOptions
        {
            DefaultFamilyName = OperatingSystem.IsMacOS() ? "Helvetica Neue" : "Segoe UI",
            // 字体に無い字は、日本語の字体から先に探す（ゲームの題名が中国語の字の形にならないように）
            FontFallbacks = new[] { Ui.FontManager.LatinFallback, new FontFallback { FontFamily = new FontFamily(OperatingSystem.IsMacOS() ? "Hiragino Sans" : "Yu Gothic UI") } }
        });
    }

    [STAThread]
    public static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => AppLog.Write("crash: " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => AppLog.Write("task: " + e.Exception);
        // 同じアプリがすでに起動しているときは、新しく開かない（Mac は、アイコンを開くと動いているほうが前に出る）
        try
        {
            singleInstance = new Mutex(true, "JPEmuRenamer." + AppKey(), out bool isFirst);
            if (!isFirst) return 0;
        }
        catch { }
        AppLog.Start();
        try { return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnMainWindowClose); }
        catch (Exception ex)
        {
            AppLog.Write("fatal: " + ex);
            throw;
        }
        finally { AppLog.Write("exit"); }
    }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            AppLog.Write("error: " + e.Exception);
            e.Handled = true;
            Dispatcher.UIThread.Post(() => 
            {
                MessageBox.Show(Loc.Error(e.Exception), "JPEmu Renamer", MessageBoxButton.OK, MessageBoxImage.Error);
                // メイン画面を出せなかったときは、見えないまま残らないように終わる
                if (desktop.MainWindow == null) desktop.Shutdown(1);
            });
        };
        InputManager.Instance.Hook();
        Dispatcher.UIThread.Post(() => Begin(desktop));
    }

    private void Begin(IClassicDesktopStyleApplicationLifetime desktop)
    {
        // 設定をほかのソフト（同期ソフトなど）が使っていて読めないとき、空の設定で始めると、次の保存で元の設定が消える。
        // 読めるまで待つか、何もせずに終わる
        Models.AppSettings? settings = null;
        while (settings == null)
        {
            try { settings = Storage.LoadSettings(); }
            catch (Storage.FileUnavailableException ex)
            {
                Loc.Instance.Language = "";
                Ui.FontManager.Apply("");
                if (MessageBox.Show(Loc.F("SettingsLocked", ex.Path), "JPEmu Renamer", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK) continue;
                desktop.Shutdown();
                return;
            }
        }
        Loc.Instance.Language = settings.Language;
        Ui.FontManager.Apply(settings.UiFont);
        // 無くなったテーマ（シック・クラシック・ピンク）は、近い新しいテーマに移す
        settings.Theme = ThemeManager.Normalize(settings.Theme);
        ThemeManager.Apply(settings.Theme);
        var vm = new MainViewModel(settings);
        var window = new MainWindow(vm);
        desktop.MainWindow = window;
        BuildMenu(vm, window);
        Loc.Instance.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Loc.Language)) BuildMenu(vm, window); };
        window.Show();
        vm.Start();
        if (DevTools.Start(vm, window)) return;
        window.ShowWelcomeIfNeeded();
    }

    /// <summary>画面のいちばん上のメニュー（Mac だけ）</summary>
    private void BuildMenu(MainViewModel vm, MainWindow window)
    {
        if (!OperatingSystem.IsMacOS()) return;
        NativeMenuItem Item(string text, Action run, KeyGesture? key = null)
        {
            var i = new NativeMenuItem(text) { Gesture = key };
            i.Click += (_, _) => run();
            return i;
        }
        var menu = new NativeMenu();
        menu.Add(Item(Loc.T("AppSettings") + "…", () => { if (Modal.ActiveWindow is null or MainWindow) vm.OpenAppSettingsCommand.Execute(null); }, new KeyGesture(Key.OemComma, KeyModifiers.Meta)));
        menu.Add(Item(Loc.T("HelpTitle"), window.ShowHelp));
        menu.Add(Item(Loc.T("OfficialSite"), () => Services.Launcher.OpenUrl(Services.Launcher.OfficialSite)));
        menu.Add(Item(Loc.T("CopyReport"), () => _ = Report.CopyAsync(window)));
        NativeMenu.SetMenu(this, menu);
    }

    /// <summary>アプリの場所ごとの印（パスの区切りは使えないのでハッシュにする）</summary>
    private static string AppKey()
    {
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes((Environment.ProcessPath ?? "") + "|" + Storage.AppDir));
        return Convert.ToHexString(hash, 0, 8);
    }
}

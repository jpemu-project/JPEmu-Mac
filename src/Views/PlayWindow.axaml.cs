// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JPEmuRenamer.Emulation;
using JPEmuRenamer.Models;
using JPEmuRenamer.Services;
using JPEmuRenamer.Ui;
using InputManager = JPEmuRenamer.Emulation.InputManager;

namespace JPEmuRenamer.Views;

/// <summary>内蔵コアでゲームを表示する画面（ウィンドウ/全画面、メッセージ、プレイ中のメニュー）</summary>
public partial class PlayWindow : AppWindow
{
    private readonly PlayContext context;
    private readonly EmulatorSession session;
    private int[] frame = Array.Empty<int>();
    private int frameW, frameH;
    private long serial;
    private PlaySettings settings;
    private string effectKind = "None";
    private bool fullscreen, modeChanged, started, closingRequested;
    private readonly DispatcherTimer osdTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };
    protected override bool FitsWorkArea => false;
    private readonly DispatcherTimer navTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Dictionary<string, (bool down, DateTime next)> navState = new();
    private bool sizedOnce;

    public PlayWindow(PlayContext context, SessionRequest request)
    {
        InitializeComponent();
        this.context = context;
        settings = request.Settings;
        Title = request.Title + " - JPEmu Renamer";
        StatusText.Text = Loc.F("CoreLoading", request.Title);
        StatusClose.Content = Loc.T("Close");

        session = new EmulatorSession(request);
        session.Started += () => Dispatcher.UIThread.Post(OnSessionStarted);
        session.Failed += msg => Dispatcher.UIThread.Post(() => ShowFailure(msg));
        session.Message += msg => Dispatcher.UIThread.Post(() => ShowOsd(msg));
        session.Loading += msg => Dispatcher.UIThread.Post(() => StatusText.Text = msg);
        session.SpeedChanged += () => Dispatcher.UIThread.Post(OnSpeedChanged);
        session.SlotChanged += () => Dispatcher.UIThread.Post(() => { if (MenuLayer.IsVisible) BuildMenu(); });
        session.Hotkey += name => Dispatcher.UIThread.Post(() => OnHotkey(name));
        session.GeometryChanged += () => Dispatcher.UIThread.Post(UpdateLayoutSize);
        session.Stopped += () => Dispatcher.UIThread.Post(OnSessionStopped);
        CheatWindow.CheatsChanged += OnCheatsChanged;

        this.GetObservable(WindowStateProperty).Subscribe(new Avalonia.Reactive.AnonymousObserver<WindowState>(_ => OnWindowStateChanged()));
        osdTimer.Tick += (_, _) => { OsdBorder.IsVisible = false; osdTimer.Stop(); };
        navTimer.Tick += OnNavTick;

        ApplyVideoSettings();
        Loaded += (_, _) =>
        {
            FrameClock.Tick += OnRendering;
            session.Start();
        };
    }

    // ---------- セッションの状態 ----------

    private void OnSessionStarted()
    {
        started = true;
        StatusPanel.IsVisible = false;
        if (settings.WindowMode == "Fullscreen") SetFullscreen(true);
        // パソコン系の機種は、キーボードとマウスの使い方もあわせて出す
        var msg = Loc.F("MsgStarted", session.CoreDisplayName);
        if (session.KeyboardMode) msg += "\n" + Loc.T("MsgKeyboardMode");
        if (session.MouseMode) msg += "\n" + Loc.T("MsgMouseHint");
        ShowOsd(msg);
    }

    private void ShowFailure(string msg)
    {
        StatusPanel.IsVisible = true;
        StatusText.Text = Loc.F("CoreFailed", msg);
        StatusClose.IsVisible = true;
        if (fullscreen) SetFullscreen(false);
    }

    private void OnSessionStopped()
    {
        // 失敗の表示中でなければ閉じる（コアが自分で終了したとき）
        if (!StatusClose.IsVisible && !closingRequested) Close();
    }

    private void OnStatusClose(object sender, RoutedEventArgs e) => Close();

    // ---------- 映像 ----------

    private void OnRendering()
    {
        if (!session.TryGetFrame(ref frame, out var w, out var h, ref serial)) return;
        Screen.Update(frame, w, h);
        if (frameW != w || frameH != h)
        {
            frameW = w;
            frameH = h;
            UpdateLayoutSize();
        }
    }

    /// <summary>表示するときの縦横比（設定と回転を反映）</summary>
    private double DisplayAspect() => session.PictureAspectFor(settings.Aspect);

    private void UpdateLayoutSize()
    {
        if (frameW == 0 || frameH == 0) return;
        bool rotated = session.Rotation % 2 == 1;
        Screen.Rotation = (int)session.Rotation;

        double availW = Root.Bounds.Width, availH = Root.Bounds.Height;
        if (availW <= 0 || availH <= 0) return;

        // ゲーム画面の高さ（回転後）を基準にする
        double baseH = rotated ? frameW : frameH;
        double aspect = DisplayAspect();
        double w, h;
        if (settings.Aspect == "Stretch")
        {
            w = availW;
            h = availH;
        }
        else
        {
            double scale = Math.Min(availW / (baseH * aspect), availH / baseH);
            // 整数倍は、画面の点の数（Retina では2倍）で数える
            double dots = RenderScaling;
            if (settings.IntegerScale == true && scale * dots >= 1) scale = Math.Floor(scale * dots) / dots;
            h = baseH * scale;
            w = h * aspect;
        }
        Screen.Width = Math.Max(1, w);
        Screen.Height = Math.Max(1, h);

        if (!sizedOnce && !fullscreen && started)
        {
            sizedOnce = true;
            SizeWindowToScale();
        }
    }

    /// <summary>ウィンドウを「等倍・2倍・3倍」に合わせる（画面に合わせる、のときは何もしない）</summary>
    private void SizeWindowToScale()
    {
        if (fullscreen || !int.TryParse(settings.ScaleMode, out var n) || frameH == 0) return;
        bool rotated = session.Rotation % 2 == 1;
        double baseH = (rotated ? frameW : frameH) * n;
        double contentW = baseH * DisplayAspect(), contentH = baseH;
        var (work, k) = WorkArea();
        double chromeW = Math.Max(0, (FrameSize?.Width ?? ClientSize.Width) - ClientSize.Width), chromeH = Math.Max(0, (FrameSize?.Height ?? ClientSize.Height) - ClientSize.Height);
        double winW = Math.Min(contentW, work.Width - chromeW), winH = Math.Min(contentH, work.Height - chromeH);
        Width = winW;
        Height = winH;
        Position = new PixelPoint((int)((work.Left + (work.Width - winW - chromeW) / 2) * k), (int)((work.Top + (work.Height - winH - chromeH) / 2) * k));
    }

    private void OnSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(UpdateLayoutSize, DispatcherPriority.Render);
        // マウスを渡している間に大きさが変わったら、中央と閉じ込める範囲を合わせ直す
        if (session.MouseCaptured) Dispatcher.UIThread.Post(() => UpdateMouseCapture(true), DispatcherPriority.Render);
    }

    private void ApplyVideoSettings()
    {
        Screen.Smooth = settings.Filter == "Smooth";
        var kind = settings.Shader ?? "None";
        if (kind != effectKind)
        {
            effectKind = kind;
            bool ok = GameScreen.Supports(kind);
            Screen.Shader = ok ? kind : "None";
            if (!ok) ShowOsd(Loc.T("ShaderUnavailable"));
        }
        UpdateLayoutSize();
    }

    // ---------- マウス（タッチ画面） ----------

    private void OnPointerDown(object? sender, PointerPressedEventArgs e)
    {
        if (MenuLayer.IsVisible || StatusPanel.IsVisible) return;
        // マウスで遊ぶ機種：クリックしたらマウスをゲームに渡す（ボタンと動きはセッションが直接読む）
        if (session.MouseMode)
        {
            if (started && !session.MouseCaptured) StartMouseCapture();
            return;
        }
        e.Pointer.Capture(Root);
        UpdatePointer(e);
    }

    // ---------- マウスをゲームに渡す（Amiga・X68000・PC-98 など） ----------

    /// <summary>カーソルを隠してウィンドウの中に閉じ込め、マウスの動きをゲームに送る</summary>
    private void StartMouseCapture()
    {
        if (!UpdateMouseCapture(true)) return;
        Cursor = new Cursor(StandardCursorType.None);
        ShowOsd(Loc.T("MsgMouseCaptured"));
    }

    /// <summary>マウスを戻す（メニューを開いたとき、ほかのウィンドウに切り替えたとき、閉じるとき）</summary>
    private void StopMouseCapture()
    {
        if (!session.MouseCaptured) return;
        session.SetMouseCapture(false, 0, 0);
        Cursor = fullscreen && !MenuLayer.IsVisible ? new Cursor(StandardCursorType.None) : null;
    }

    /// <summary>ゲーム画面の中央と範囲（画面の座標）を求めて、セッションとカーソルの閉じ込めに渡す</summary>
    private bool UpdateMouseCapture(bool on)
    {
        if (Root.Bounds.Width <= 0 || Root.Bounds.Height <= 0 || !IsActive) return false;
        var tl = Root.PointToScreen(new Point(0, 0));
        var br = Root.PointToScreen(new Point(Root.Bounds.Width, Root.Bounds.Height));
        // カーソルはセッションが中央に戻し続けるので、ウィンドウの外に出ない
        session.SetMouseCapture(on, (tl.X + br.X) / 2, (tl.Y + br.Y) / 2);
        return true;
    }

    private void OnPointerUp(object? sender, PointerReleasedEventArgs e)
    {
        UpdatePointer(e);
        e.Pointer.Capture(null);
    }

    private void OnPointerMove(object? sender, PointerEventArgs e) => UpdatePointer(e);

    private void OnPointerLost(object? sender, PointerCaptureLostEventArgs e) => session.SetPointer(0, 0, false, false);

    /// <summary>ゲーム画面上の位置を libretro の座標（-0x7FFF〜0x7FFF）にしてセッションに渡す</summary>
    private void UpdatePointer(PointerEventArgs e)
    {
        double w = Screen.Bounds.Width, h = Screen.Bounds.Height;
        if (w <= 0 || h <= 0) return;
        var p = e.GetPosition(Screen);
        bool inside = p.X >= 0 && p.Y >= 0 && p.X < w && p.Y < h;
        // 回転しているときは、回転前のゲーム画面の向きに直す
        double u = p.X / w, v = p.Y / h;
        (u, v) = (session.Rotation & 3) switch { 1 => (1 - v, u), 2 => (1 - u, 1 - v), 3 => (v, 1 - u), _ => (u, v) };
        short x = (short)Math.Clamp(u * 0xFFFE - 0x7FFF, -0x7FFF, 0x7FFF);
        short y = (short)Math.Clamp(v * 0xFFFE - 0x7FFF, -0x7FFF, 0x7FFF);
        bool down = e.GetCurrentPoint(Root).Properties.IsLeftButtonPressed && !MenuLayer.IsVisible;
        session.SetPointer(x, y, down, inside || e.Pointer.Captured == Root);
    }

    // ---------- 全画面 ----------

    private bool wasMaximized;

    private void SetFullscreen(bool on)
    {
        if (on == fullscreen) return;
        StopMouseCapture();
        if (on)
        {
            if (!string.IsNullOrEmpty(settings.FullscreenMode))
                modeChanged = DisplayInfo.ChangeMode(settings.FullscreenMode);
            wasMaximized = WindowState == WindowState.Maximized;
            WindowState = WindowState.FullScreen;
            Cursor = new Cursor(StandardCursorType.None);
        }
        else
        {
            if (modeChanged)
            {
                DisplayInfo.RestoreMode();
                modeChanged = false;
            }
            // 最大化していた窓は、最大化に戻す
            WindowState = wasMaximized ? WindowState.Maximized : WindowState.Normal;
            Cursor = null;
        }
        fullscreen = on;
        if (MenuLayer.IsVisible) Cursor = null;
        Dispatcher.UIThread.Post(UpdateLayoutSize, DispatcherPriority.Render);
    }

    /// <summary>ウィンドウの緑のボタンなど、メニューの外で全画面が切り替わったとき</summary>
    private void OnWindowStateChanged()
    {
        bool now = WindowState == WindowState.FullScreen;
        if (now == fullscreen) return;
        fullscreen = now;
        if (!now && modeChanged) { DisplayInfo.RestoreMode(); modeChanged = false; }
        Cursor = now && !MenuLayer.IsVisible ? new Cursor(StandardCursorType.None) : null;
        Dispatcher.UIThread.Post(UpdateLayoutSize, DispatcherPriority.Render);
    }

    private void OnLocationChanged(object? sender, PixelPointEventArgs e)
    {
        if (session.MouseCaptured) UpdateMouseCapture(true);
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        StopMouseCapture();
        // 画面モードを変えた全画面で他のアプリに切り替えたら、元の画面モードに戻す
        if (fullscreen && modeChanged) SetFullscreen(false);
    }

    // ---------- メッセージ ----------

    private void ShowOsd(string text)
    {
        OsdText.Text = text;
        OsdBorder.IsVisible = true;
        osdTimer.Stop();
        osdTimer.Start();
    }

    // ---------- 倍速とスロー ----------

    private string FastSpeedText() => session.FastSpeed == 0 ? Loc.T("FastMax") : Loc.F("FastTimes", session.FastSpeed);

    private string SlowSpeedText() => Loc.F("FastTimes", session.SlowSpeed switch { 75 => "0.75", 25 => "0.25", _ => "0.5" });

    private void OnSpeedChanged()
    {
        SpeedText.Text = session.SlowMotion ? Loc.F("MenuSlow", SlowSpeedText()) : "▶▶ " + FastSpeedText();
        SpeedBorder.IsVisible = session.FastForwarding || session.SlowMotion;
        if (MenuLayer.IsVisible) BuildMenu();
    }

    // ---------- ホットキー ----------

    /// <summary>メニューから開いた設定や改造コードの画面（出ていなければ null）</summary>
    private AppWindow? openDialog;

    private void OnHotkey(string name)
    {
        // 設定などを開いたままメニューを閉じると、ゲームが裏で動き出し、見えないメニューが操作を受けてしまう
        if (openDialog != null) return;
        switch (name)
        {
            case "Menu":
                if (MenuLayer.IsVisible) CloseMenu(); else OpenMenu();
                break;
            case "Fullscreen":
                SetFullscreen(!fullscreen);
                break;
            case "Screenshot":
                TakeScreenshot();
                break;
            case "Exit":
                if (MenuLayer.IsVisible) CloseMenu();
                else if (fullscreen && settings.WindowMode != "Fullscreen") SetFullscreen(false);
                else Close();
                break;
        }
    }

    private void TakeScreenshot()
    {
        if (Screen.Capture() is not { } shot) return;
        try
        {
            Snapshots.Save(Snapshots.NewScreenshotPath(session.ScreenshotDir, session.RomBaseName), shot.pixels, shot.w, shot.h, session.Rotation, DisplayAspect());
            ShowOsd(Loc.T("MsgScreenshot"));
        }
        catch (Exception ex)
        {
            ShowOsd(Loc.Error(ex));
        }
    }

    // ---------- プレイ中のメニュー ----------

    private record MenuEntry(string Key, string Text)
    {
        public override string ToString() => Text;
    }

    private void OpenMenu()
    {
        if (!started) return;
        StopMouseCapture();
        session.MenuPaused = true;
        MenuTitle.Text = session.Request.Title;
        MenuSub.Text = session.CoreDisplayName;
        MenuHint.Text = Loc.T("MenuHint");
        BuildMenu();
        MenuLayer.IsVisible = true;
        Cursor = null;
        MenuList.SelectedIndex = 0;
        navState.Clear();
        // 開いた瞬間のボタン（メニューを開いたボタンなど）を押しっぱなし扱いにする
        foreach (var k in new[] { "up", "down", "ok", "back" }) navState[k] = (true, DateTime.MaxValue);
        navTimer.Start();
    }

    private void BuildMenu()
    {
        int keep = Math.Max(0, MenuList.SelectedIndex);
        MenuList.Items.Clear();
        MenuList.Items.Add(new MenuEntry("Resume", Loc.T("MenuResume")));
        MenuList.Items.Add(new MenuEntry("SaveState", Loc.F("MenuSaveState", session.Slot)));
        MenuList.Items.Add(new MenuEntry("LoadState", Loc.F("MenuLoadState", session.Slot)));
        MenuList.Items.Add(new MenuEntry("SlotNext", Loc.F("MenuSlot", session.Slot)));
        MenuList.Items.Add(new MenuEntry("Fast", Loc.F("MenuFast", session.FastToggled ? FastSpeedText() : Loc.T("FastOff"))));
        MenuList.Items.Add(new MenuEntry("Slow", Loc.F("MenuSlow", session.SlowToggled ? SlowSpeedText() : Loc.T("FastOff"))));
        // ディスクが2枚以上のゲーム（パソコン系の .m3u など）：次のディスクに入れ替える
        if (session.DiskCount > 1)
            MenuList.Items.Add(new MenuEntry("Disk", Loc.F("MenuDisk", session.DiskIndex + 1, session.DiskCount)));
        MenuList.Items.Add(new MenuEntry("Screenshot", Loc.T("MenuScreenshot")));
        MenuList.Items.Add(new MenuEntry("Fullscreen", fullscreen ? Loc.T("MenuWindowed") : Loc.T("MenuFullscreen")));
        MenuList.Items.Add(new MenuEntry("Settings", Loc.T("MenuSettings")));
        if (CheatSupport.Supports(session.Request.CoreName) && context.GameKey != null)
            MenuList.Items.Add(new MenuEntry("Cheats", Loc.T("MenuCheats")));
        MenuList.Items.Add(new MenuEntry("Reset", Loc.T("MenuReset")));
        MenuList.Items.Add(new MenuEntry("Exit", Loc.T("MenuExit")));
        MenuList.SelectedIndex = Math.Min(keep, MenuList.Items.Count - 1);
        MenuList.ScrollIntoView(MenuList.SelectedIndex);
    }

    private void CloseMenu()
    {
        navTimer.Stop();
        MenuLayer.IsVisible = false;
        if (fullscreen) Cursor = new Cursor(StandardCursorType.None);
        session.MenuPaused = false;
    }

    private void OnMenuMouseUp(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Left && (e.Source as Control)?.FindAncestorOfType<ListBoxItem>(true) != null) ActivateMenuItem();
    }

    private void ActivateMenuItem()
    {
        if (MenuList.SelectedItem is not MenuEntry item) return;
        switch (item.Key)
        {
            case "Resume":
                CloseMenu();
                break;
            case "SaveState":
                session.RequestSaveState();
                CloseMenu();
                break;
            case "LoadState":
                session.RequestLoadState();
                CloseMenu();
                break;
            case "SlotNext":
                session.ChangeSlot(1); // 変わったら SlotChanged でメニューを書き直す
                break;
            case "Fast":
                session.CycleFast(); // 変わったら OnSpeedChanged がメニューを書き直す
                break;
            case "Slow":
                session.CycleSlow();
                break;
            case "Disk":
                session.RequestNextDisk();
                CloseMenu();
                break;
            case "Screenshot":
                CloseMenu();
                // メニューが消えてから撮る（映像はゲームの画面だけなので、すぐでもよい）
                TakeScreenshot();
                break;
            case "Fullscreen":
                SetFullscreen(!fullscreen);
                BuildMenu();
                break;
            case "Settings":
                OpenSettings();
                break;
            case "Cheats":
                OpenCheats();
                break;
            case "Reset":
                session.RequestReset();
                CloseMenu();
                break;
            case "Exit":
                Close();
                break;
        }
    }

    private void OpenSettings()
    {
        navTimer.Stop();
        var dlg = new PlaySettingsWindow(context, context.GameKey != null ? "Game" : "System", session.DeclaredOptions)
        {
            ParentWindow = this
        };
        dlg.SettingsChanged += ApplyContextSettings;
        ShowOverMenu(dlg);
        ApplyContextSettings();
        ResumeMenuInput();
    }

    private void ShowOverMenu(AppWindow dlg)
    {
        openDialog = dlg;
        try { dlg.ShowDialog(); }
        finally { openDialog = null; }
    }

    /// <summary>メニューの操作を再開する（開いている間にゲームが終わったときなど、メニューが出ていなければ何もしない）</summary>
    private void ResumeMenuInput()
    {
        if (closingRequested || !MenuLayer.IsVisible) return;
        navState.Clear();
        foreach (var k in new[] { "up", "down", "ok", "back" }) navState[k] = (true, DateTime.MaxValue);
        navTimer.Start();
    }

    /// <summary>改造コードの画面（ON/OFF を変えるとその場で効く）</summary>
    private void OpenCheats()
    {
        navTimer.Stop();
        ShowOverMenu(new CheatWindow(context, session.Request.CoreName) { ParentWindow = this });
        ResumeMenuInput();
    }

    /// <summary>どこかの改造コードの画面で、このゲームのコードが変わった</summary>
    private void OnCheatsChanged(string gameKey, IReadOnlyList<CheatEntry> list)
    {
        if (gameKey != context.GameKey) return;
        // あとで設定を保存したときに古い一覧で上書きしないよう、この画面が持っている分も入れ替える
        if (context.Game != null && !ReferenceEquals(context.Game.Cheats, list)) context.Game.Cheats = list.ToList();
        session.SetCheats(list);
    }

    /// <summary>設定画面で変えた内容をこの画面とセッションに反映する</summary>
    private void ApplyContextSettings()
    {
        var old = settings;
        settings = context.Resolve();
        session.ApplySettings(settings);
        ApplyVideoSettings();
        if (old.ScaleMode != settings.ScaleMode && !fullscreen) SizeWindowToScale();
        if (old.WindowMode != settings.WindowMode) SetFullscreen(settings.WindowMode == "Fullscreen");
    }

    /// <summary>メニューをパッドやキーで操作する（押しっぱなしで連続して動く）</summary>
    private void OnNavTick(object? sender, EventArgs e)
    {
        if (!IsActive || !MenuLayer.IsVisible) return;
        var input = InputManager.Instance;
        var p1 = settings.Input?.Players.FirstOrDefault();
        bool Active(string control, params int[] keys) =>
            keys.Any(input.KeyDown) || (p1 != null && p1.Buttons.TryGetValue(control, out var l) && input.AnyActive(l, 0));

        bool up = Active("Up", 0x26), down = Active("Down", 0x28);
        bool ok = Active("A", 0x0D, 0x20), back = Active("B", 0x08);

        if (Edge("up", up, true)) Move(-1);
        if (Edge("down", down, true)) Move(1);
        if (Edge("ok", ok, false)) ActivateMenuItem();
        if (Edge("back", back, false)) CloseMenu();
    }

    private bool Edge(string key, bool now, bool repeat)
    {
        var t = DateTime.Now;
        navState.TryGetValue(key, out var st);
        if (!now)
        {
            navState[key] = (false, t);
            return false;
        }
        if (!st.down)
        {
            navState[key] = (true, t.AddMilliseconds(400));
            return true;
        }
        if (repeat && t >= st.next)
        {
            navState[key] = (true, t.AddMilliseconds(90));
            return true;
        }
        return false;
    }

    private void Move(int d)
    {
        int n = MenuList.Items.Count;
        if (n == 0) return;
        MenuList.SelectedIndex = ((MenuList.SelectedIndex + d) % n + n) % n;
        MenuList.ScrollIntoView(MenuList.SelectedIndex);
    }

    // ---------- 終了 ----------

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        StopMouseCapture();
        closingRequested = true;
        // 先に閉じないと、この画面だけが消えて、開いていた画面の終わりをいつまでも待ってしまう
        openDialog?.Close();
        FrameClock.Tick -= OnRendering;
        navTimer.Stop();
        if (modeChanged)
        {
            DisplayInfo.RestoreMode();
            modeChanged = false;
        }
        session.Stop();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        CheatWindow.CheatsChanged -= OnCheatsChanged;
        session.Dispose();
    }
}

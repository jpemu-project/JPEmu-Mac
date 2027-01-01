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
using SaveFileDialog = JPEmuRenamer.Ui.SaveFileDialog;
using OpenFolderDialog = JPEmuRenamer.Ui.OpenFolderDialog;
using JPEmuRenamer.ViewModels;

namespace JPEmuRenamer.Views;

public partial class MainWindow : AppWindow
{
    private readonly MainViewModel vm;

    /// <summary>一覧の上の機種名と本数は、全部が収まるときだけ出す（途中で切れた表示は出さない）</summary>
    private void OnSystemTitleSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        // SystemTitle は列の幅いっぱいに置かれるので、その幅（余白を除く）に本来の幅が入るかで決める
        double room = SystemTitle.Bounds.Width;
        SystemTitle.Opacity = SystemTitleFull.Bounds.Width <= room + 0.5 ? 1 : 0;
    }

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        this.vm = vm;
        DataContext = vm;

        vm.Confirm = msg => MessageBox.Show(Modal.ActiveWindow ?? this, msg, "JPEmu Renamer", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        vm.Info = msg => MessageBox.Show(Modal.ActiveWindow ?? this, msg, "JPEmu Renamer", MessageBoxButton.OK, MessageBoxImage.Information);
        vm.EditSystemDialog = config => WithoutPreview(() => EditSystem(config));
        vm.OpenAppSettingsDialog = () => WithoutPreview(() =>
        {
            new AppSettingsWindow(vm) { ParentWindow = this }.ShowDialog();
            return true;
        });
        vm.OpenPlayWindow = OpenPlayWindow;
        vm.OpenPlaySettingsDialog = (ctx, scope) => WithoutPreview(() => new PlaySettingsWindow(ctx, scope) { ParentWindow = this }.ShowDialog());
        vm.OpenCheatsDialog = (ctx, core) => WithoutPreview(() => new CheatWindow(ctx, core) { ParentWindow = (AppWindow?)playWindow ?? this }.ShowDialog());
        vm.OpenSnapshotBatch = (sys, items) => WithoutPreview(() =>
            new SnapshotBatchWindow(vm.Settings, sys, items, vm.Save) { ParentWindow = this }.ShowDialog());

        vm.SaveListDialog = name =>
        {
            var dlg = new SaveFileDialog { FileName = name, Filter = "Text (*.txt)|*.txt|All files (*.*)|*.*" };
            return dlg.ShowDialog(this) == true ? dlg.FileName : null;
        };

        preview = new PreviewController(PreviewImage, PreviewText, PreviewSaveButton, () => vm.Settings, vm.Save);
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.SelectedItem) or nameof(MainViewModel.SelectedSystem) or nameof(MainViewModel.IsManageMode))
                preview.Select(vm.SelectedSystem?.Config, vm.SelectedItem, !vm.IsManageMode);
            if (e.PropertyName == nameof(MainViewModel.IsManageMode)) UpdateBodyColumns();
            if (e.PropertyName == nameof(MainViewModel.UiScale)) UpdateScale();
            if (e.PropertyName == nameof(MainViewModel.PreviewDisplay)) preview.SetDisplay(vm.PreviewDisplay);
            if (e.PropertyName is nameof(MainViewModel.SelectedItem) or nameof(MainViewModel.ItemsView)) SyncGames();
            if (e.PropertyName == nameof(MainViewModel.SelectedSystem)) SyncSystems();
        };
        UpdateScale();
        vm.UpdateColumns();
        LayoutUpdated += OnFooterLayout;
        GameList.SelectionChanged += (_, _) => OnGameSelected(GameList);
        RenameList.SelectionChanged += (_, _) => OnGameSelected(RenameList);
        SystemList.SelectionChanged += (_, _) =>
        {
            if (!syncing && SystemList.SelectedItem is SystemItem s) vm.SelectedSystem = s;
        };
        vm.Systems.CollectionChanged += (_, _) => SyncSystems();
        SyncSystems();
        SyncGames();
        AddHandler(PointerWheelChangedEvent, OnPreviewMouseWheel, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        SystemList.AddHandler(PointerPressedEvent, OnSystemMouseDown, RoutingStrategies.Tunnel);
        SystemList.AddHandler(PointerMovedEvent, OnSystemMouseMove, RoutingStrategies.Tunnel, true);
        SystemList.AddHandler(PointerReleasedEvent, OnSystemMouseUp, RoutingStrategies.Tunnel, true);
        SystemList.AddHandler(PointerCaptureLostEvent, (_, _) => EndSystemDrag(), RoutingStrategies.Bubble | RoutingStrategies.Direct, true);
        GameList.AddHandler(KeyDownEvent, OnGameKeyDown, RoutingStrategies.Tunnel);
        this.GetObservable(ClientSizeProperty).Subscribe(new Avalonia.Reactive.AnonymousObserver<Size>(_ => RememberBounds()));
        PositionChanged += (_, _) => RememberBounds();
        Activated += (_, _) => preview.SetActive(true);
        Deactivated += (_, _) => preview.SetActive(false);

        RestoreWindowPlacement(vm.Settings);
    }

    /// <summary>これより狭い・低い大きさ（表示倍率を掛ける前）では並べきれないので、表示倍率のほうを下げる</summary>
    public const double MinLayoutWidth = 880, MinLayoutHeight = 460;

    /// <summary>実際に使う表示倍率。選んだ倍率では窓に入りきらないとき、全部が入る大きさまで下げる（右の欄や起動ボタンが窓の外に出ないように）</summary>
    public static double EffectiveScale(double wanted, double width, double height, double needWidth) =>
        Math.Max(0.5, Math.Min(wanted, Math.Min(width / Math.Max(MinLayoutWidth, needWidth), height / MinLayoutHeight)));

    private readonly ScaleTransform rootScale = new();
    /// <summary>いちばん上の段（ロゴ・ボタン・検索欄）を並べるのに要る幅。言語とフォントで変わる</summary>
    private double headerNeed;

    private void OnRootSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateScale();
        UpdateBodyColumns();
    }

    private void UpdateScale()
    {
        var area = RootArea.Bounds;
        double scale = area.Width < 1 || area.Height < 1 ? vm.UiScale : EffectiveScale(vm.UiScale, area.Width, area.Height, headerNeed);
        if (Zoomer.LayoutTransform != null && Math.Abs(rootScale.ScaleX - scale) < 0.0005) return;
        rootScale.ScaleX = rootScale.ScaleY = scale;
        Zoomer.LayoutTransform = rootScale;
        SkinBorder.SetZoom(Zoomer, scale);
        UpdateBodyColumns();
    }

    /// <summary>
    /// 本体の左（機種）と右（詳細）の列の幅。真ん中の一覧に 440 残すように、狭いときは右の欄（320 まで）、次に機種の欄（200 まで）を縮める
    /// </summary>
    public static (double system, double detail) ColumnWidths(double body, double wantedDetail)
    {
        double system = SystemColumnWidth(body);
        double detail = Math.Clamp(body - system - 440, Math.Min(320, wantedDetail), wantedDetail);
        return (Math.Clamp(body - 440 - detail, 200, system), detail);
    }

    /// <summary>
    /// 右の欄のテレビの高さ。欄が狭いときは形を保って小さくし、窓が低いときは、下の起動ボタンなど（210）が隠れないように低くする
    /// </summary>
    public static double TvHeight(double detail, double body) =>
        Math.Round(Math.Clamp(Math.Min((detail - 30) * 320 / 426, body - 18 - 210), 120, 320));

    private void UpdateBodyColumns()
    {
        // 本体の幅は窓から求める（Columns の幅は、入りきらないとき、中身に押し広げられた値になることがある）
        if (RootArea.Bounds.Width < 1 || Columns.Bounds.Height < 1) return;
        double body = RootArea.Bounds.Width / rootScale.ScaleX;
        // プレイ画面ではテレビ風のプレビューを大きく見せるため広く、リネーム画面では一覧のファイル名が読めるよう狭くする
        var (system, detail) = ColumnWidths(body, vm.IsManageMode ? 360 : 456);
        Columns.ColumnDefinitions[0].Width = new GridLength(system);
        Columns.ColumnDefinitions[2].Width = new GridLength(detail);
        TvBox.Height = TvHeight(detail, Columns.Bounds.Height);
        // 100 は、表のまわりの余白と、チェックの列
        ListColumns.Instance.RenameExtras = ListColumns.ExtrasFor(body - system - detail - 100 - ListColumns.Instance.RStatus.Value);
    }

    /// <summary>機種の欄の幅。窓が狭いときは 250 のまま、広い窓では機種名が入りやすいように 330 まで広げる（真ん中の一覧は 510 以上残す）</summary>
    public static double SystemColumnWidth(double body) => Math.Clamp(body - 456 - 534, 250, 330);

    /// <summary>
    /// ロゴを置く枠の幅。機種の欄の面は左に 18、右に 8 空けてあるので、ヘッダーの左の余白 20 から測って
    /// 「欄の幅 - 30」にすると、その真ん中にロゴが来る。検索欄に 240 残せないときは、ロゴの幅まで左へ詰める
    /// </summary>
    public static double LogoBoxWidth(double systemColumn, double logo, double room) =>
        Math.Round(Math.Max(logo + 4, Math.Min(systemColumn - 30, room - 240)));

    private void OnBodySizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateBodyColumns();
    }

    /// <summary>下の欄の飾りに、左右の文字の間の空いている所を伝える。機種の一覧の下が大きく空いていれば、粒の高さも決める</summary>
    private void OnFooterLayout(object? sender, EventArgs e)
    {
        // ロゴと検索欄のほかに要る幅（40 は左右の余白）
        double others = HeaderGrid.Children.Where(c => c != SearchArea && c != LogoBox).Sum(c => c.DesiredSize.Width)
            + LogoBox.Margin.Right + SearchArea.Margin.Left + SearchArea.Margin.Right + 40;
        // 上の段を並べるのに要る幅：ロゴは詰めた幅、検索欄は 130 まで縮めてよいとして数える
        double need = Math.Ceiling(others + Logo.DesiredSize.Width + 4 + 130);
        if (need != headerNeed)
        {
            headerNeed = need;
            Dispatcher.UIThread.Post(UpdateScale);
        }
        if (RootArea.Bounds.Width >= 1)
        {
            double logo = LogoBoxWidth(Columns.ColumnDefinitions[0].Width.Value, Logo.DesiredSize.Width, RootArea.Bounds.Width / rootScale.ScaleX - others);
            if (LogoBox.Width != logo) LogoBox.Width = logo;
        }

        double left = 0, right = 0;
        foreach (var child in FooterGrid.Children)
        {
            if (!child.IsVisible) continue;
            if (child == FooterLeft) left = child.DesiredSize.Width;
            else right += child.DesiredSize.Width;
        }
        FooterArt.FreeFrom = Math.Round(24 + left);
        FooterArt.FreeTo = Math.Round(FooterArt.Bounds.Width - 24 - right);

        double used = 0;
        if (SystemList.ItemCount > 0 && SystemList.ContainerFromIndex(SystemList.ItemCount - 1) is { IsVisible: true } last)
            used = last.TranslatePoint(new Point(0, last.Bounds.Height), SystemList)?.Y ?? 0;
        double rest = SystemList.Bounds.Height - used - 6;
        rest = used > 0 && rest >= 56 ? Math.Round(rest) : 0;
        if (SideFiller.Height != rest) SideFiller.Height = rest;
    }

    private PlayWindow? playWindow;
    private HelpWindow? helpWindow;
    private readonly PreviewController preview;

    // ---------- 一覧の選択 ----------
    // 一覧を作り直したときに選択が外れて、プレビューが最初からにならないよう、画面と中身の選択をここで合わせる

    private bool syncing;

    private void OnGameSelected(ListBox list)
    {
        if (!syncing) vm.SelectedItem = list.SelectedItem as GameItem;
    }

    private void SyncGames()
    {
        syncing = true;
        try
        {
            foreach (var list in new[] { GameList, RenameList })
            {
                if (!ReferenceEquals(list.ItemsSource, vm.ItemsView)) list.ItemsSource = vm.ItemsView;
                list.SelectedItem = vm.SelectedItem;
            }
        }
        finally { syncing = false; }
        UpdateColumnHeaders();
    }

    private void SyncSystems()
    {
        syncing = true;
        try { SystemList.SelectedItem = vm.SelectedSystem; }
        finally { syncing = false; }
        // 並びを変えた直後は、一覧の側がまだ追い付いていないことがある
        Dispatcher.UIThread.Post(() =>
        {
            if (SystemList.SelectedItem == vm.SelectedSystem) return;
            syncing = true;
            try { SystemList.SelectedItem = vm.SelectedSystem; }
            finally { syncing = false; }
        });
    }

    /// <summary>リネーム画面の表の見出し：押した列で並べる</summary>
    private void OnColumnHeader(object? sender, PointerReleasedEventArgs e)
    {
        if (sender is Control { Tag: string column } && e.InitialPressMouseButton == MouseButton.Left) vm.SortByColumn(column);
    }

    private void UpdateColumnHeaders()
    {
        foreach (var (t, key) in new[] { (MarkCurrent, "Current"), (MarkCrc, "Crc"), (MarkSize, "Size"), (MarkFormat, "Format") })
            t.Text = vm.ColumnMark(key);
    }

    /// <summary>
    /// 自動プレビューを止めてから処理する（同時に動かせるコアは1つで、コアの更新中はファイルも使えないため）
    /// </summary>
    private T WithoutPreview<T>(Func<T> action)
    {
        preview.Suspend();
        try { return action(); }
        finally { preview.Resume(); }
    }

    private void WithoutPreview(Action action) => WithoutPreview(() => { action(); return true; });

    private void OnPreviewSave(object sender, RoutedEventArgs e)
    {
        try
        {
            if (preview.SaveCurrentFrame()) vm.StatusText = Loc.T("PreviewSaved");
        }
        catch (Exception ex)
        {
            vm.Info?.Invoke(ex.Message);
        }
    }

    /// <summary>DATに無いファイルの移動先を選ぶ</summary>
    private void OnBrowseUnknown(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog();
        if (System.IO.Directory.Exists(vm.UnknownFolder)) dlg.InitialDirectory = vm.UnknownFolder;
        if (dlg.ShowDialog(this) == true) vm.UnknownFolder = dlg.FolderName;
    }

    /// <summary>「ツール」：ボタンの下にメニューを開く</summary>
    private void OnTools(object sender, RoutedEventArgs e)
    {
        var menu = ToolsButton.ContextMenu!;
        menu.DataContext = vm;
        menu.Placement = PlacementMode.BottomEdgeAlignedLeft;
        menu.Open(ToolsButton);
    }

    /// <summary>「並び替え」：ボタンの下に並び順の一覧を開く（いまの並び順にチェック）</summary>
    private void OnSortClick(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender!;
        var menu = new ContextMenu { Placement = PlacementMode.BottomEdgeAlignedLeft };
        foreach (var (key, label) in MainViewModel.SortOptions)
        {
            var item = new MenuItem { Header = Loc.T(label), ToggleType = MenuItemToggleType.CheckBox, IsChecked = vm.Sort == key };
            item.Click += (_, _) => vm.Sort = key;
            menu.Items.Add(item);
        }
        menu.Open(button);
    }

    /// <summary>「表示」：一覧に出す列のオン・オフ。続けて選べるように、押しても閉じない</summary>
    private void OnColumnsClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { Placement = PlacementMode.BottomEdgeAlignedLeft };
        MenuItem? publisher = null, rating = null, status = null;
        MenuItem Add(string label, Func<bool> get, Action<bool> set)
        {
            var item = new MenuItem { Header = Loc.T(label), ToggleType = MenuItemToggleType.CheckBox, StaysOpenOnClick = true };
            item.Click += (_, _) => { set(!get()); Refresh(); };
            menu.Items.Add(item);
            return item;
        }
        publisher = Add("ColPublisher", () => vm.ShowPublisherColumn, on => vm.ShowPublisherColumn = on);
        rating = Add("ColRating", () => vm.ShowRatingColumn, on => vm.ShowRatingColumn = on);
        status = Add("ColStatus", () => vm.ShowStatusColumn, on => vm.ShowStatusColumn = on);
        // 評価や状態を消すと、メーカーを出せる幅ができることがある
        void Refresh()
        {
            publisher!.IsEnabled = vm.HasRoomForPublisher;
            publisher.IsChecked = vm.ShowPublisherColumn;
            rating!.IsChecked = vm.ShowRatingColumn;
            status!.IsChecked = vm.ShowStatusColumn;
        }
        Refresh();
        menu.Open((Button)sender);
    }

    /// <summary>テレビの画面をクリック：自分のスクショと自動プレビューを切り替える</summary>
    private void OnPreviewClick(object? sender, PointerReleasedEventArgs e) => preview.ToggleOwnShot();

    /// <summary>マニュアルを開く。いま開いているタブ（プレイ／リネーム）に合わせた内容を表示する</summary>
    private void OnHelp(object sender, RoutedEventArgs e) => ShowHelp();

    public void ShowHelp()
    {
        var tab = vm.IsManageMode ? "Rename" : "Play";
        if (helpWindow != null)
        {
            helpWindow.ShowTab(tab);
            helpWindow.Activate();
            return;
        }
        helpWindow = new HelpWindow(tab);
        helpWindow.Closed += (_, _) => helpWindow = null;
        helpWindow.Show(this);
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        // F1でマニュアル（プレイ中のF1はプレイ画面のメニュー）
        if (e.Key == Key.F1)
        {
            ShowHelp();
            e.Handled = true;
        }
    }

    /// <summary>内蔵コアのプレイ画面を開く。同時に動かせるコアは1つなので、開いていれば前に出すだけ</summary>
    private bool OpenPlayWindow(PlayContext context, SessionRequest request)
    {
        if (playWindow != null)
        {
            playWindow.Activate();
            return false;
        }
        // プレビューのコアを止めてから遊ぶ（同時に動かせるコアは1つ）
        preview.Suspend();
        playWindow = new PlayWindow(context, request);
        playWindow.Closed += (_, _) =>
        {
            playWindow = null;
            preview.Resume();
            Activate();
        };
        playWindow.Show();
        return true;
    }

    public void ShowWelcomeIfNeeded()
    {
        if (vm.Settings.FirstRunDone) return;
        vm.Settings.FirstRunDone = true;
        vm.Save();
        // 機種は最初は空なので、最初の1つを好きな名前で作ってもらう
        if (vm.HasNoSystems && vm.Confirm?.Invoke(Loc.T("Welcome")) == true)
            vm.AddSystemCommand.Execute(null);
    }

    private (SystemConfig? config, bool deleted) EditSystem(SystemConfig? config)
    {
        var dlg = new SystemEditWindow(config, BiosCatalog.DirOf(vm.Settings)) { ParentWindow = this };
        var ok = dlg.ShowDialog() == true;
        if (dlg.Deleted) return (null, true);
        return ok ? (dlg.Result, false) : (null, false);
    }

    private void OnPreviewMouseWheel(object? sender, PointerWheelEventArgs e)
    {
        // Mac は Control＋スクロールが画面の拡大に使われるので、⌘＋スクロールでも効くようにする
        if ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) == 0 || e.Delta.Y == 0) return;
        wheel += e.Delta.Y;
        // トラックパッドは細かく届くので、ホイール1段ぶんたまったら動かす
        if (Math.Abs(wheel) >= 1)
        {
            vm.ChangeScale(wheel > 0 ? 120 : -120);
            wheel = 0;
        }
        e.Handled = true;
    }
    private double wheel;

    // ---------- 機種一覧のドラッグ＆ドロップ ----------

    private Point systemDragStart;
    private SystemItem? systemDragItem;
    private bool systemDragging;

    private void OnSystemMouseDown(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(SystemList).Properties.IsLeftButtonPressed) return;
        systemDragStart = e.GetPosition(SystemList);
        systemDragItem = SystemAt(e.Source);
    }

    /// <summary>ドラッグ中は、重ねた機種の位置へその場で動かして見せる</summary>
    private void OnSystemMouseMove(object? sender, PointerEventArgs e)
    {
        if (systemDragItem == null || !e.GetCurrentPoint(SystemList).Properties.IsLeftButtonPressed) return;
        var pos = e.GetPosition(SystemList);
        if (!systemDragging)
        {
            if (Math.Abs(pos.Y - systemDragStart.Y) < 6 && Math.Abs(pos.X - systemDragStart.X) < 6) return;
            systemDragging = true;
            e.Pointer.Capture(SystemList);
            SystemList.Cursor = new Cursor(StandardCursorType.SizeNorthSouth);
        }
        // 端まで持っていったら、一覧を動かす
        if (pos.Y < 24 || pos.Y > SystemList.Bounds.Height - 24)
            if (SystemList.Scroll is { } s) s.Offset = new Vector(s.Offset.X, Math.Clamp(s.Offset.Y + (pos.Y < 24 ? -14 : 14), 0, Math.Max(0, s.Extent.Height - s.Viewport.Height)));
        var target = SystemAt(SystemList.InputHitTest(pos));
        if (target == null || target == systemDragItem) return;
        syncing = true;
        try { vm.MoveSystem(systemDragItem, vm.Systems.IndexOf(target)); }
        finally { syncing = false; }
        SyncSystems();
    }

    private void OnSystemMouseUp(object? sender, PointerReleasedEventArgs e)
    {
        if (systemDragging) e.Pointer.Capture(null);
        EndSystemDrag();
    }

    private void EndSystemDrag()
    {
        systemDragItem = null;
        if (!systemDragging) return;
        systemDragging = false;
        SystemList.Cursor = null;
        vm.SaveSystemOrder();
    }

    private static SystemItem? SystemAt(object? source) =>
        (source as Visual)?.FindAncestorOfType<ListBoxItem>(true)?.DataContext as SystemItem;

    /// <summary>一覧の幅が変わった：狭いときはメーカーの列を隠す（MainViewModel.ShowPublisherColumn）</summary>
    private void OnGameListSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged) vm.ListWidth = e.NewSize.Width;
    }

    /// <summary>評価の星を押した：その数にする。同じ数をもう一度押すと消す</summary>
    private void OnRatingStarClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.DataContext is not GameItem g) return;
        if (!int.TryParse(b.CommandParameter?.ToString(), out var n)) return;
        vm.SetRating(g, g.Rating == n ? 0 : n);
        e.Handled = true;
    }

    private void OnGameDoubleClick(object? sender, TappedEventArgs e)
    {
        var from = e.Source as Visual;
        // 評価の星を続けて押したときや、行の無いところでは、ゲームを起動しない
        if (from?.FindAncestorOfType<Button>(true) != null || from?.FindAncestorOfType<ListBoxItem>(true) == null) return;
        if (vm.SelectedItem != null) vm.LaunchCommand.Execute(null);
    }

    private void OnOfficialSite(object sender, RoutedEventArgs e) => Services.Launcher.OpenUrl(Services.Launcher.OfficialSite);

    private void OnGameKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && vm.SelectedItem != null)
        {
            vm.LaunchCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void RestoreWindowPlacement(AppSettings s)
    {
        if (s.WindowWidth is > 300) Width = s.WindowWidth.Value;
        if (s.WindowHeight is > 200) Height = s.WindowHeight.Value;
        if (s.WindowLeft.HasValue && s.WindowTop.HasValue)
        {
            var at = new PixelPoint((int)s.WindowLeft.Value, (int)s.WindowTop.Value);
            // 画面外に出ていたら位置は復元しない
            if (Screens.All.Any(sc => sc.WorkingArea.Contains(at + new PixelPoint(60, 20))))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Position = at;
            }
            else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        if (s.WindowMaximized) WindowState = WindowState.Maximized;
    }

    // 最大化・全画面にする前の、ふつうの大きさと位置
    private Size normalSize;
    private PixelPoint normalPosition;
    private void RememberBounds()
    {
        if (WindowState != WindowState.Normal || !IsVisible) return;
        normalSize = ClientSize;
        normalPosition = Position;
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        preview.Shutdown();
        playWindow?.Close();
        var s = vm.Settings;
        if (normalSize.Width > 0)
        {
            s.WindowLeft = normalPosition.X;
            s.WindowTop = normalPosition.Y;
            s.WindowWidth = normalSize.Width;
            s.WindowHeight = normalSize.Height;
        }
        s.WindowMaximized = WindowState == WindowState.Maximized;
        vm.Save();
    }
}

// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using JPEmuRenamer.Services;

namespace JPEmuRenamer.Ui;

public enum MessageBoxButton { OK, OKCancel, YesNo }
public enum MessageBoxImage { Information, Question, Warning, Error }
public enum MessageBoxResult { None, OK, Cancel, Yes, No }

/// <summary>終わるまで待つ処理（画面は動いたまま）</summary>
public static class Modal
{
    public static T Wait<T>(Task<T> task)
    {
        if (!task.IsCompleted)
        {
            var frame = new DispatcherFrame();
            task.ContinueWith(_ => frame.Continue = false, TaskScheduler.FromCurrentSynchronizationContext());
            Dispatcher.UIThread.PushFrame(frame);
        }
        return task.GetAwaiter().GetResult();
    }

    public static AppWindow? ActiveWindow
    {
        get
        {
            var all = App.Windows.OfType<AppWindow>().Where(w => w.IsVisible).ToList();
            return all.LastOrDefault(w => w.IsActive) ?? all.LastOrDefault();
        }
    }
}

/// <summary>
/// すべての画面のもと。閉じるまで待つ ShowDialog、Esc で閉じるボタン（IsCancel）、
/// 画面からはみ出さないように収める処理を持つ
/// </summary>
public class AppWindow : Window
{
    protected override Type StyleKeyOverride => typeof(Window);

    /// <summary>親の画面（ShowDialog・Show のときに使う）</summary>
    public AppWindow? ParentWindow { get; set; }

    private bool isDialog;
    private bool? dialogResult;
    public bool? DialogResult
    {
        get => dialogResult;
        set
        {
            dialogResult = value;
            if (isDialog) Close();
        }
    }

    /// <summary>開いたときに、作業領域（メニューバーと Dock を除いた画面）に収めるか</summary>
    protected virtual bool FitsWorkArea => true;

    public AppWindow()
    {
        Opened += (_, _) =>
        {
#if DEVTOOLS
            if (Platform.DevTools.OffScreen) { Position = new PixelPoint(-6000, 100); return; }
#endif
            if (FitsWorkArea) FitToWorkArea();
        };
        AddHandler(KeyDownEvent, (_, e) =>
        {
            // ⌘W で閉じる
            if (OperatingSystem.IsMacOS() && e.Key == Key.W && e.KeyModifiers == KeyModifiers.Meta && !e.Handled)
            {
                e.Handled = true;
                Close();
            }
        });
        AddHandler(Button.ClickEvent, (_, e) =>
        {
            // 押したときの処理が無い「キャンセル」も、画面を閉じる
            if (isDialog && e.Source is Button { IsCancel: true }) Dispatcher.UIThread.Post(() => { if (IsVisible) Close(); });
        }, RoutingStrategies.Bubble, true);
    }

    /// <summary>閉じるまで待つ。DialogResult を返す</summary>
    public bool? ShowDialog()
    {
        var owner = ParentWindow is { IsVisible: true } ? ParentWindow : Modal.ActiveWindow;
        isDialog = true;
        if (owner == null)
        {
            var closed = new TaskCompletionSource<bool>();
            Closed += (_, _) => closed.TrySetResult(true);
            Show();
            Modal.Wait(closed.Task);
        }
        else Modal.Wait(ShowDialog<object?>(owner));
        return dialogResult;
    }

    /// <summary>作業領域（この画面の座標の単位）</summary>
    public (Rect area, double scale) WorkArea()
    {
        var s = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (s == null) return (new Rect(0, 0, 1280, 720), 1);
        // Mac のウィンドウの位置は、画面の細かさ（Retina）に関係なく同じ単位
        double k = OperatingSystem.IsMacOS() ? 1 : s.Scaling;
        return (new Rect(s.WorkingArea.X / k, s.WorkingArea.Y / k, s.WorkingArea.Width / k, s.WorkingArea.Height / k), k);
    }

    /// <summary>ウィンドウが作業領域からはみ出すなら、高さ・幅を縮めて中に入れる</summary>
    public void FitToWorkArea()
    {
        if (WindowState != WindowState.Normal) return;
        var (work, k) = WorkArea();
        var frame = FrameSize ?? ClientSize;
        double chromeH = Math.Max(0, frame.Height - ClientSize.Height), chromeW = Math.Max(0, frame.Width - ClientSize.Width);
        double h = frame.Height, w = frame.Width;
        if (h > work.Height + 0.5)
        {
            if (SizeToContent == SizeToContent.Height) SizeToContent = SizeToContent.Manual;
            Height = work.Height - chromeH;
            h = work.Height;
        }
        if (w > work.Width + 0.5) { Width = work.Width - chromeW; w = work.Width; }
        double left = Position.X / k, top = Position.Y / k;
        double nl = Math.Max(work.Left, Math.Min(left, work.Right - w)), nt = Math.Max(work.Top, Math.Min(top, work.Bottom - h));
        if (Math.Abs(nl - left) > 0.5 || Math.Abs(nt - top) > 0.5) Position = new PixelPoint((int)(nl * k), (int)(nt * k));
    }
}

/// <summary>お知らせ・確認の小さな画面</summary>
public static class MessageBox
{
    public static MessageBoxResult Show(string message, string title, MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage image = MessageBoxImage.Information) =>
        Show(null, message, title, buttons, image);

    public static MessageBoxResult Show(AppWindow? owner, string message, string title, MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage image = MessageBoxImage.Information,
        MessageBoxResult defaultResult = MessageBoxResult.None)
    {
        if (!Dispatcher.UIThread.CheckAccess())
            return Dispatcher.UIThread.Invoke(() => Show(owner, message, title, buttons, image, defaultResult));
        var result = MessageBoxResult.None;
        var w = new AppWindow
        {
            Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, CanMinimize = false, ShowInTaskbar = false,
            MinWidth = 340, MaxWidth = 580, FontSize = 14, ParentWindow = owner,
            WindowStartupLocation = owner != null || Modal.ActiveWindow != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
        };
        w.Bind(TemplatedBackground, Res.Observe("DialogBrush"));
        w.Bind(TemplatedForeground, Res.Observe("TextBrush"));
        w.Bind(TemplatedFont, Res.Observe("UiFont"));

        var (mark, color) = image switch
        {
            MessageBoxImage.Error => ("!", "ErrFgBrush"),
            MessageBoxImage.Warning => ("!", "WarnFgBrush"),
            MessageBoxImage.Question => ("?", "AccentTextBrush"),
            _ => ("i", "AccentTextBrush")
        };
        var badge = new Border
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(17), BorderThickness = new Thickness(2), BorderBrush = Res.Brush(color),
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 16, 0),
            Child = new TextBlock { Text = mark, FontSize = 18, FontWeight = FontWeight.Bold, Foreground = Res.Brush(color), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        DockPanel.SetDock(badge, Dock.Left);
        var text = new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, LineHeight = 22 };
        var body = new DockPanel();
        body.Children.Add(badge);
        body.Children.Add(new ScrollViewer { Content = text, MaxHeight = 460 });

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 10, Margin = new Thickness(0, 22, 0, 0) };
        void Add(string key, MessageBoxResult r, bool main, bool cancel)
        {
            var b = new Button { Content = Loc.T(key), MinWidth = 100, IsDefault = main, IsCancel = cancel };
            if (main) b.Theme = Res.Get<Avalonia.Styling.ControlTheme>("AccentButton");
            b.Click += (_, _) => { result = r; w.Close(); };
            row.Children.Add(b);
        }
        switch (buttons)
        {
            case MessageBoxButton.YesNo:
                // 「いいえ」を勧めるときは、Enter でも「いいえ」になるようにする
                bool no = defaultResult == MessageBoxResult.No;
                Add("No", MessageBoxResult.No, no, true); Add("Yes", MessageBoxResult.Yes, !no, false); break;
            case MessageBoxButton.OKCancel: Add("Cancel", MessageBoxResult.Cancel, false, true); Add("Ok", MessageBoxResult.OK, true, false); break;
            default: Add("Ok", MessageBoxResult.OK, true, true); break;
        }
        w.Content = new StackPanel { Margin = new Thickness(24, 22, 24, 20), Children = { body, row } };
        w.ShowDialog();
        return result != MessageBoxResult.None ? result : buttons switch
        {
            MessageBoxButton.YesNo => MessageBoxResult.No, MessageBoxButton.OKCancel => MessageBoxResult.Cancel, _ => MessageBoxResult.OK
        };
    }

    private static readonly AvaloniaProperty TemplatedBackground = Window.BackgroundProperty, TemplatedForeground = Window.ForegroundProperty, TemplatedFont = Window.FontFamilyProperty;
}

/// <summary>テーマの色や字体を、コードから使う</summary>
public static class Res
{
    public static T? Get<T>(string key) where T : class =>
        Application.Current != null && Application.Current.TryGetResource(key, null, out var v) ? v as T : null;
    public static object? Find(string key) => Application.Current != null && Application.Current.TryGetResource(key, null, out var v) ? v : null;
    public static IBrush? Brush(string key) => Get<IBrush>(key);
    public static IObservable<object?> Observe(string key) => Application.Current!.GetResourceObservable(key);
    public static FontFamily Font(string key) => Get<FontFamily>(key) ?? FontFamily.Default;
    /// <summary>テーマを替えたら色も替わるように結ぶ</summary>
    public static void SetResourceReference(this AvaloniaObject o, AvaloniaProperty property, string key) => o.Bind(property, Observe(key));
}

// ---------- ファイル・フォルダを選ぶ画面 ----------

public abstract class FilePicker
{
    public string FileName { get; set; } = "";
    public string InitialDirectory { get; set; } = "";
    /// <summary>「説明|*.a;*.b|説明|*.*」の形</summary>
    public string Filter { get; set; } = "";

    protected List<FilePickerFileType> Types()
    {
        var parts = Filter.Split('|');
        var list = new List<FilePickerFileType>();
        for (int i = 0; i + 1 < parts.Length; i += 2)
        {
            var patterns = parts[i + 1].Split(';').Select(p => p == "*.*" ? "*" : p).ToList();
            // Mac は大文字・小文字と、種類（UTI）を区別するので、両方を渡す
            list.Add(new FilePickerFileType(parts[i])
            {
                Patterns = patterns.Concat(patterns.Select(p => p.ToUpperInvariant())).Distinct().ToList(),
                AppleUniformTypeIdentifiers = patterns.Contains("*") ? new[] { "public.item", "public.data" } : null
            });
        }
        return list;
    }

    protected async Task<IStorageFolder?> Start(IStorageProvider sp)
    {
        try { return Directory.Exists(InitialDirectory) ? await sp.TryGetFolderFromPathAsync(InitialDirectory) : null; }
        catch { return null; }
    }

    protected static string PathOf(IStorageItem i) => Storage.Nfc(i.TryGetLocalPath() ?? i.Path.LocalPath);
}

public sealed class OpenFileDialog : FilePicker
{
    public bool? ShowDialog(AppWindow owner)
    {
        var sp = owner.StorageProvider;
        async Task<string?> Pick()
        {
            // .app（アプリ）も選べるよう、Mac では種類で絞らない
            var r = await sp.OpenFilePickerAsync(new FilePickerOpenOptions { SuggestedStartLocation = await Start(sp), FileTypeFilter = Types() });
            return r.Count > 0 ? PathOf(r[0]) : null;
        }
        if (Modal.Wait(Pick()) is not string path) return false;
        FileName = path;
        return true;
    }
}

public sealed class SaveFileDialog : FilePicker
{
    public bool? ShowDialog(AppWindow owner)
    {
        var sp = owner.StorageProvider;
        async Task<string?> Pick()
        {
            var r = await sp.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                SuggestedStartLocation = await Start(sp), SuggestedFileName = FileName, FileTypeChoices = Types(), ShowOverwritePrompt = true,
                DefaultExtension = System.IO.Path.GetExtension(FileName).TrimStart('.')
            });
            return r != null ? PathOf(r) : null;
        }
        if (Modal.Wait(Pick()) is not string path) return false;
        FileName = path;
        return true;
    }
}

public sealed class OpenFolderDialog : FilePicker
{
    public bool Multiselect { get; set; }
    public string FolderName => FolderNames.Length > 0 ? FolderNames[0] : "";
    public string[] FolderNames { get; private set; } = Array.Empty<string>();

    public bool? ShowDialog(AppWindow owner)
    {
        var sp = owner.StorageProvider;
        async Task<string[]> Pick()
        {
            var r = await sp.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = Multiselect, SuggestedStartLocation = await Start(sp) });
            return r.Select(PathOf).Select(System.IO.Path.TrimEndingDirectorySeparator).ToArray();
        }
        FolderNames = Modal.Wait(Pick());
        return FolderNames.Length > 0;
    }
}

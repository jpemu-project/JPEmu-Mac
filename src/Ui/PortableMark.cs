// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using JPEmuRenamer.Services;

namespace JPEmuRenamer.Ui;

/// <summary>
/// パス欄の下に出す「フォルダごと持ち運べるか」の印（欄が空なら出さない）。
/// Mac では、アプリの隣の data フォルダに保存しているとき（持ち運び用）だけ出す
/// </summary>
public sealed class PortableMark : TextBlock
{
    protected override Type StyleKeyOverride => typeof(TextBlock);

    public static readonly StyledProperty<string?> PathProperty = AvaloniaProperty.Register<PortableMark, string?>(nameof(Path), "");
    public string? Path { get => GetValue(PathProperty); set => SetValue(PathProperty, value); }

    /// <summary>「;」で区切って複数のフォルダを書ける欄か</summary>
    public bool IsList { get; set; }

    /// <summary>くぼんだ面（濃い色のことがある）の上に置くか。文字の色を、その面で読める色にする</summary>
    public bool OnWell { get; set; }

    static PortableMark() => PathProperty.Changed.AddClassHandler<PortableMark>((m, _) => m.Update());

    public PortableMark()
    {
        FontSize = 12;
        TextWrapping = TextWrapping.Wrap;
        Margin = new Thickness(0, 4, 0, 0);
        IsVisible = false;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Loc.Instance.PropertyChanged += OnLanguageChanged;
        Update();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Loc.Instance.PropertyChanged -= OnLanguageChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e) => Update();

    private IDisposable? color;

    private void Update()
    {
        var text = Path ?? "";
        var paths = (IsList ? text.Split(';') : new[] { text })
            .Select(p => p.Trim().Trim('"')).Where(p => p.Length > 0).ToList();
        if (paths.Count == 0 || !Storage.IsPortableData)
        {
            IsVisible = false;
            return;
        }
        int outside = paths.Count(p => !Storage.IsPortable(p));
        Text = outside == 0 ? Loc.T("PortableOk")
             : paths.Count == 1 ? Loc.T("PortableNg")
             : Loc.F("PortableSome", paths.Count, outside);
        color?.Dispose();
        color = this.Bind(ForegroundProperty, Res.Observe(outside == 0 ? (OnWell ? "WellOkBrush" : "OkFgBrush") : OnWell ? "WellWarnBrush" : "WarnFgBrush"));
        IsVisible = true;
    }
}

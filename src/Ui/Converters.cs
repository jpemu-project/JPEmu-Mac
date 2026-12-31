// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace JPEmuRenamer.Ui;

/// <summary>値と ConverterParameter が等しいかどうか（RadioButton の切り替えに使う）</summary>
public sealed class EqualsConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Equals(value?.ToString(), parameter?.ToString());
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? parameter?.ToString() ?? "" : BindingOperations.DoNothing;
}

public static class BrushUtil
{
    public static IBrush FromHex(string? hex, string fallback = "#9AA3B2") =>
        new SolidColorBrush(Color.TryParse(string.IsNullOrWhiteSpace(hex) ? fallback : hex, out var c) ? c : Color.Parse(fallback)).ToImmutable();

    /// <summary>自作アイコン画像を読み込む（ファイルをロックしないようメモリに読み込む）</summary>
    public static IImage? LoadImage(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            using var fs = File.OpenRead(path);
            return Bitmap.DecodeToWidth(fs, 128);
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>評価の星：値（0〜3）が ConverterParameter（1〜3）以上なら塗った星</summary>
public sealed class StarOnConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is int v && int.TryParse(parameter?.ToString(), out var n) && v >= n;
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => BindingOperations.DoNothing;
}

/// <summary>状態（StatusKey）と同じ名前のクラスを付ける。色分けは Theme.axaml で行う</summary>
public static class StateClass
{
    private static readonly string[] All = { "Match", "NameDiff", "Duplicate", "NotInDat", "Missing" };

    public static readonly AttachedProperty<string?> KeyProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("Key", typeof(StateClass));
    public static string? GetKey(Control c) => c.GetValue(KeyProperty);
    public static void SetKey(Control c, string? v) => c.SetValue(KeyProperty, v);

    static StateClass() => KeyProperty.Changed.AddClassHandler<Control>((c, e) =>
    {
        foreach (var k in All) c.Classes.Set(k, k == e.NewValue as string);
    });
}

/// <summary>一覧の列の幅。見出しと行で同じ幅にするため、1か所に置く</summary>
public sealed class ListColumns : INotifyPropertyChanged
{
    public static ListColumns Instance { get; } = new();
    public event PropertyChangedEventHandler? PropertyChanged;
    private readonly Dictionary<string, GridLength> widths = new()
    {
        ["Publisher"] = new(0.3, GridUnitType.Star), ["Rating"] = new(84), ["Status"] = new(88),
        ["RStatus"] = new(100), ["RCurrent"] = new(2, GridUnitType.Star), ["RTarget"] = new(2, GridUnitType.Star),
        ["RCrc"] = new(90), ["RSize"] = new(80), ["RFormat"] = new(64)
    };

    private GridLength Get(string key) => widths[key];
    private void Set(string key, GridLength v)
    {
        if (widths[key] == v) return;
        widths[key] = v;
        Raise(key);
    }
    private void Raise(string key) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(key));

    private double publisherMin = 96;
    private bool showPublisher = true, showRating = true, showStatus = true;
    public GridLength Publisher { get => Get(nameof(Publisher)); set => Set(nameof(Publisher), value); }
    public double PublisherMin { get => publisherMin; set { publisherMin = value; Raise(nameof(PublisherMin)); } }
    public bool ShowPublisher { get => showPublisher; set { showPublisher = value; Raise(nameof(ShowPublisher)); } }
    public GridLength Rating { get => Get(nameof(Rating)); set => Set(nameof(Rating), value); }
    public bool ShowRating { get => showRating; set { showRating = value; Raise(nameof(ShowRating)); } }
    public bool ShowStatus { get => showStatus; set { showStatus = value; Raise(nameof(ShowStatus)); } }
    public GridLength Status { get => Get(nameof(Status)); set => Set(nameof(Status), value); }
    // リネーム画面の表
    public GridLength RStatus { get => Get(nameof(RStatus)); set => Set(nameof(RStatus), value); }
    public GridLength RCurrent { get => Get(nameof(RCurrent)); set => Set(nameof(RCurrent), value); }
    public GridLength RTarget { get => Get(nameof(RTarget)); set => Set(nameof(RTarget), value); }
    public GridLength RCrc { get => Get(nameof(RCrc)); set => Set(nameof(RCrc), value); }
    public GridLength RSize { get => Get(nameof(RSize)); set => Set(nameof(RSize), value); }
    public GridLength RFormat { get => Get(nameof(RFormat)); set => Set(nameof(RFormat), value); }
}

/// <summary>ShadowScroll の広げ方：スクロールバーが出ているときは、下へは広げない</summary>
public static class ShadowScroll
{
    public static readonly IValueConverter Margin = new FuncValueConverter<bool, Thickness>(bar => new Thickness(-18, 0, -18, bar ? 0 : -12));
}

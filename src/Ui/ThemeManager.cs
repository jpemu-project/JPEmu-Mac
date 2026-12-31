// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;

namespace JPEmuRenamer.Ui;

/// <summary>テーマの色と部品の絵を切り替える。色は DynamicResource で参照しているので、開いている画面もその場で変わる</summary>
public static class ThemeManager
{
    // 設定ファイルに書く名前。Light・Dark・Aqua・Metal は、前の版から変えない
    public const string Light = "Light";
    public const string Dark = "Dark";
    public const string Aqua = "Aqua";
    public const string Metal = "Metal";
    public const string BitterChoco = "BitterChoco";
    public const string StrawberryChoco = "StrawberryChoco";
    public const string ChinaRed = "ChinaRed";

    /// <summary>設定に書いてある名前を、いまのテーマに直す。無くなったテーマは近いものへ、知らない名前は Light へ</summary>
    public static string Normalize(string? theme) => theme switch
    {
        Dark or Aqua or Metal or BitterChoco or StrawberryChoco or ChinaRed => theme,
        "Chic" or "Classic" => BitterChoco,
        "Pink" => StrawberryChoco,
        _ => Light
    };

    /// <summary>テーマが変わった（DynamicResource で追えない、描いた絵を作り直すため）</summary>
    public static event Action? Changed;

    /// <summary>いまのテーマの、機種アイコンの水玉の色</summary>
    public static (Color from, Color to) AccentColors =>
        Res.Find("OrbFromColor") is Color f && Res.Find("OrbToColor") is Color t
            ? (f, t) : (Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0xC9, 0xCE, 0xD6));

    public static void Apply(string theme)
    {
        var app = Application.Current;
        if (app == null) return;
        var colors = (ResourceDictionary)AvaloniaXamlLoader.Load(new Uri($"avares://JPEmuMac/Ui/Colors.{Normalize(theme)}.axaml"));
        SkinSlice.ClearCache();
        // App.axaml の MergedDictionaries の先頭が色の辞書
        app.Resources.MergedDictionaries[0] = colors;
        // 自分で書いていない部品（文字を選ぶメニューなど）の明暗も合わせる
        app.RequestedThemeVariant = Res.Find("DialogBrush") is ISolidColorBrush { Color: var c } && c.R * 0.299 + c.G * 0.587 + c.B * 0.114 < 128
            ? ThemeVariant.Dark : ThemeVariant.Light;
        Changed?.Invoke();
    }
}

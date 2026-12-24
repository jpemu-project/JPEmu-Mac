// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;
using JPEmuRenamer.Services;

namespace JPEmuRenamer.Ui;

/// <summary>テーマ（ライト／ダーク／アクア／メタル／ピンク／シック／クラシック）の色を切り替える。色は DynamicResource で参照しているので、開いている画面もその場で変わる</summary>
public static class ThemeManager
{
    public const string Light = "Light";
    public const string Dark = "Dark";
    public const string Aqua = "Aqua";
    public const string Metal = "Metal";
    public const string Pink = "Pink";
    public const string Chic = "Chic";
    public const string Classic = "Classic";
    public static readonly string[] All = { Light, Dark, Aqua, Metal, Pink, Chic, Classic };

    /// <summary>テーマが変わった（DynamicResource で追えない、描いた絵を作り直すため）</summary>
    public static event Action? Changed;

    /// <summary>いまのテーマの、機種アイコンの水玉の色。
    /// OrbFromColor・OrbToColor があればそれを使い（アクセントが光沢のある多段のグラデーションのテーマ）、
    /// 無ければ選んだボタンのグラデーションの、始まりと終わり</summary>
    public static (Color from, Color to) AccentColors
    {
        get
        {
            if (Res.Find("OrbFromColor") is Color f && Res.Find("OrbToColor") is Color t) return (f, t);
            if (Res.Find("AccentBrush") is IGradientBrush { GradientStops.Count: > 0 } b)
                return (b.GradientStops[0].Color, b.GradientStops[^1].Color);
            return (Color.FromRgb(0x22, 0xB8, 0xCF), Color.FromRgb(0x3D, 0xD6, 0xA0));
        }
    }

    /// <summary>機種アイコンの水玉の仕上げ（"Chrome" ならクロームのリングを付ける。無ければふつうの水玉）</summary>
    public static string OrbStyle => Res.Find("OrbStyle") as string ?? "";

    public static void Apply(string theme)
    {
        var app = Application.Current;
        if (app == null) return;
        var name = All.Contains(theme) ? theme : Light;
        var colors = (ResourceDictionary)AvaloniaXamlLoader.Load(new Uri($"avares://JPEmuMac/Ui/Colors.{name}.axaml"));
        // App.axaml の MergedDictionaries の先頭が色の辞書
        app.Resources.MergedDictionaries[0] = colors;
        // 自分で書いていない部品（文字を選ぶメニューなど）の明暗も合わせる
        app.RequestedThemeVariant = Res.Find("BgBrush") is ISolidColorBrush { Color: var c } && c.R * 0.299 + c.G * 0.587 + c.B * 0.114 < 128
            ? ThemeVariant.Dark : ThemeVariant.Light;
        Changed?.Invoke();
    }

    /// <summary>
    /// 言語に合わせた字体。先に書いたものから、入っているものを使う（Mac の字体 → Windows の字体の順）。
    /// ゲームの題名は日本語なので、どの言語でも、無い字は日本語の字体で補う（中国語の字の形にならないように）
    /// </summary>
    public static void ApplyFont(string language)
    {
        var app = Application.Current;
        if (app == null) return;
        const string ja = "Hiragino Sans, Yu Gothic UI, Meiryo UI";
        const string latin = "Helvetica Neue, Segoe UI";
        app.Resources["UiFont"] = new FontFamily(language switch
        {
            "ja" => ja,
            "zh" or "zh-Hans" or "zh-CN" => "PingFang SC, Microsoft YaHei UI, " + ja,
            "zh-Hant" or "zh-TW" => "PingFang TC, Microsoft JhengHei UI, " + ja,
            "ko" => "Apple SD Gothic Neo, Malgun Gothic, " + ja,
            "th" => "Thonburi, Leelawadee UI, " + latin + ", " + ja,
            "hi" => "Kohinoor Devanagari, Nirmala UI, " + latin + ", " + ja,
            "ar" => "Geeza Pro, " + latin + ", " + ja,
            _ => latin + ", " + ja
        });
        app.Resources["MonoFont"] = new FontFamily("Menlo, Consolas, " + ja);
        // 文字の欄を右クリックしたときのメニュー
        app.Resources["StringTextFlyoutCutText"] = Loc.T("EditCut");
        app.Resources["StringTextFlyoutCopyText"] = Loc.T("EditCopy");
        app.Resources["StringTextFlyoutPasteText"] = Loc.T("EditPaste");
    }
}

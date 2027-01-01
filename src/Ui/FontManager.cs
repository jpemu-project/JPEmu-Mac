// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Media;
using JPEmuRenamer.Services;

namespace JPEmuRenamer.Ui;

/// <summary>
/// 画面の文字のフォントを切り替える。画面は DynamicResource（UiFont）で参照しているので、開いている画面もその場で変わる。
/// 標準のほかはアプリに入れたフォント（どれも SIL OFL。ライセンスは Assets/Fonts/OFL-*.txt）
/// </summary>
public static class FontManager
{
    /// <summary>選べるフォント（設定に残すキー、フォントの名前、見せる名前の文言のキー）。先頭が標準</summary>
    public static readonly (string key, string family, string label)[] Fonts =
    {
        ("", "", "FontStandard"),
        ("ZenMaru", "Zen Maru Gothic", "FontSoft"),
        ("MPlusRounded", Rounded, "FontClean"),
        ("HachiMaru", "Hachi Maru Pop", "FontCute"),
        ("DotGothic", "DotGothic16", "FontPixel")
    };

    private const string Rounded = "Rounded Mplus 1c";
    /// <summary>
    /// アプリに入れたフォントの場所。フォントごとにフォルダ（名前はキーと同じ）を分ける。
    /// 同じフォルダに置くと、無い字が、指定した順ではなく、そのフォルダのほかのフォント（ロゴの筆記体など）で補われる
    /// </summary>
    private static string Embedded(string key) => $"avares://JPEmuMac/Assets/Fonts/{key}#{Fonts.First(f => f.key == key).family}";
    /// <summary>
    /// ヨーロッパの言語とベトナム語の字（ł ş đ ơ ề など）が無いフォントでは、いつも M PLUS Rounded で補う。
    /// 指定しないと、パソコンの日本語の字体が先に選ばれ、1つの単語の中で字体が混ざる
    /// </summary>
    public static FontFallback LatinFallback =>
        new() { FontFamily = new FontFamily(Embedded("MPlusRounded")), UnicodeRange = UnicodeRange.Parse("U+00C0-024F, U+1E00-1EFF") };

    private const string Japanese = "Hiragino Sans, Yu Gothic UI, Meiryo UI";
    private const string Latin = "Helvetica Neue, Segoe UI";
    private static string current = "";

    /// <summary>フォントが変わった（文字の幅から決めている列の幅を計算し直すため）</summary>
    public static event Action? Changed;

    /// <summary>
    /// 標準のフォント。言語に合わせて、先に書いたものから、入っているものを使う（Mac の字体 → Windows の字体の順）。
    /// ゲームの題名は日本語なので、どの言語でも、無い字は日本語の字体で補う（中国語の字の形にならないように）
    /// </summary>
    private static string Standard(string language) => language switch
    {
        "ja" => Japanese,
        "zh" or "zh-Hans" or "zh-CN" => "PingFang SC, Microsoft YaHei UI, " + Japanese,
        "zh-Hant" or "zh-TW" => "PingFang TC, Microsoft JhengHei UI, " + Japanese,
        "ko" => "Apple SD Gothic Neo, Malgun Gothic, " + Japanese,
        "th" => "Thonburi, Leelawadee UI, " + Latin + ", " + Japanese,
        "hi" => "Kohinoor Devanagari, Nirmala UI, " + Latin + ", " + Japanese,
        "ar" => "Geeza Pro, " + Latin + ", " + Japanese,
        _ => Latin + ", " + Japanese
    };

    /// <summary>
    /// キーに合うフォント。知らないキーは標準。
    /// 入っていない文字は、M PLUS Rounded（ヨーロッパの言語やベトナム語の文字も持っている）、標準の順で補う
    /// </summary>
    public static FontFamily Get(string? key)
    {
        var name = Fonts.FirstOrDefault(f => f.key == key).family;
        var standard = Standard(Loc.Instance.Language);
        return new FontFamily(string.IsNullOrEmpty(name) ? standard : Embedded(key!) + (name == Rounded ? "" : ", " + Embedded("MPlusRounded")) + ", " + standard);
    }

    public static void Apply(string? key)
    {
        current = key ?? "";
        ApplyLanguage();
    }

    /// <summary>言語が変わったとき、選んでいるフォントのまま、補う字体をその言語に合わせる</summary>
    public static void ApplyLanguage()
    {
        if (Application.Current is { } app) SetResources(app);
        Changed?.Invoke();
    }

    private static void SetResources(Application app)
    {
        app.Resources["UiFont"] = Get(current);
        app.Resources["MonoFont"] = new FontFamily("Menlo, Consolas, " + Japanese);
        // 文字の欄を右クリックしたときのメニュー
        app.Resources["StringTextFlyoutCutText"] = Loc.T("EditCut");
        app.Resources["StringTextFlyoutCopyText"] = Loc.T("EditCopy");
        app.Resources["StringTextFlyoutPasteText"] = Loc.T("EditPaste");
    }
}

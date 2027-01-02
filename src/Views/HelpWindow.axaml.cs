// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.RegularExpressions;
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
using JPEmuRenamer.Services;
using JPEmuRenamer.Ui;

namespace JPEmuRenamer.Views;

/// <summary>マニュアル。「ゲームの遊び方」と「リネーム」を切り替え、左の目次から各項目へ移動できる</summary>
public partial class HelpWindow : AppWindow
{
    /// <summary>
    /// 「開発支援」で開く寄付ページ（Ko-fi。支払いは Stripe）。空にするとボタンを押せなくなる。
    /// GitHub Sponsors（https://github.com/sponsors/jpemu-project）は承認待ちの間、ログインしていない人には
    /// プロフィールへ転送されて寄付できないため、承認されるまでは Ko-fi にする
    /// </summary>
    private const string SupportUrl = "https://ko-fi.com/jpemu";

    /// <summary>今の版（例：2.2.4）。csproj の Version から入る</summary>
    public static string AppVersion { get; } = typeof(HelpWindow).Assembly.GetName().Version?.ToString(3) ?? "";

    public HelpWindow(string tab = "Play")
    {
        InitializeComponent();
        SupportButton.IsEnabled = SupportUrl.Length > 0;
        if (tab == "Rename") RenameTab.IsChecked = true;
        else PlayTab.IsChecked = true;
    }

    /// <summary>開いている画面に合わせて、遊び方かリネームのどちらかを表示する</summary>
    public void ShowTab(string tab)
    {
        if (tab == "Rename") RenameTab.IsChecked = true;
        else PlayTab.IsChecked = true;
    }

    private void OnTabChecked(object sender, RoutedEventArgs e)
    {
        if ((sender as RadioButton)?.IsChecked != true) return;
        var lang = Loc.Instance.Language;
        VersionLink.Content = Loc.F("HelpVersion", AppVersion);
        Render(RenameTab.IsChecked == true ? HelpContent.Rename(lang) : HelpContent.Play(lang));
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnOfficialSite(object sender, RoutedEventArgs e) => Services.Launcher.OpenUrl(Services.Launcher.OfficialSite);

    private void OnSupport(object sender, RoutedEventArgs e)
    {
        if (SupportUrl.Length == 0) return;
        Services.Launcher.OpenUrl(SupportUrl);
    }

    // ---------- 表示 ----------

    /// <summary>
    /// 色をテーマに結ぶ。この窓は開いたまま設定でテーマを変えられるので、色を一度だけ読むと、古い色が残って字が読めなくなる。
    /// 部品のほうから色をたどるので、目次と本文を作り直したとき、前の部品は残らない
    /// </summary>
    private static T Paint<T>(T o, AvaloniaProperty property, string key) where T : StyledElement
    {
        o.Bind(property, o.GetResourceObservable(key));
        return o;
    }

    private void Render(string source)
    {
        Body.Children.Clear();
        TocPanel.Children.Clear();
        Viewer.Offset = default;

        Grid? table = null;
        int columns = 0, tableRow = 0;

        foreach (var raw in source.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (!line.StartsWith("|")) table = null;
            if (line.Length == 0) continue;

            if (line.StartsWith("# "))
            {
                var p = Paint(new Border
                {
                    BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 0, 0, 6),
                    Margin = new Thickness(0, Body.Children.Count == 0 ? 0 : 30, 0, 8),
                    Child = new SelectableTextBlock { Text = line[2..], FontSize = 23, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap }
                }, Border.BorderBrushProperty, "LineBrush");
                Body.Children.Add(p);
                AddToc(line[2..], p, false);
            }
            else if (line.StartsWith("## "))
            {
                var p = new SelectableTextBlock { Text = line[3..], FontSize = 17.5, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 18, 0, 4) };
                Body.Children.Add(p);
                AddToc(line[3..], p, true);
            }
            else if (line.StartsWith("- "))
            {
                var item = new Grid { ColumnDefinitions = new ColumnDefinitions("22,*"), Margin = new Thickness(0, 2, 0, 2) };
                item.Children.Add(new TextBlock { Text = "•", HorizontalAlignment = HorizontalAlignment.Center, LineHeight = 25 });
                var t = Paragraph(line[2..]);
                Grid.SetColumn(t, 1);
                item.Children.Add(t);
                Body.Children.Add(item);
            }
            else if (line.StartsWith("|"))
            {
                var cells = line.Trim('|').Split('|').Select(c => c.Trim()).ToList();
                bool header = table == null;
                if (table == null)
                {
                    table = new Grid();
                    columns = cells.Count;
                    tableRow = 0;
                    // 最後の列（説明）を広く、最初の列（項目名）は狭めにする
                    for (int i = 0; i < columns; i++)
                    {
                        double w = i == columns - 1 ? (columns == 2 ? 1.6 : 1.2) : (i == 0 ? 0.8 : 0.6);
                        table.ColumnDefinitions.Add(new ColumnDefinition(w, GridUnitType.Star));
                    }
                    Body.Children.Add(Paint(new Border { Child = table, BorderThickness = new Thickness(1), Margin = new Thickness(0, 8, 0, 12) }, Border.BorderBrushProperty, "LineBrush"));
                }
                table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                for (int i = 0; i < Math.Min(columns, cells.Count); i++)
                {
                    var t = Paragraph(cells[i]);
                    if (header) t.FontWeight = FontWeight.SemiBold;
                    var cell = new Border
                    {
                        Child = t, Padding = new Thickness(10, 6, 10, 6), BorderThickness = new Thickness(0, 0, 1, 1)
                    };
                    Paint(cell, Border.BorderBrushProperty, "LineBrush");
                    Paint(cell, Border.BackgroundProperty, header ? "Panel3Brush" : tableRow % 2 == 0 ? "Panel2Brush" : "PanelBrush");
                    Grid.SetRow(cell, tableRow);
                    Grid.SetColumn(cell, i);
                    table.Children.Add(cell);
                }
                tableRow++;
            }
            else if (line.StartsWith("> "))
            {
                var t = Paragraph(line[2..]);
                Paint(t, TextBlock.ForegroundProperty, "SubBrush");
                var note = new Border
                {
                    Child = t, BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 8, 0, 10)
                };
                Paint(note, Border.BackgroundProperty, "Panel2Brush");
                Body.Children.Add(Paint(note, Border.BorderBrushProperty, "AccentTextBrush"));
            }
            else
            {
                var t = Paragraph(line);
                t.Margin = new Thickness(0, 4, 0, 6);
                Body.Children.Add(t);
            }
        }
    }

    /// <summary>**太字** と `キー` を読み取って文字を並べる</summary>
    private static SelectableTextBlock Paragraph(string text)
    {
        var t = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 25 };
        foreach (var part in Regex.Split(text, @"(\*\*[^*]+\*\*|`[^`]+`)"))
        {
            if (part.Length == 0) continue;
            if (part.StartsWith("**") && part.EndsWith("**") && part.Length > 4)
                t.Inlines!.Add(new Run(part[2..^2]) { FontWeight = FontWeight.Bold });
            else if (part.StartsWith('`') && part.EndsWith('`') && part.Length > 2)
                // キーやファイル名は、地の色と字体を変えて目立たせる
                t.Inlines!.Add(Paint(Paint(new Run("\u2009" + part[1..^1] + "\u2009") { FontFamily = Res.Font("MonoFont"), FontSize = 13 },
                    TextElement.BackgroundProperty, "Panel3Brush"), TextElement.ForegroundProperty, "TextBrush"));
            else
                t.Inlines!.Add(new Run(part));
        }
        return t;
    }

    private void AddToc(string text, Control target, bool sub)
    {
        // 目次は左寄せで並べる（ボタンの見た目は中央寄せなので、文字と枠で作る）
        var item = new Border
        {
            Child = Paint(new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                FontSize = sub ? 13 : 14,
                FontWeight = sub ? FontWeight.Normal : FontWeight.SemiBold
            }, TextBlock.ForegroundProperty, sub ? "SubBrush" : "TextBrush"),
            Background = Brushes.Transparent,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(sub ? 22 : 10, 5, 8, 5),
            Margin = new Thickness(0, sub ? 0 : 8, 0, 0),
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        item.PointerEntered += (_, _) => item.Background = Res.Brush("Panel3Brush");
        item.PointerExited += (_, _) => item.Background = Brushes.Transparent;
        item.PointerReleased += (_, _) =>
        {
            // その見出しが、いちばん上に来るところまで動かす
            if (target.TranslatePoint(new Point(0, 0), Body) is Point p) Viewer.Offset = new Vector(0, Math.Max(0, p.Y));
        };
        TocPanel.Children.Add(item);
    }
}

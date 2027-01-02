// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace JPEmuRenamer.Ui;

/// <summary>
/// ボタンを横に並べ、幅いっぱいに分ける。全部が入るなら同じ幅、入らないボタンがあれば、文字の長さに合わせて分ける
/// （それでも足りない分は、中身の ShrinkToFit が文字を縮める）
/// </summary>
public sealed class FitRow : Panel
{
    private double[] needs = [];

    /// <summary>それぞれの幅。needs は、縮めないときに要る幅</summary>
    public static double[] Split(double width, double[] needs)
    {
        double same = width / Math.Max(1, needs.Length), sum = needs.Sum();
        return needs.All(n => n + 2 <= same) || sum <= 0 ? needs.Select(_ => same).ToArray() : needs.Select(n => width * n / sum).ToArray();
    }

    protected override Size MeasureOverride(Size available)
    {
        foreach (var c in Children) c.Measure(new Size(double.PositiveInfinity, available.Height));
        needs = Children.Select(c => c.DesiredSize.Width).ToArray();
        if (!double.IsInfinity(available.Width))
        {
            var widths = Split(available.Width, needs);
            for (int i = 0; i < widths.Length; i++) Children[i].Measure(new Size(widths[i], available.Height));
        }
        return new Size(Math.Min(available.Width, needs.Sum()), Children.Select(c => c.DesiredSize.Height).DefaultIfEmpty().Max());
    }

    protected override Size ArrangeOverride(Size size)
    {
        var widths = Split(size.Width, needs);
        double x = 0;
        for (int i = 0; i < widths.Length; x += widths[i++]) Children[i].Arrange(new Rect(x, 0, widths[i], size.Height));
        return size;
    }
}

/// <summary>
/// 左に説明、右にボタンの並び（子は、この順に2つ）。説明に残る幅が MinText より狭くなるときは、説明を上の段に移す。
/// 横に並べたままだと、説明が1文字ずつ折り返して縦に伸び、上の一覧を押しつぶす
/// </summary>
public sealed class TextAndButtons : Panel
{
    public double MinText { get; set; } = 180;

    private const double Gap = 8;
    private bool stacked;

    protected override Size MeasureOverride(Size available)
    {
        Control text = Children[0], buttons = Children[1];
        buttons.Measure(Size.Infinity);
        double rest = available.Width - buttons.DesiredSize.Width;
        stacked = rest < MinText;
        if (stacked) buttons.Measure(new Size(available.Width, double.PositiveInfinity));
        text.Measure(new Size(stacked ? available.Width : rest, double.PositiveInfinity));
        Size t = text.DesiredSize, b = buttons.DesiredSize;
        return stacked ? new Size(Math.Max(t.Width, b.Width), t.Height + Gap + b.Height) : new Size(t.Width + b.Width, Math.Max(t.Height, b.Height));
    }

    protected override Size ArrangeOverride(Size size)
    {
        Control text = Children[0], buttons = Children[1];
        double w = Math.Min(size.Width, buttons.DesiredSize.Width), top = stacked ? text.DesiredSize.Height + Gap : 0;
        text.Arrange(new Rect(0, 0, stacked ? size.Width : size.Width - w, stacked ? text.DesiredSize.Height : size.Height));
        buttons.Arrange(new Rect(size.Width - w, top, w, Math.Max(0, size.Height - top)));
        return size;
    }
}

/// <summary>
/// 中身（文字）が幅に入りきらないときだけ、入る大きさまで縮める。MinScale より小さくはしない
/// （それでも入らなければ、中身の「…」や折り返しに任せる）。フォントや文字サイズが変わっても、その場で決め直す
/// </summary>
public sealed class ShrinkToFit : Decorator
{
    public double MinScale { get; set; } = 0.7;

    /// <summary>幅は整数に丸められるので、ぴったりだと足りずに「…」になる。その分の余裕</summary>
    private const double Slack = 2;

    private double scale = 1;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ChildProperty) return;
        if (change.OldValue is TextBlock old) old.PropertyChanged -= OnTextChanged;
        if (change.NewValue is TextBlock text) text.PropertyChanged += OnTextChanged;
    }

    /// <summary>
    /// 開いたまま言語やフォントが変わると、中の文字だけが測り直され、外側は前の文字の幅のまま残る。
    /// 並び（FitRow）まで、幅を決め直させる
    /// </summary>
    private void OnTextChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != TextBlock.TextProperty && e.Property != TextBlock.FontFamilyProperty
            && e.Property != TextBlock.FontSizeProperty && e.Property != TextBlock.FontWeightProperty) return;
        InvalidateMeasure();
        var row = this.FindAncestorOfType<FitRow>();
        foreach (var outer in this.GetVisualAncestors().OfType<Control>())
        {
            outer.InvalidateMeasure();
            if (row != null ? outer == row : outer is Panel) break;
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child == null) return default;
        Child.Measure(Size.Infinity);
        var need = Child.DesiredSize.Width;
        scale = need + Slack > availableSize.Width ? Math.Clamp(availableSize.Width / (need + Slack), MinScale, 1) : 1;
        Child.Measure(new Size(availableSize.Width / scale, availableSize.Height / scale));
        return new Size(Math.Min(availableSize.Width, Child.DesiredSize.Width * scale), Child.DesiredSize.Height * scale);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child == null) return finalSize;
        Child.RenderTransformOrigin = RelativePoint.TopLeft;
        Child.RenderTransform = scale < 1 ? new ScaleTransform(scale, scale) : null;
        // 幅の丸めで1ピクセル足りず、最後の文字の端が切れることがあるので、中身が求めた幅は必ず渡す
        Child.Arrange(new Rect(0, 0, Math.Max(finalSize.Width / scale, Child.DesiredSize.Width), finalSize.Height / scale));
        return finalSize;
    }
}

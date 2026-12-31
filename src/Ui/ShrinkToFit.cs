// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace JPEmuRenamer.Ui;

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
        Child.Arrange(new Rect(0, 0, finalSize.Width / scale, finalSize.Height / scale));
        return finalSize;
    }
}

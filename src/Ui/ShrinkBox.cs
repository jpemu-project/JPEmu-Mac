// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace JPEmuRenamer.Ui;

/// <summary>
/// 幅や高さが足りないときだけ、中身を縮めて収める枠（足りるときは等倍）。
/// 標準の Viewbox は、言語を切り替えて文字が長くなったときに古い大きさのまま並べて文字が切れるので、代わりに使う
/// </summary>
public sealed class ShrinkBox : Decorator
{
    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child == null) return default;
        Child.Measure(Size.Infinity);
        var s = Child.DesiredSize;
        double k = Scale(s, availableSize);
        return new Size(s.Width * k, s.Height * k);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child == null) return finalSize;
        var s = Child.DesiredSize;
        double k = Scale(s, finalSize);
        Child.RenderTransformOrigin = RelativePoint.TopLeft;
        Child.RenderTransform = k < 1 ? new ScaleTransform(k, k) : null;
        Child.Arrange(new Rect((finalSize.Width - s.Width * k) / 2, (finalSize.Height - s.Height * k) / 2, s.Width, s.Height));
        return finalSize;
    }

    private static double Scale(Size s, Size room) =>
        s.Width <= 0 || s.Height <= 0 ? 1 : Math.Min(1, Math.Min((room.Width + 0.5) / s.Width, (room.Height + 0.5) / s.Height));
}

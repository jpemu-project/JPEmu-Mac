// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Media;

namespace JPEmuRenamer.Ui;

/// <summary>その場で描く絵（どの大きさでもぼやけない）</summary>
public sealed class VectorImage : IImage
{
    private readonly Action<DrawingContext> draw;
    public Size Size { get; }

    public VectorImage(double width, double height, Action<DrawingContext> draw)
    {
        Size = new Size(width, height);
        this.draw = draw;
    }

    public void Draw(DrawingContext context, Rect sourceRect, Rect destRect)
    {
        if (sourceRect.Width <= 0 || sourceRect.Height <= 0) return;
        var m = Matrix.CreateTranslation(-sourceRect.X, -sourceRect.Y)
                * Matrix.CreateScale(destRect.Width / sourceRect.Width, destRect.Height / sourceRect.Height)
                * Matrix.CreateTranslation(destRect.X, destRect.Y);
        using (context.PushClip(destRect))
        using (context.PushTransform(m))
            draw(context);
    }
}

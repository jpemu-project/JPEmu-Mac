// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;

namespace JPEmuRenamer.Ui;

/// <summary>
/// へこんだ面（ソフトUI）。地の色と枠に加えて、内側に影を描く：左上のふちに暗い影、右下のふちに明るい影。
/// 影は子要素（一覧など）の下に描くので、文字にはかからない。
/// </summary>
public class SoftInsetBorder : Decorator
{
    public static readonly StyledProperty<IBrush?> BackgroundProperty = Border.BackgroundProperty.AddOwner<SoftInsetBorder>();
    public static readonly StyledProperty<IBrush?> BorderBrushProperty = Border.BorderBrushProperty.AddOwner<SoftInsetBorder>();
    public static readonly StyledProperty<Thickness> BorderThicknessProperty = Border.BorderThicknessProperty.AddOwner<SoftInsetBorder>();
    public static readonly StyledProperty<CornerRadius> CornerRadiusProperty = Border.CornerRadiusProperty.AddOwner<SoftInsetBorder>();
    public static readonly StyledProperty<Color> ShadowColorProperty = AvaloniaProperty.Register<SoftInsetBorder, Color>(nameof(ShadowColor), Colors.Gray);
    public static readonly StyledProperty<Color> HighlightColorProperty = AvaloniaProperty.Register<SoftInsetBorder, Color>(nameof(HighlightColor), Colors.White);
    /// <summary>影の幅（ふちから内側へ何ピクセルまで薄くなるか）</summary>
    public static readonly StyledProperty<double> ShadowSizeProperty = AvaloniaProperty.Register<SoftInsetBorder, double>(nameof(ShadowSize), 10);
    /// <summary>影の濃さ（0〜1）</summary>
    public static readonly StyledProperty<double> ShadowStrengthProperty = AvaloniaProperty.Register<SoftInsetBorder, double>(nameof(ShadowStrength), 1);

    static SoftInsetBorder()
    {
        AffectsRender<SoftInsetBorder>(BackgroundProperty, BorderBrushProperty, BorderThicknessProperty, CornerRadiusProperty,
            ShadowColorProperty, HighlightColorProperty, ShadowSizeProperty, ShadowStrengthProperty);
        AffectsMeasure<SoftInsetBorder>(BorderThicknessProperty);
    }

    public IBrush? Background { get => GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public IBrush? BorderBrush { get => GetValue(BorderBrushProperty); set => SetValue(BorderBrushProperty, value); }
    public Thickness BorderThickness { get => GetValue(BorderThicknessProperty); set => SetValue(BorderThicknessProperty, value); }
    public CornerRadius CornerRadius { get => GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    public Color ShadowColor { get => GetValue(ShadowColorProperty); set => SetValue(ShadowColorProperty, value); }
    public Color HighlightColor { get => GetValue(HighlightColorProperty); set => SetValue(HighlightColorProperty, value); }
    public double ShadowSize { get => GetValue(ShadowSizeProperty); set => SetValue(ShadowSizeProperty, value); }
    public double ShadowStrength { get => GetValue(ShadowStrengthProperty); set => SetValue(ShadowStrengthProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => LayoutHelper.MeasureChild(Child, availableSize, Padding, BorderThickness);
    protected override Size ArrangeOverride(Size finalSize) => LayoutHelper.ArrangeChild(Child, finalSize, Padding, BorderThickness);

    public override void Render(DrawingContext dc)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w < 4 || h < 4) return;
        double r = CornerRadius.TopLeft, t = BorderThickness.Left;
        dc.DrawRectangle(Background, BorderBrush != null && t > 0 ? new Pen(BorderBrush, t) : null, new RoundedRect(new Rect(0, 0, w, h).Deflate(t / 2), r));

        double s = Math.Min(ShadowSize, Math.Min(w, h) / 2);
        var dark = Darker(ShadowColor);
        double da = ShadowStrength * 0.75, la = ShadowStrength;

        // 角の丸みに合わせて切り抜き、上と左のふちに暗い帯、下と右のふちに明るい帯を描く（CSS の inset の影と同じ考え方）。
        // 帯はふちで濃く、内側へ向かってなめらかに透明になる
        using (dc.PushClip(new RoundedRect(new Rect(0, 0, w, h), r)))
        {
            dc.DrawRectangle(Band(dark, da, 0, 0, 0, 1), null, new Rect(0, 0, w, s));
            dc.DrawRectangle(Band(dark, da, 0, 0, 1, 0), null, new Rect(0, 0, s, h));
            dc.DrawRectangle(Band(HighlightColor, la, 0, 1, 0, 0), null, new Rect(0, h - s, w, s));
            dc.DrawRectangle(Band(HighlightColor, la, 1, 0, 0, 0), null, new Rect(w - s, 0, s, h));
        }
    }

    /// <summary>ふち（始まり）で濃く、内側（終わり）で透明になる帯。ぼかしたように見えるよう途中の濃さを落とす</summary>
    private static IBrush Band(Color c, double alpha, double x1, double y1, double x2, double y2) => new LinearGradientBrush
    {
        StartPoint = new RelativePoint(x1, y1, RelativeUnit.Relative), EndPoint = new RelativePoint(x2, y2, RelativeUnit.Relative),
        GradientStops = { new GradientStop(WithAlpha(c, alpha), 0), new GradientStop(WithAlpha(c, alpha * 0.35), 0.4), new GradientStop(WithAlpha(c, 0), 1) }
    }.ToImmutable();

    /// <summary>影の色を少しだけ暗くする（地の色に近い影だと、へこみが平らに見えるため）</summary>
    private static Color Darker(Color c) => Color.FromRgb((byte)(c.R * 0.82), (byte)(c.G * 0.82), (byte)(c.B * 0.82));
    private static Color WithAlpha(Color c, double a) => Color.FromArgb((byte)Math.Clamp(a * 255, 0, 255), c.R, c.G, c.B);
}

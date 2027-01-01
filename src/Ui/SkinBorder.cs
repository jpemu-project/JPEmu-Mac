// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering;
using Avalonia.VisualTree;

namespace JPEmuRenamer.Ui;

/// <summary>
/// 地に、テーマの部品の絵（SkinSlice）を描く枠。大きさや余白はふつうの Border と同じなので、
/// どのテーマでも部品の位置と大きさは変わらない。影は枠の外にはみ出して描く（マウスには反応しない）。
/// </summary>
public class SkinBorder : Decorator, ICustomHitTest
{
    public static readonly StyledProperty<SkinSlice?> SkinProperty = AvaloniaProperty.Register<SkinBorder, SkinSlice?>(nameof(Skin));
    public static readonly StyledProperty<Thickness> BorderThicknessProperty = Border.BorderThicknessProperty.AddOwner<SkinBorder>();

    /// <summary>絵の上に重ねる色（マウスを乗せたとき・押したとき）</summary>
    public static readonly StyledProperty<IBrush?> ShadeProperty = AvaloniaProperty.Register<SkinBorder, IBrush?>(nameof(Shade));

    /// <summary>まわりとすき間が無い所（折り返して2段になる切り替えなど）では true にして、枠の外へ広げずに描く。中の部品にも伝わる</summary>
    public static readonly AttachedProperty<bool> TightProperty = AvaloniaProperty.RegisterAttached<SkinBorder, Control, bool>("Tight", false, true);
    public static bool GetTight(Control c) => c.GetValue(TightProperty);
    public static void SetTight(Control c, bool value) => c.SetValue(TightProperty, value);

    /// <summary>アプリの表示倍率。拡大する枠に付けると、中の部品に伝わる（倍率が変わったら、その細かさで絵を作り直す）</summary>
    public static readonly AttachedProperty<double> ZoomProperty = AvaloniaProperty.RegisterAttached<SkinBorder, Control, double>("Zoom", 1, true);
    public static double GetZoom(Control c) => c.GetValue(ZoomProperty);
    public static void SetZoom(Control c, double value) => c.SetValue(ZoomProperty, value);

    static SkinBorder()
    {
        AffectsRender<SkinBorder>(SkinProperty, ShadeProperty, TightProperty, ZoomProperty);
        AffectsMeasure<SkinBorder>(BorderThicknessProperty);
    }

    public SkinBorder()
    {
        // 絵は画面の点と同じ大きさで作るので、ぼかす補間はしない
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.LowQuality);
    }

    public SkinSlice? Skin { get => GetValue(SkinProperty); set => SetValue(SkinProperty, value); }
    public IBrush? Shade { get => GetValue(ShadeProperty); set => SetValue(ShadeProperty, value); }
    public Thickness BorderThickness { get => GetValue(BorderThicknessProperty); set => SetValue(BorderThicknessProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => LayoutHelper.MeasureChild(Child, availableSize, Padding, BorderThickness);
    protected override Size ArrangeOverride(Size finalSize) => LayoutHelper.ArrangeChild(Child, finalSize, Padding, BorderThickness);

    private TopLevel? top;
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        top = TopLevel.GetTopLevel(this);
        if (top != null) top.ScalingChanged += OnScalingChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (top != null) top.ScalingChanged -= OnScalingChanged;
        top = null;
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>細かさの違う画面（Retina とふつうの画面など）へ移したとき</summary>
    private void OnScalingChanged(object? sender, EventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext dc)
    {
        var skin = Skin;
        if (skin == null || skin.IsEmpty) return;
        var grow = GetTight(this) ? new Thickness(-1) : skin.Grow;
        double w = Bounds.Width + grow.Left + grow.Right, h = Bounds.Height + grow.Top + grow.Bottom;
        if (w < 1 || h < 1 || skin.Compose(w, h, DeviceScale(this)) is not var (image, place)) return;

        using var move = dc.PushTransform(Matrix.CreateTranslation(-grow.Left, -grow.Top));
        dc.DrawImage(image, place);
        double i = skin.Inset;
        var face = new Rect(i, i, Math.Max(0, w - 2 * i), Math.Max(0, h - 2 * i));
        double r = Math.Min(skin.Radius, face.Height / 2);
        if (skin.Texture != null) dc.DrawRectangle(skin.Texture, null, face, r, r);
        if (skin.Emblem is { } emblem)
        {
            double size = Math.Min(540, Math.Min(w * 0.7, h * 0.78));
            if (size > 120)
                using (dc.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.MediumQuality }))
                    dc.DrawRectangle(emblem, null, new Rect((w - size) / 2, (h - size) / 2 + h * 0.02, size, size));
        }
        if (skin.Lamp.Length > 0)
        {
            var lamp = skin.Lamp == "Bar" ? new Rect(w / 2 - 8, 3, 16, 2) : new Rect(w - 12.5, 5.5, 6, 6);
            for (int g = 3; g >= 1; g--)
            {
                var glow = lamp.Inflate(g);
                dc.DrawRectangle(LampGlow, null, glow, glow.Height / 2, glow.Height / 2);
            }
            dc.DrawRectangle(LampCore, null, lamp, lamp.Height / 2, lamp.Height / 2);
        }
        if (Shade != null) dc.DrawRectangle(Shade, null, face, r, r);
    }

    private static readonly IBrush LampCore = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromRgb(0xFF, 0x4A, 0x44)),
        LampGlow = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromArgb(0x30, 0xFF, 0x30, 0x28));

    /// <summary>画面の拡大率（画面の細かさと、アプリの表示倍率を掛けたもの）</summary>
    internal static double DeviceScale(Control c) =>
        Math.Clamp((TopLevel.GetTopLevel(c)?.RenderScaling ?? 1) * GetZoom(c), 0.5, 4);

    /// <summary>影の上を押しても反応しないよう、枠の中だけを部品とみなす</summary>
    public bool HitTest(Point point) => Skin is { IsEmpty: false } && new Rect(Bounds.Size).Contains(point);
}

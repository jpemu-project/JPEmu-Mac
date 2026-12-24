// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace JPEmuRenamer.Ui;

/// <summary>
/// ゲームの画面を描く部品。くっきり・なめらか、回転、走査線・CRT風の見た目に対応する。
/// 見た目は Windows 版と同じ計算を、描画の部品（Skia）の小さなプログラム（SkSL）で行う。
/// </summary>
public sealed class GameScreen : Control
{
    private sealed class Frame
    {
        public int[] Pixels = Array.Empty<int>();
        public int W, H;
    }

    private readonly Frame frame = new();
    private bool smooth;
    private string shader = "None";
    private int rotation;

    public bool Smooth { get => smooth; set { smooth = value; InvalidateVisual(); } }
    /// <summary>None / Scanlines / Crt</summary>
    public string Shader { get => shader; set { shader = value; InvalidateVisual(); } }
    /// <summary>反時計回りに 90 度ずつ</summary>
    public int Rotation { get => rotation; set { rotation = value & 3; InvalidateVisual(); } }

    /// <summary>届いた画面（BGRX、すき間なし）を写して、描き直す</summary>
    public void Update(int[] pixels, int w, int h)
    {
        lock (frame)
        {
            if (frame.Pixels.Length != w * h) frame.Pixels = new int[w * h];
            Array.Copy(pixels, frame.Pixels, w * h);
            frame.W = w;
            frame.H = h;
        }
        InvalidateVisual();
    }

    /// <summary>いま映っている画面の写し（無ければ null）</summary>
    public (int[] pixels, int w, int h)? Capture()
    {
        lock (frame) return frame.W == 0 ? null : ((int[])frame.Pixels.Clone(), frame.W, frame.H);
    }

    public override void Render(DrawingContext context)
    {
        if (Bounds.Width < 1 || Bounds.Height < 1) return;
        double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        context.Custom(new Op(new Rect(Bounds.Size), frame, smooth, shader, rotation, scale));
    }

    /// <summary>この見た目を使えるか</summary>
    public static bool Supports(string kind) => kind == "None" || Effect(kind) != null;

    private const string Common = @"
uniform shader image;
uniform float2 game;   // ゲームの解像度
uniform float2 view;   // 表示する大きさ
uniform float dots;    // 表示する大きさ（画面の点の数、横）
";
    private const string ScanlinesSource = Common + @"
half4 main(float2 pos) {
    float2 uv = pos / view;
    half4 c = sample(image, uv * game);
    float l = fract(uv.y * game.y);
    float s = 0.55 + 0.6 * pow(max(sin(l * 3.14159265), 0.0), 1.4);
    return half4(half3(clamp(float3(c.rgb) * s, 0.0, 1.0)), 1.0);
}";
    private const string CrtSource = Common + @"
half4 main(float2 pos) {
    float2 uv = pos / view;
    float2 cc = uv * 2.0 - 1.0;
    float2 bent = cc * (1.0 + float2(cc.y * cc.y, cc.x * cc.x) * 0.045);
    float2 p = bent * 0.5 + 0.5;
    float inside = (p.x < 0.0 || p.x > 1.0 || p.y < 0.0 || p.y > 1.0) ? 0.0 : 1.0;
    half4 c = sample(image, p * game);
    float l = fract(p.y * game.y);
    float s = 0.5 + 0.65 * pow(max(sin(l * 3.14159265), 0.0), 1.6);
    float px = floor(uv.x * dots);
    float m = px - 3.0 * floor(px / 3.0);
    float3 mask = m < 1.0 ? float3(1.0, 0.8, 0.8) : (m < 2.0 ? float3(0.8, 1.0, 0.8) : float3(0.8, 0.8, 1.0));
    float v = pow(max(16.0 * p.x * p.y * (1.0 - p.x) * (1.0 - p.y), 0.0), 0.18);
    return half4(half3(clamp(float3(c.rgb) * s * mask * v * 1.15, 0.0, 1.0) * inside), 1.0);
}";

    private static readonly Dictionary<string, SKRuntimeEffect?> Effects = new();

    private static SKRuntimeEffect? Effect(string kind)
    {
        lock (Effects)
        {
            if (Effects.TryGetValue(kind, out var e)) return e;
            var src = kind switch { "Scanlines" => ScanlinesSource, "Crt" => CrtSource, _ => null };
            try
            {
                string? errors = null;
                e = src == null ? null : SKRuntimeEffect.Create(src, out errors);
                if (src != null && e == null) Platform.AppLog.Write("shader " + kind + ": " + errors);
            }
            catch (Exception ex) { Platform.AppLog.Write("shader " + kind + ": " + ex.Message); e = null; }
            return Effects[kind] = e;
        }
    }

    private sealed class Op : ICustomDrawOperation
    {
        private readonly Frame frame;
        private readonly bool smooth;
        private readonly string shader;
        private readonly int rotation;
        private readonly double scale;
        public Rect Bounds { get; }

        public Op(Rect bounds, Frame frame, bool smooth, string shader, int rotation, double scale)
        {
            Bounds = bounds;
            this.frame = frame;
            this.smooth = smooth;
            this.shader = shader;
            this.rotation = rotation;
            this.scale = scale;
        }

        public void Dispose() { }
        public bool HitTest(Point p) => Bounds.Contains(p);
        public bool Equals(ICustomDrawOperation? other) => false;

        public unsafe void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            var canvas = lease.SkCanvas;
            SKImage? image;
            lock (frame)
            {
                if (frame.W == 0) return;
                fixed (int* p = frame.Pixels)
                    image = SKImage.FromPixelCopy(new SKImageInfo(frame.W, frame.H, SKColorType.Bgra8888, SKAlphaType.Opaque), (IntPtr)p, frame.W * 4);
            }
            if (image == null) return;
            using (image)
            {
                canvas.Save();
                float w = (float)Bounds.Width, h = (float)Bounds.Height;
                // 回転：回す前の向きの座標で描く
                switch (rotation)
                {
                    case 1: canvas.Translate(0, h); canvas.RotateDegrees(-90); (w, h) = (h, w); break;
                    case 2: canvas.Translate(w, h); canvas.RotateDegrees(180); break;
                    case 3: canvas.Translate(w, 0); canvas.RotateDegrees(90); (w, h) = (h, w); break;
                }
                var dst = new SKRect(0, 0, w, h);
                var effect = shader == "None" ? null : Effect(shader);
                using var paint = new SKPaint { FilterQuality = smooth ? SKFilterQuality.High : SKFilterQuality.None, IsAntialias = false };
                if (effect == null) canvas.DrawImage(image, dst, paint);
                else
                {
                    using var source = image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp);
                    var uniforms = new SKRuntimeEffectUniforms(effect)
                    {
                        ["game"] = new[] { (float)image.Width, image.Height },
                        ["view"] = new[] { w, h },
                        ["dots"] = (float)(w * scale)
                    };
                    var children = new SKRuntimeEffectChildren(effect) { ["image"] = source };
                    using var made = effect.ToShader(true, uniforms, children);
                    paint.Shader = made;
                    canvas.DrawRect(dst, paint);
                }
                canvas.Restore();
            }
        }
    }
}

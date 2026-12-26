// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using JPEmuRenamer.Models;
using SkiaSharp;

namespace JPEmuRenamer.Services;

/// <summary>
/// タイトルごとのスナップショット（自動プレビューの代わりに表示する画像）。
/// 保存先は data/snapshots/{機種}/{DAT上の名前}.png
/// </summary>
public static class Snapshots
{
    public static string Dir => System.IO.Path.Combine(Storage.DataDir, "snapshots");

    /// <summary>このタイトルのスナップショットのパス（DATに無いファイルはファイル名から）</summary>
    public static string? PathFor(SystemConfig sys, GameItem item)
    {
        string? name = item.Dat?.Title ?? (item.Rom != null ? System.IO.Path.GetFileNameWithoutExtension(item.Rom.Path) : null);
        if (string.IsNullOrWhiteSpace(name)) return null;
        return System.IO.Path.Combine(Dir, Matcher.SafeFileName(sys.Name), Matcher.SafeFileName(name) + ".png");
    }

    public static bool Exists(SystemConfig sys, GameItem item) => PathFor(sys, item) is string p && File.Exists(p);

    private static readonly string[] OwnShotExtensions = { ".jpg", ".jpeg", ".png" };

    /// <summary>
    /// 自分で撮ったスクリーンショットを探す。ROMのファイル名（拡張子なし）か、DATのタイトルと同じ名前の画像を、
    /// 機種ごとのフォルダ、共通フォルダの「機種名」フォルダ、共通フォルダ直下の順に探す。
    /// 同じ名前の画像が無ければ、遊ぶ画面で撮ったスクリーンショット（名前に日時が付く）の、いちばん新しいものを使う。見つからなければ null
    /// </summary>
    public static string? OwnShotFor(string commonFolder, SystemConfig sys, GameItem item)
    {
        var dirs = new List<string>();
        if (!string.IsNullOrWhiteSpace(sys.OwnShotFolder)) dirs.Add(sys.OwnShotFolder);
        if (!string.IsNullOrWhiteSpace(commonFolder))
        {
            dirs.Add(System.IO.Path.Combine(commonFolder, Matcher.SafeFileName(sys.Name)));
            dirs.Add(commonFolder);
        }
        dirs.RemoveAll(d => !Directory.Exists(d));
        if (dirs.Count == 0) return null;
        var names = new List<string>();
        if (item.Rom != null) names.Add(System.IO.Path.GetFileNameWithoutExtension(item.Rom.Path));
        if (item.Dat?.Title is string title) names.Add(Matcher.SafeFileName(title));
        foreach (var dir in dirs)
        {
            foreach (var name in names.Distinct())
                foreach (var ext in OwnShotExtensions)
                {
                    var p = System.IO.Path.Combine(dir, name + ext);
                    if (File.Exists(p)) return p;
                }
            // 「ゲームごと」に分ける設定では、その中のゲーム名のフォルダに入る
            foreach (var name in names.Select(Matcher.SafeFileName).Distinct())
                foreach (var d in new[] { dir, System.IO.Path.Combine(dir, name) })
                    if (Directory.Exists(d) && NewestScreenshot(d, name) is string shot) return shot;
        }
        return null;
    }

    /// <summary>
    /// 画像を読み込む。ファイルをつかんだままにしない
    /// </summary>
    public static IImage? Load(string? path)
    {
        if (path == null || !File.Exists(path)) return null;
        try
        {
            var data = File.ReadAllBytes(path);
            using var ms = new MemoryStream(data);
            double shape = PixelShape(data);
            if (Math.Abs(shape - 1) < 0.01) return new Bitmap(ms);
            return new ShapedImage(new Bitmap(ms), shape);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>コアが伝えた向き（反時計回りに90度ずつ）のぶん回して、正しい向きの画素にする。回さなくてよければそのまま返す</summary>
    public static (int[] Pixels, int Width, int Height) Upright(int[] src, int w, int h, uint rotation)
    {
        if (rotation % 4 == 0) return (src, w, h);
        var dst = new int[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                dst[(rotation % 4) switch
                {
                    1 => (w - 1 - x) * h + y,
                    2 => (h - 1 - y) * w + (w - 1 - x),
                    _ => x * h + (h - 1 - y)
                }] = src[y * w + x];
        return rotation % 2 == 1 ? (dst, h, w) : (dst, w, h);
    }

    /// <summary>画素が正方形でない機種でも遊ぶ画面と同じ形で表示されるように、横の解像度（DPI）を決める。縦は96のまま</summary>
    public static double DpiX(int width, int height, double aspect)
    {
        if (width <= 0 || height <= 0 || !(aspect > 0.1 && aspect < 10)) return 96;
        double dpi = 96 * width / (height * aspect);
        return Math.Abs(dpi - 96) < 2 ? 96 : dpi;
    }

    /// <summary>コアの映像を、正しい向きと縦横比で PNG に保存する（画素は変えず、縦横比は解像度の情報で伝える）</summary>
    public static unsafe void Save(string path, int[] pixels, int width, int height, uint rotation, double aspect)
    {
        var (px, w, h) = Upright(pixels, width, height, rotation);
        byte[] png;
        fixed (int* p = px)
            using (var img = SKImage.FromPixels(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque), (IntPtr)p, w * 4))
            using (var data = img.Encode(SKEncodedImageFormat.Png, 100)) png = data.ToArray();
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, WithResolution(png, DpiX(w, h, aspect), 96));
        File.Move(tmp, path, true);
    }

    /// <summary>PNG に解像度の情報（pHYs）を書き足す。先頭の IHDR（33バイト目まで）のすぐ後ろに入れる</summary>
    private static byte[] WithResolution(byte[] png, double dpiX, double dpiY)
    {
        var chunk = new byte[21];
        BinaryPrimitives.WriteInt32BigEndian(chunk, 9);
        "pHYs"u8.CopyTo(chunk.AsSpan(4));
        BinaryPrimitives.WriteInt32BigEndian(chunk.AsSpan(8), (int)Math.Round(dpiX / 0.0254));
        BinaryPrimitives.WriteInt32BigEndian(chunk.AsSpan(12), (int)Math.Round(dpiY / 0.0254));
        chunk[16] = 1;
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(17), System.IO.Hashing.Crc32.HashToUInt32(chunk.AsSpan(4, 13)));
        return png[..33].Concat(chunk).Concat(png[33..]).ToArray();
    }

    /// <summary>PNG の解像度の情報（pHYs）にある、横 ÷ 縦。無ければ 1</summary>
    public static double PixelShape(ReadOnlySpan<byte> png)
    {
        if (png.Length < 33 || !png[..4].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47 })) return 1;
        for (int i = 8; i + 21 <= png.Length;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(png[i..]);
            var type = png.Slice(i + 4, 4);
            if (length < 0 || type.SequenceEqual("IDAT"u8)) break;
            if (type.SequenceEqual("pHYs"u8) && length == 9)
            {
                double x = BinaryPrimitives.ReadUInt32BigEndian(png[(i + 8)..]), y = BinaryPrimitives.ReadUInt32BigEndian(png[(i + 12)..]);
                return x > 0 && y > 0 && x / y is > 0.1 and < 10 ? x / y : 1;
            }
            if (length > png.Length - i - 12) break;
            i += length + 12;
        }
        return 1;
    }

    /// <summary>遊ぶ画面で撮ったスクリーンショットの名前（ROM名_日付_時刻.png、同じ秒に続けて撮ったら _2 …）</summary>
    public static string NewScreenshotPath(string dir, string romName)
    {
        var stem = System.IO.Path.Combine(dir, Matcher.SafeFileName(romName) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture));
        var path = stem + ".png";
        for (int n = 2; File.Exists(path); n++) path = stem + "_" + n + ".png";
        return path;
    }

    private static readonly Regex Stamp = new(@"^_(\d{8}_\d{6})(?:_(\d+))?\.png$", RegexOptions.IgnoreCase);

    /// <summary>遊ぶ画面で撮った name のスクリーンショットのうち、いちばん新しいもの</summary>
    private static string? NewestScreenshot(string dir, string name)
    {
        try
        {
            return Directory.EnumerateFiles(dir, "*.png").Select(Storage.Nfc)
                .Where(f => System.IO.Path.GetFileName(f).StartsWith(name + "_", StringComparison.OrdinalIgnoreCase))
                .Select(f => (File: f, Match: Stamp.Match(System.IO.Path.GetFileName(f)[name.Length..])))
                .Where(x => x.Match.Success)
                .OrderByDescending(x => x.Match.Groups[1].Value, StringComparer.Ordinal)
                .ThenByDescending(x => x.Match.Groups[2].Success && int.TryParse(x.Match.Groups[2].Value, out var n) ? n : 1)
                .Select(x => x.File).FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
}

/// <summary>
/// 画素が正方形でない画像。Avalonia は解像度（DPI）が縦と横で違う画像を正しく描けない（端が切れる）ので、大きさと元の範囲を自分で合わせる
/// </summary>
/// <param name="shape">横の解像度 ÷ 縦の解像度</param>
public sealed class ShapedImage(Bitmap bitmap, double shape) : IImage
{
    public Bitmap Bitmap => bitmap;
    public double Shape => shape;
    public Size Size => new(bitmap.PixelSize.Width / shape, bitmap.PixelSize.Height);

    public void Draw(DrawingContext context, Rect sourceRect, Rect destRect) =>
        context.DrawImage(bitmap, new Rect(sourceRect.X * shape, sourceRect.Y, sourceRect.Width * shape, sourceRect.Height), destRect);
}

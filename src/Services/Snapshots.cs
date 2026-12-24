// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using JPEmuRenamer.Models;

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
    /// 機種ごとのフォルダ、共通フォルダの「機種名」フォルダ、共通フォルダ直下の順に探す。見つからなければ null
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
            foreach (var name in names.Distinct())
                foreach (var ext in OwnShotExtensions)
                {
                    var p = System.IO.Path.Combine(dir, name + ext);
                    if (File.Exists(p)) return p;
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
            using var fs = File.OpenRead(path);
            return new Bitmap(fs);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>BGRA32 の画素を PNG で保存する</summary>
    public static void Save(string path, int[] pixels, int width, int height)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        using (var bmp = Picture(pixels, width, height))
        using (var fs = File.Create(tmp)) bmp.Save(fs);
        File.Move(tmp, path, true);
    }

    /// <summary>BGRX の画素から画像を作る</summary>
    public static unsafe Bitmap Picture(int[] pixels, int width, int height)
    {
        fixed (int* p = pixels)
            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, (IntPtr)p, new PixelSize(width, height), new Vector(96, 96), width * 4);
    }
}

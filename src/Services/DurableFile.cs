// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;

namespace JPEmuRenamer.Services;

/// <summary>
/// 大事なファイルを、ディスクに書き切ってから閉じる。
/// 書き切る前に名前を入れ替えると、その直後に電源が切れたり USB が抜けたりしたとき、名前だけ新しくて中身が空のファイルが残ることがある
/// </summary>
public static class DurableFile
{
    /// <summary>書いて、ディスクに書き切る（このあと、呼んだ側で本当の名前に移す）</summary>
    public static void Write(string path, ReadOnlySpan<byte> data)
    {
        using var f = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        f.Write(data);
        Flush(f);
    }

    /// <summary>もう書いてあるファイルを、ディスクに書き切る</summary>
    public static void Flush(string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read);
        Flush(f);
    }

    private static void Flush(FileStream f)
    {
        try { f.Flush(true); }
        // 書き切る命令が無いドライブ（一部のネットワークなど）では、今までどおり OS に任せる
        catch (IOException ex) when (OperatingSystem.IsWindows() && (ex.HResult & 0xFFFF) is 1 or 50) { }
    }
}

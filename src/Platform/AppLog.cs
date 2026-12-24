// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
namespace JPEmuRenamer.Platform;

/// <summary>
/// 動作の記録（data フォルダの log.txt）。うまく動かないときに、原因を調べるために使う。
/// どこにも送らない。1つ前の記録は log.old.txt に残す
/// </summary>
public static class AppLog
{
    private static readonly object Gate = new();
    private static StreamWriter? writer;

    public static string FilePath => System.IO.Path.Combine(Services.Storage.DataDir, "log.txt");

    public static void Start()
    {
        try
        {
            if (File.Exists(FilePath)) File.Move(FilePath, System.IO.Path.Combine(Services.Storage.DataDir, "log.old.txt"), true);
            // 書いたそばからファイルに出す（コアごと落ちても、直前までの記録が残るように）
            writer = new StreamWriter(new FileStream(FilePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
        }
        catch { }
    }

    public static void Write(string text)
    {
        System.Diagnostics.Debug.WriteLine(text);
        lock (Gate)
        {
            try { writer?.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff ") + text.TrimEnd()); }
            catch { }
        }
    }
}

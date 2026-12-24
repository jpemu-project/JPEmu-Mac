// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using JPEmuRenamer.Emulation;
using JPEmuRenamer.Services;

namespace JPEmuRenamer.Platform;

/// <summary>うまく動かないときに渡してもらう「動作の記録」。クリップボードに写すだけで、どこにも送らない</summary>
public static class Report
{
    public static string Build()
    {
        var sb = new StringBuilder();
        var asm = typeof(Report).Assembly.GetName().Version;
        sb.AppendLine($"JPEmu Renamer for Mac {asm?.ToString(3)}");
        sb.AppendLine($"OS: {RuntimeInformation.OSDescription} / {Environment.OSVersion.Version} / {RuntimeInformation.ProcessArchitecture}");
        sb.AppendLine($".NET: {RuntimeInformation.FrameworkDescription}");
        sb.AppendLine($"CPU: {Environment.ProcessorCount}, language: {Loc.Instance.Language}, portable: {Storage.IsPortableData}");
        sb.AppendLine("Pads: " + string.Join(", ", InputManager.Instance.Pads.Select(p => p.Name)) + (InputManager.Instance.InitError is { } e ? " / " + e : ""));
        try { sb.AppendLine("Cores: " + string.Join(", ", Directory.EnumerateFiles(Storage.CoresDir).Select(System.IO.Path.GetFileName))); } catch { }
        foreach (var name in new[] { "log.old.txt", "log.txt" })
        {
            sb.AppendLine().AppendLine("---- " + name);
            try
            {
                using var fs = new FileStream(System.IO.Path.Combine(Storage.DataDir, name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var r = new StreamReader(fs);
                foreach (var l in r.ReadToEnd().Split('\n').TakeLast(200)) sb.AppendLine(l.TrimEnd());
            }
            catch { }
        }
        // 利用者の名前（ホームフォルダの名前）は入れない
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return home.Length > 1 ? sb.ToString().Replace(home, "~") : sb.ToString();
    }

    public static async Task CopyAsync(Window w)
    {
        if (w.Clipboard is { } c) await c.SetTextAsync(Build());
        Ui.MessageBox.Show(w as Ui.AppWindow, Loc.T("ReportCopied"), "JPEmu Renamer");
    }
}

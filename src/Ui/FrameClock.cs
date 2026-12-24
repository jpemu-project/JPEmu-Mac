// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using JPEmuRenamer.Emulation;

namespace JPEmuRenamer.Ui;

/// <summary>画面を描き直すタイミング（ふつうは1秒に60回）を知らせる</summary>
public static class FrameClock
{
    private static event Action? tick;
    private static bool running;

    public static event Action? Tick
    {
        add { tick += value; Request(); }
        remove => tick -= value;
    }

    private static void Request()
    {
        if (running || tick == null) return;
        // どのウィンドウの描き直しでもよいので、見えているもの（前面を優先）に頼む
        var all = App.Windows.Where(w => w.IsVisible && w.WindowState != WindowState.Minimized).ToList();
        var w = all.FirstOrDefault(x => x.IsActive) ?? all.FirstOrDefault();
        running = true;
        if (w == null) Avalonia.Threading.DispatcherTimer.RunOnce(OnFrame, TimeSpan.FromMilliseconds(16));
        else
        {
            bool done = false;
            void Once() { if (!done) { done = true; OnFrame(); } }
            w.RequestAnimationFrame(_ => Once());
            // 頼んだウィンドウが閉じた・隠れたときに止まらないための保険
            Avalonia.Threading.DispatcherTimer.RunOnce(Once, TimeSpan.FromMilliseconds(100));
        }
    }

    private static void OnFrame()
    {
        running = false;
        EmulatorSession.SignalVBlank();
        tick?.Invoke();
        Request();
    }
}

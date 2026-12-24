// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;

namespace JPEmuRenamer.Ui;

/// <summary>中身が長くても、与えられた幅より大きいとは言わない入れ物（長いパスで、入力欄の隣のボタンが押し出されないように）</summary>
public sealed class FitWidth : Decorator
{
    protected override Size MeasureOverride(Size availableSize)
    {
        var size = base.MeasureOverride(availableSize);
        return size.WithWidth(Math.Min(size.Width, availableSize.Width));
    }
}

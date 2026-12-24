// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;

namespace JPEmuRenamer.Platform;

/// <summary>コアとの橋渡しに使う、小さなプログラムの置き場所（1ページ）。書いてから「動かせる」に切り替える</summary>
internal static unsafe class ExecMemory
{
    private const string Sys = "/usr/lib/libSystem.B.dylib";
    [DllImport(Sys)] private static extern IntPtr mmap(IntPtr addr, nuint len, int prot, int flags, int fd, long offset);
    [DllImport(Sys)] private static extern int mprotect(IntPtr addr, nuint len, int prot);
    [DllImport(Sys)] private static extern int munmap(IntPtr addr, nuint len);
    [DllImport(Sys)] private static extern void sys_icache_invalidate(IntPtr start, nuint len);
    [DllImport("kernel32")] private static extern IntPtr VirtualAlloc(IntPtr addr, nuint len, int type, int protect);
    [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr addr, nuint len, int protect, out int old);
    [DllImport("kernel32")] private static extern bool VirtualFree(IntPtr addr, nuint len, int type);

    public const int Size = 16384;

    /// <summary>code を置いて、その場所を返す。できなければ 0</summary>
    public static IntPtr Place(ReadOnlySpan<byte> code)
    {
        if (code.Length > Size) return IntPtr.Zero;
        if (OperatingSystem.IsWindows())
        {
            var w = VirtualAlloc(IntPtr.Zero, Size, 0x3000, 4);
            if (w == IntPtr.Zero) return IntPtr.Zero;
            code.CopyTo(new Span<byte>((void*)w, Size));
            if (VirtualProtect(w, Size, 0x20, out _)) return w;
            VirtualFree(w, 0, 0x8000);
            return IntPtr.Zero;
        }
        var mem = mmap(IntPtr.Zero, Size, 3 /* 読み書き */, 0x1002 /* 自分だけ・ファイルなし */, -1, 0);
        if (mem == new IntPtr(-1)) return IntPtr.Zero;
        code.CopyTo(new Span<byte>((void*)mem, Size));
        sys_icache_invalidate(mem, Size);
        if (mprotect(mem, Size, 5 /* 読む・動かす */) == 0) return mem;
        AppLog.Write("mprotect: errno " + Marshal.GetLastSystemError());
        munmap(mem, Size);
        return IntPtr.Zero;
    }

    public static void Free(IntPtr mem)
    {
        if (mem == IntPtr.Zero) return;
        if (OperatingSystem.IsWindows()) VirtualFree(mem, 0, 0x8000);
        else munmap(mem, Size);
    }
}

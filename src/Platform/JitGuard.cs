// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;

namespace JPEmuRenamer.Platform;

/// <summary>
/// Apple シリコンでは、その場で作ったプログラム（JIT）の置き場所は「書ける」か「動かせる」のどちらかで、スレッドごとに切り替える。
/// コアが「書ける」のまま戻ってくると、同じ仕組みで動く .NET のほうが動けなくなって落ちる。
/// そこで、切り替えを使うコア（ParaLLEl N64 など）は、コアから戻るときに必ず「動かせる」に戻す小さな橋を通して呼ぶ。
/// 環境変数 JPEMU_NO_JITGUARD=1 で使わないようにできる（調査用）
/// </summary>
internal static unsafe class JitGuard
{
    private const string Sys = "/usr/lib/libSystem.B.dylib";

    // 橋の中身（arm64）。引数はそのまま渡し、戻り値（x0）は残す
    internal static readonly uint[] Code =
    {
        0xA9BE7BFD, // stp x29, x30, [sp, #-32]!
        0x910003FD, // mov x29, sp
        0x58000150, // ldr x16, =コアの関数
        0xD63F0200, // blr x16
        0xF9000BE0, // str x0, [sp, #16]
        0x52800020, // mov w0, #1
        0x58000110, // ldr x16, =pthread_jit_write_protect_np
        0xD63F0200, // blr x16
        0xF9400BE0, // ldr x0, [sp, #16]
        0xA8C27BFD, // ldp x29, x30, [sp], #32
        0xD65F03C0, // ret
        0xD503201F, // nop
    };

    public static bool Needed(string corePath)
    {
        if (!OperatingSystem.IsMacOS() || RuntimeInformation.ProcessArchitecture != Architecture.Arm64) return false;
        if (Environment.GetEnvironmentVariable("JPEMU_NO_JITGUARD") == "1") return false;
        try
        {
            using var fs = File.OpenRead(corePath);
            var key = "_pthread_jit_write_protect_np"u8;
            var buf = new byte[1 << 20];
            int keep = 0, n;
            while ((n = fs.Read(buf, keep, buf.Length - keep)) > 0)
            {
                int len = keep + n;
                if (buf.AsSpan(0, len).IndexOf(key) >= 0) return true;
                keep = Math.Min(key.Length, len);
                buf.AsSpan(len - keep, keep).CopyTo(buf);
            }
        }
        catch { }
        return false;
    }

    /// <summary>関数ごとの橋を作る。作れなければ、もとの関数をそのまま返す</summary>
    public static IntPtr[] Wrap(IntPtr[] functions, out IntPtr memory)
    {
        memory = IntPtr.Zero;
        try
        {
            var protect = NativeLibrary.GetExport(NativeLibrary.Load(Sys), "pthread_jit_write_protect_np");
            int size = Code.Length * 4 + 16;
            if (functions.Length * size > ExecMemory.Size) return functions;
            var code = new byte[functions.Length * size];
            fixed (byte* start = code)
                for (int i = 0; i < functions.Length; i++)
                {
                    var p = (uint*)(start + i * size);
                    for (int k = 0; k < Code.Length; k++) p[k] = Code[k];
                    *(IntPtr*)(p + Code.Length) = functions[i];
                    *(IntPtr*)(p + Code.Length + 2) = protect;
                }
            var mem = ExecMemory.Place(code);
            if (mem == IntPtr.Zero) return functions;
            var result = new IntPtr[functions.Length];
            for (int i = 0; i < functions.Length; i++)
                if (functions[i] != IntPtr.Zero) result[i] = mem + i * size;
            memory = mem;
            AppLog.Write("jit guard on");
            return result;
        }
        catch (Exception ex)
        {
            AppLog.Write("jit guard: " + ex.Message);
            return functions;
        }
    }

    public static void Free(IntPtr memory) => ExecMemory.Free(memory);
}

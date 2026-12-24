// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;

namespace JPEmuRenamer.Platform;

/// <summary>
/// コア → アプリの呼び出しを、いつもエミュレーションのスレッドのスタックで受けるための橋。
/// Mupen64Plus-Next などは、処理を自前のスタック（コルーチン）で動かし、その上からアプリを呼び返してくる。
/// .NET のメモリ掃除（GC）は、スタックの番地の順番を頼りに呼び出し元をたどるので、
/// 別のスタックにいる間に掃除が始まると、たどり方を誤ってコアが止まったり落ちたりする。
/// そこで、別のスタックから呼ばれたときだけ、元のスタックの空いている所に移ってからアプリの処理を呼び、終わったら戻す。
/// ほかのスレッドから呼ばれたときは、何もせずそのまま呼ぶ。
/// </summary>
internal sealed unsafe class CallbackBridge : IDisposable
{
    /// <summary>エミュレーションのスレッドのスタックの大きさ</summary>
    public const int StackSize = 16 * 1024 * 1024;

    private readonly IntPtr thread;
    private readonly ulong low, high, target;
    private readonly List<IntPtr> blocks = new();

    // Windows はスレッドの情報（TEB）にスタックの範囲を持ち、コルーチンはこれも書き替える。
    // スタックだけを戻すと範囲と食い違って例外の処理ができなくなるので、いっしょに戻す
    private static readonly int[] TebOffsets = { 0x08, 0x10, 0x1478 };
    private readonly ulong[] teb = new ulong[3];

    /// <summary>エミュレーションのスレッドで作る（StackSize の大きさで始めたスレッドであること）</summary>
    public CallbackBridge()
    {
        byte here;
        var top = (ulong)&here;
        high = top + 0x10000;
        low = top - StackSize + 0x40000;
        // コルーチンが動いている間、元のスタックは浅いところで止まっているので、8MB 下は必ず空いている
        target = (top - StackSize / 2) & ~15ul;
        if (OperatingSystem.IsWindows())
        {
            Touch();
            for (int i = 0; i < 3; i++) teb[i] = (ulong)Call(ReadGs(TebOffsets[i]));
        }
        thread = CurrentThread();
    }

    /// <summary>Windows のスタックは上から順に使わないと使えるようにならないので、先に触っておく</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void Touch()
    {
        var p = stackalloc byte[StackSize / 2 + 0x100000];
        for (int i = StackSize / 2 + 0x100000 - 1; i >= 0; i -= 4096) p[i] = 0;
    }

    private static bool Arm => RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    private static IntPtr CurrentThread()
    {
        byte[] code = Arm
            ? Bytes(0xD53BD060 /* mrs x0, tpidrro_el0 */, 0x927DF000 /* and x0, x0, #~7 */, 0xD65F03C0 /* ret */)
            : ReadGs(0x30);
        return Call(code);
    }

    /// <summary>mov rax, gs:[offset] / ret</summary>
    private static byte[] ReadGs(int offset) => new byte[] { 0x65, 0x48, 0x8B, 0x04, 0x25 }.Concat(BitConverter.GetBytes(offset)).Append((byte)0xC3).ToArray();

    private static IntPtr Call(byte[] code)
    {
        var mem = ExecMemory.Place(code);
        if (mem == IntPtr.Zero) return IntPtr.Zero;
        var id = ((delegate* unmanaged[Cdecl]<IntPtr>)mem)();
        ExecMemory.Free(mem);
        return id;
    }

    private static byte[] Bytes(params uint[] words) => MemoryMarshal.AsBytes(words.AsSpan()).ToArray();

    /// <summary>コアに渡す関数を、橋を通るものに替える（作れなければ、そのままの関数を返す）</summary>
    public IntPtr Wrap(void* function)
    {
        if (thread == IntPtr.Zero || Environment.GetEnvironmentVariable("JPEMU_NO_BRIDGE") == "1") return (IntPtr)function;
        var mem = ExecMemory.Place(Arm ? ArmCode((ulong)function, (ulong)thread, low, high, target) : X64Code((ulong)function, (ulong)thread, low, high, target, teb));
        if (mem == IntPtr.Zero) return (IntPtr)function;
        blocks.Add(mem);
        return mem;
    }

    internal static byte[] ArmCode(ulong function, ulong thread, ulong low, ulong high, ulong target)
    {
        var code = Bytes(
            0xA9BE7BFD, //  0 stp x29, x30, [sp, #-32]!
            0x910003FD, //  1 mov x29, sp
            0xF9000BF3, //  2 str x19, [sp, #16]
            0x910003F3, //  3 mov x19, sp
            Ldr(16, 4, 24), // ldr x16, =function
            0xD53BD071, //  5 mrs x17, tpidrro_el0
            0x927DF231, //  6 and x17, x17, #~7
            Ldr(9, 7, 26),  // ldr x9, =thread
            0xEB09023F, //  8 cmp x17, x9
            Branch(1, 9, 18),  // b.ne call
            Ldr(9, 10, 28), // ldr x9, =low
            0xEB09027F, // 11 cmp x19, x9
            Branch(3, 12, 16), // b.lo switch
            Ldr(9, 13, 30), // ldr x9, =high
            0xEB09027F, // 14 cmp x19, x9
            Branch(3, 15, 18), // b.lo call
            Ldr(9, 16, 32), // switch: ldr x9, =target
            0x9100013F, // 17 mov sp, x9
            0xD63F0200, // 18 call: blr x16
            0x9100027F, // 19 mov sp, x19
            0xF9400BF3, // 20 ldr x19, [sp, #16]
            0xA8C27BFD, // 21 ldp x29, x30, [sp], #32
            0xD65F03C0, // 22 ret
            0xD503201F  // 23 nop
        );
        return code.Concat(MemoryMarshal.AsBytes(new[] { function, thread, low, high, target }.AsSpan()).ToArray()).ToArray();

        static uint Ldr(uint reg, int at, int to) => 0x58000000u | (uint)(to - at) << 5 | reg;
        static uint Branch(uint cond, int at, int to) => 0x54000000u | (uint)(to - at) << 5 | cond;
    }

    private static byte[] X64Code(ulong function, ulong thread, ulong low, ulong high, ulong target, ulong[] teb)
    {
        var c = new List<byte>();
        void B(params byte[] b) => c.AddRange(b);
        void Fix(int from) { var d = BitConverter.GetBytes(c.Count - from); for (int i = 0; i < 4; i++) c[from - 4 + i] = d[i]; }
        void Q(ulong v) => c.AddRange(BitConverter.GetBytes(v));
        B(0x53);                                                // push rbx
        B(0x65, 0x48, 0x8B, 0x04, 0x25, 0x30, 0, 0, 0);         // mov rax, gs:[30h]
        B(0x49, 0xBA); Q(thread); B(0x4C, 0x39, 0xD0);          // cmp rax, thread
        B(0x0F, 0x85, 0, 0, 0, 0); int j1 = c.Count;                           // jne direct
        B(0x49, 0xBA); Q(low); B(0x4C, 0x39, 0xD4);             // cmp rsp, low
        B(0x0F, 0x82, 0, 0, 0, 0); int j2 = c.Count;                           // jb switch
        B(0x49, 0xBA); Q(high); B(0x4C, 0x39, 0xD4);            // cmp rsp, high
        B(0x0F, 0x82, 0, 0, 0, 0); int j3 = c.Count;                           // jb direct
        Fix(j2);
        B(0x48, 0x89, 0xE3, 0x48, 0xBC); Q(target);             // mov rbx, rsp / mov rsp, target
        foreach (var o in TebOffsets) { B(0x65, 0xFF, 0x34, 0x25); c.AddRange(BitConverter.GetBytes(o)); } // push gs:[..]
        for (int i = 0; i < 3; i++)                             // mov r10, 元の値 / mov gs:[..], r10
        {
            B(0x49, 0xBA); Q(teb[i]);
            B(0x65, 0x4C, 0x89, 0x14, 0x25); c.AddRange(BitConverter.GetBytes(TebOffsets[i]));
        }
        B(0x48, 0x83, 0xEC, 0x28);                              // sub rsp, 28h
        B(0x48, 0xB8); Q(function); B(0xFF, 0xD0);              // call function
        B(0x48, 0x83, 0xC4, 0x28);                              // add rsp, 28h
        foreach (var o in TebOffsets.Reverse()) { B(0x65, 0x8F, 0x04, 0x25); c.AddRange(BitConverter.GetBytes(o)); } // pop gs:[..]
        B(0x48, 0x89, 0xDC, 0x5B, 0xC3);                        // mov rsp, rbx / pop rbx / ret
        Fix(j1);
        Fix(j3);
        B(0x48, 0x83, 0xEC, 0x20, 0x48, 0xB8); Q(function); B(0xFF, 0xD0); // sub rsp, 20h / call function
        B(0x48, 0x83, 0xC4, 0x20, 0x5B, 0xC3);                  // add rsp, 20h / pop rbx / ret
        return c.ToArray();
    }

    private static readonly Queue<List<IntPtr>> retired = new();

    /// <summary>
    /// すぐには消さない。片付けたあとのコアが、残ったスレッドなどから呼んできても落ちないように、
    /// 橋はしばらく取っておき、16回ぶんより古いものから消す
    /// </summary>
    public void Dispose()
    {
        lock (retired)
        {
            retired.Enqueue(blocks);
            while (retired.Count > 16) foreach (var b in retired.Dequeue()) ExecMemory.Free(b);
        }
    }
}

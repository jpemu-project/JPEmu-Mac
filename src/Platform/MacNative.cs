// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;
using System.Text;

namespace JPEmuRenamer.Platform;

/// <summary>macOS の機能（カーソル・画面・ごみ箱・日本語の読み・キーボードの種類）。Mac で動いているときだけ呼ぶ</summary>
internal static class MacNative
{
    private const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";
    private const string ObjC = "/usr/lib/libobjc.A.dylib";

    // ---------- カーソル ----------

    [StructLayout(LayoutKind.Sequential)] public struct CGPoint { public double X, Y; }
    [DllImport(CG)] private static extern IntPtr CGEventCreate(IntPtr source);
    [DllImport(CG)] private static extern CGPoint CGEventGetLocation(IntPtr e);
    [DllImport(CG)] private static extern int CGWarpMouseCursorPosition(CGPoint p);
    [DllImport(CG)] private static extern int CGAssociateMouseAndMouseCursorPosition(byte connected);
    [DllImport(CG)] private static extern ulong CGEventSourceFlagsState(int state);
    [DllImport(CF)] private static extern void CFRelease(IntPtr o);

    public static CGPoint CursorPosition()
    {
        var e = CGEventCreate(IntPtr.Zero);
        if (e == IntPtr.Zero) return default;
        try { return CGEventGetLocation(e); }
        finally { CFRelease(e); }
    }

    public static void MoveCursor(CGPoint p)
    {
        CGWarpMouseCursorPosition(p);
        // 動かした直後の 0.25 秒間、マウスが止まってしまうのを防ぐ
        CGAssociateMouseAndMouseCursorPosition(1);
    }

    public static bool CapsLockOn => (CGEventSourceFlagsState(0) & 0x10000) != 0;

    // ---------- 画面 ----------

    [DllImport(CG)] private static extern uint CGMainDisplayID();
    [DllImport(CG)] private static extern IntPtr CGDisplayCopyDisplayMode(uint display);
    [DllImport(CG)] private static extern double CGDisplayModeGetRefreshRate(IntPtr mode);
    [DllImport(CG)] private static extern nuint CGDisplayModeGetWidth(IntPtr mode);
    [DllImport(CG)] private static extern nuint CGDisplayModeGetHeight(IntPtr mode);
    [DllImport(CG)] private static extern byte CGDisplayModeIsUsableForDesktopGUI(IntPtr mode);
    [DllImport(CG)] private static extern IntPtr CGDisplayCopyAllDisplayModes(uint display, IntPtr options);
    [DllImport(CG)] private static extern int CGDisplaySetDisplayMode(uint display, IntPtr mode, IntPtr options);
    [DllImport(CG)] private static extern void CGRestorePermanentDisplayConfiguration();
    [DllImport(CF)] private static extern nint CFArrayGetCount(IntPtr a);
    [DllImport(CF)] private static extern IntPtr CFArrayGetValueAtIndex(IntPtr a, nint i);

    public static double RefreshRate()
    {
        var m = CGDisplayCopyDisplayMode(CGMainDisplayID());
        if (m == IntPtr.Zero) return 60;
        try { var r = CGDisplayModeGetRefreshRate(m); return r > 1 ? r : 60; }
        finally { CFRelease(m); }
    }

    /// <summary>主画面のモードを順に見る（pick が true を返したモードに切り替える）</summary>
    private static bool Modes(Func<int, int, int, bool> pick)
    {
        var d = CGMainDisplayID();
        var a = CGDisplayCopyAllDisplayModes(d, IntPtr.Zero);
        if (a == IntPtr.Zero) return false;
        try
        {
            for (nint i = 0; i < CFArrayGetCount(a); i++)
            {
                var m = CFArrayGetValueAtIndex(a, i);
                if (CGDisplayModeIsUsableForDesktopGUI(m) == 0) continue;
                var r = CGDisplayModeGetRefreshRate(m);
                if (pick((int)CGDisplayModeGetWidth(m), (int)CGDisplayModeGetHeight(m), r > 1 ? (int)Math.Round(r) : 60))
                    return CGDisplaySetDisplayMode(d, m, IntPtr.Zero) == 0;
            }
        }
        finally { CFRelease(a); }
        return false;
    }

    public static List<(int w, int h, int f)> DisplayModes()
    {
        var set = new SortedSet<(int, int, int)>();
        Modes((w, h, f) => { if (w >= 640) set.Add((w, h, f)); return false; });
        return set.Reverse().ToList();
    }

    public static bool SetDisplayMode(int w, int h, int f) => Modes((mw, mh, mf) => mw == w && mh == h && mf == f);
    public static void RestoreDisplayMode() => CGRestorePermanentDisplayConfiguration();

    // ---------- キーボードの種類 ----------

    [DllImport(Carbon)] private static extern byte LMGetKbdType();
    [DllImport(Carbon)] private static extern uint KBGetLayoutType(short type);

    /// <summary>日本語配列（JIS）のキーボードか</summary>
    public static bool IsJisKeyboard()
    {
        try { return KBGetLayoutType(LMGetKbdType()) == 0x4A495320; } // 'JIS '
        catch { return false; }
    }

    // ---------- ごみ箱 ----------

    [DllImport(ObjC)] private static extern IntPtr objc_getClass(string name);
    [DllImport(ObjC)] private static extern IntPtr sel_registerName(string name);
    [DllImport(ObjC)] private static extern IntPtr objc_autoreleasePoolPush();
    [DllImport(ObjC)] private static extern void objc_autoreleasePoolPop(IntPtr pool);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr o, IntPtr sel);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr o, IntPtr sel, IntPtr a);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern byte Send3(IntPtr o, IntPtr sel, IntPtr a, IntPtr b, IntPtr c);

    /// <summary>ファイルをごみ箱に入れる。できなければ false（ファイルは残る）</summary>
    public static bool MoveToTrash(string path)
    {
        var pool = objc_autoreleasePoolPush();
        var s = CfString(path);
        try
        {
            var url = Send(objc_getClass("NSURL"), sel_registerName("fileURLWithPath:"), s);
            var fm = Send(objc_getClass("NSFileManager"), sel_registerName("defaultManager"));
            return url != IntPtr.Zero && Send3(fm, sel_registerName("trashItemAtURL:resultingItemURL:error:"), url, IntPtr.Zero, IntPtr.Zero) != 0;
        }
        finally
        {
            CFRelease(s);
            objc_autoreleasePoolPop(pool);
        }
    }

    // ---------- 日本語の読み ----------

    [StructLayout(LayoutKind.Sequential)] private struct CFRange { public nint Location, Length; }
    [DllImport(CF, CharSet = CharSet.Unicode)] private static extern IntPtr CFStringCreateWithCharacters(IntPtr alloc, string chars, nint count);
    [DllImport(CF)] private static extern IntPtr CFStringCreateMutableCopy(IntPtr alloc, nint max, IntPtr s);
    [DllImport(CF)] private static extern nint CFStringGetLength(IntPtr s);
    [DllImport(CF)] private static extern unsafe void CFStringGetCharacters(IntPtr s, CFRange range, char* buf);
    [DllImport(CF)] private static extern byte CFStringTransform(IntPtr s, IntPtr range, IntPtr transform, byte reverse);
    [DllImport(CF)] private static extern IntPtr CFLocaleCreate(IntPtr alloc, IntPtr id);
    [DllImport(CF)] private static extern IntPtr CFStringTokenizerCreate(IntPtr alloc, IntPtr s, CFRange range, nuint options, IntPtr locale);
    [DllImport(CF)] private static extern nuint CFStringTokenizerAdvanceToNextToken(IntPtr t);
    [DllImport(CF)] private static extern CFRange CFStringTokenizerGetCurrentTokenRange(IntPtr t);
    [DllImport(CF)] private static extern IntPtr CFStringTokenizerCopyCurrentTokenAttribute(IntPtr t, nuint attribute);

    private static IntPtr CfString(string s) => CFStringCreateWithCharacters(IntPtr.Zero, s, s.Length);

    private static unsafe string FromCf(IntPtr s)
    {
        int n = (int)CFStringGetLength(s);
        var buf = new char[n];
        fixed (char* p = buf) CFStringGetCharacters(s, new CFRange { Length = n }, p);
        return new string(buf);
    }

    private static bool HasKanji(string s) => s.Any(c => c is >= '一' and <= '鿿' or '々');

    /// <summary>漢字の読みを、macOS の言葉の区切り（CFStringTokenizer）で求める。漢字を含まない部分はそのまま残す</summary>
    public static string? Reading(string text)
    {
        var src = CfString(text);
        var ja = CfString("ja");
        var locale = CFLocaleCreate(IntPtr.Zero, ja);
        var toHiragana = CfString("Latin-Hiragana");
        var tok = CFStringTokenizerCreate(IntPtr.Zero, src, new CFRange { Length = text.Length }, 4 /* WordBoundary */, locale);
        try
        {
            if (tok == IntPtr.Zero) return null;
            var sb = new StringBuilder();
            int at = 0;
            while (CFStringTokenizerAdvanceToNextToken(tok) != 0)
            {
                var r = CFStringTokenizerGetCurrentTokenRange(tok);
                if (r.Location < at || r.Length <= 0) continue;
                sb.Append(text, at, (int)r.Location - at);
                var part = text.Substring((int)r.Location, (int)r.Length);
                at = (int)(r.Location + r.Length);
                if (HasKanji(part))
                {
                    var latin = CFStringTokenizerCopyCurrentTokenAttribute(tok, 1 << 16 /* LatinTranscription */);
                    if (latin != IntPtr.Zero)
                    {
                        var m = CFStringCreateMutableCopy(IntPtr.Zero, 0, latin);
                        if (CFStringTransform(m, IntPtr.Zero, toHiragana, 0) != 0) part = FromCf(m);
                        CFRelease(m);
                        CFRelease(latin);
                    }
                }
                sb.Append(part);
            }
            sb.Append(text, at, text.Length - at);
            return sb.ToString();
        }
        finally
        {
            if (tok != IntPtr.Zero) CFRelease(tok);
            CFRelease(toHiragana);
            CFRelease(locale);
            CFRelease(ja);
            CFRelease(src);
        }
    }

    // ---------- リンク ----------

    [DllImport("libc", SetLastError = true)]
    private static extern int link([MarshalAs(UnmanagedType.LPUTF8Str)] string existing, [MarshalAs(UnmanagedType.LPUTF8Str)] string created);
    public static bool HardLink(string existing, string created) => link(existing, created) == 0;
}

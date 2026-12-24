// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;

namespace JPEmuRenamer.Emulation;

/// <summary>
/// ハードウェア描画（OpenGL）のコア向けの描画環境。
/// 画面に出ない OpenGL の文脈を作り、フレームバッファ（FBO）にコアが描いた結果を読み出して画面に渡す。
/// 作成・使用・破棄はすべてエミュレーションスレッドで行う。
/// Mac では CGL（最大 4.1 Core）、動作確認用の Windows では WGL を使う。
/// </summary>
public sealed unsafe class GlContext : IDisposable
{
    private const uint GL_TEXTURE_2D = 0x0DE1, GL_RGBA8 = 0x8058, GL_RGBA = 0x1908, GL_BGRA = 0x80E1, GL_UNSIGNED_BYTE = 0x1401,
        GL_UNSIGNED_INT_8_8_8_8_REV = 0x8367,
        GL_FRAMEBUFFER = 0x8D40, GL_READ_FRAMEBUFFER = 0x8CA8, GL_RENDERBUFFER = 0x8D41, GL_COLOR_ATTACHMENT0 = 0x8CE0,
        GL_DEPTH_STENCIL_ATTACHMENT = 0x821A, GL_DEPTH_ATTACHMENT = 0x8D00, GL_DEPTH24_STENCIL8 = 0x88F0,
        GL_DEPTH_COMPONENT24 = 0x81A6, GL_PACK_ALIGNMENT = 0x0D05, GL_PACK_ROW_LENGTH = 0x0D02, GL_PACK_SKIP_ROWS = 0x0D03, GL_PACK_SKIP_PIXELS = 0x0D04,
        GL_PIXEL_PACK_BUFFER = 0x88EB, GL_PIXEL_UNPACK_BUFFER = 0x88EC, GL_TEXTURE_MIN_FILTER = 0x2801, GL_TEXTURE_MAG_FILTER = 0x2800,
        GL_NEAREST = 0x2600, GL_FRAMEBUFFER_COMPLETE = 0x8CD5, GL_VERSION = 0x1F02, GL_RENDERER = 0x1F01;

    private interface IBackend : IDisposable
    {
        IntPtr Proc(string name);
    }

    private readonly IBackend backend;
    private uint fbo, colorTex, depthRb;
    private int fbWidth, fbHeight;
    private int[] readBuffer = Array.Empty<int>();

    private readonly delegate* unmanaged<int, int, int, int, uint, uint, void*, void> glReadPixels;
    private readonly delegate* unmanaged<uint, int, void> glPixelStorei;
    private readonly delegate* unmanaged<int, uint*, void> glGenTextures;
    private readonly delegate* unmanaged<int, uint*, void> glDeleteTextures;
    private readonly delegate* unmanaged<uint, uint, void> glBindTexture;
    private readonly delegate* unmanaged<uint, uint, int, void> glTexParameteri;
    private readonly delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void> glTexImage2D;
    private readonly delegate* unmanaged<void> glFinish;
    private readonly delegate* unmanaged<uint, byte*> glGetString;
    private readonly delegate* unmanaged<uint, uint, void> glBindBuffer;
    private readonly delegate* unmanaged<int, uint*, void> glGenFramebuffers;
    private readonly delegate* unmanaged<int, uint*, void> glDeleteFramebuffers;
    private readonly delegate* unmanaged<uint, uint, void> glBindFramebuffer;
    private readonly delegate* unmanaged<uint, uint, uint, uint, int, void> glFramebufferTexture2D;
    private readonly delegate* unmanaged<int, uint*, void> glGenRenderbuffers;
    private readonly delegate* unmanaged<int, uint*, void> glDeleteRenderbuffers;
    private readonly delegate* unmanaged<uint, uint, void> glBindRenderbuffer;
    private readonly delegate* unmanaged<uint, uint, int, int, void> glRenderbufferStorage;
    private readonly delegate* unmanaged<uint, uint, uint, uint, void> glFramebufferRenderbuffer;
    private readonly delegate* unmanaged<uint, uint> glCheckFramebufferStatus;

    public bool Depth { get; }
    public bool Stencil { get; }
    public bool BottomLeftOrigin { get; }
    public uint Framebuffer => fbo;
    /// <summary>OpenGL の版と、描画している部品の名前（調査用）</summary>
    public string Description { get; }

    public GlContext(RetroHwRenderCallback hw, int width, int height, bool modern = false)
    {
        Depth = hw.Depth != 0;
        Stencil = hw.Stencil != 0;
        BottomLeftOrigin = hw.BottomLeftOrigin != 0;
        backend = OperatingSystem.IsMacOS() ? new Cgl(hw, modern) : new Wgl(hw);
        try
        {
            glReadPixels = (delegate* unmanaged<int, int, int, int, uint, uint, void*, void>)Need("glReadPixels");
            glPixelStorei = (delegate* unmanaged<uint, int, void>)Need("glPixelStorei");
            glGenTextures = (delegate* unmanaged<int, uint*, void>)Need("glGenTextures");
            glDeleteTextures = (delegate* unmanaged<int, uint*, void>)Need("glDeleteTextures");
            glBindTexture = (delegate* unmanaged<uint, uint, void>)Need("glBindTexture");
            glTexParameteri = (delegate* unmanaged<uint, uint, int, void>)Need("glTexParameteri");
            glTexImage2D = (delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void>)Need("glTexImage2D");
            glFinish = (delegate* unmanaged<void>)Need("glFinish");
            glGetString = (delegate* unmanaged<uint, byte*>)Need("glGetString");
            glBindBuffer = (delegate* unmanaged<uint, uint, void>)Need("glBindBuffer");
            // 2.1 の文脈（Mac の古い互換用）では、FBO の関数は名前の後ろに EXT が付く
            glGenFramebuffers = (delegate* unmanaged<int, uint*, void>)Need("glGenFramebuffers", "glGenFramebuffersEXT");
            glDeleteFramebuffers = (delegate* unmanaged<int, uint*, void>)Need("glDeleteFramebuffers", "glDeleteFramebuffersEXT");
            glBindFramebuffer = (delegate* unmanaged<uint, uint, void>)Need("glBindFramebuffer", "glBindFramebufferEXT");
            glFramebufferTexture2D = (delegate* unmanaged<uint, uint, uint, uint, int, void>)Need("glFramebufferTexture2D", "glFramebufferTexture2DEXT");
            glGenRenderbuffers = (delegate* unmanaged<int, uint*, void>)Need("glGenRenderbuffers", "glGenRenderbuffersEXT");
            glDeleteRenderbuffers = (delegate* unmanaged<int, uint*, void>)Need("glDeleteRenderbuffers", "glDeleteRenderbuffersEXT");
            glBindRenderbuffer = (delegate* unmanaged<uint, uint, void>)Need("glBindRenderbuffer", "glBindRenderbufferEXT");
            glRenderbufferStorage = (delegate* unmanaged<uint, uint, int, int, void>)Need("glRenderbufferStorage", "glRenderbufferStorageEXT");
            glFramebufferRenderbuffer = (delegate* unmanaged<uint, uint, uint, uint, void>)Need("glFramebufferRenderbuffer", "glFramebufferRenderbufferEXT");
            glCheckFramebufferStatus = (delegate* unmanaged<uint, uint>)Need("glCheckFramebufferStatus", "glCheckFramebufferStatusEXT");
            Description = Marshal.PtrToStringUTF8((IntPtr)glGetString(GL_VERSION)) + " / " + Marshal.PtrToStringUTF8((IntPtr)glGetString(GL_RENDERER));
            // 新しい形（Core）では、頂点の入れ物（VAO）が無いと何も描けない。コアが用意しないときのために1つ選んでおく
            if (OperatingSystem.IsMacOS() && backend.Proc("glGenVertexArrays") is var gen && gen != IntPtr.Zero && !Description.StartsWith("2."))
            {
                uint vao;
                ((delegate* unmanaged<int, uint*, void>)gen)(1, &vao);
                ((delegate* unmanaged<uint, void>)Need("glBindVertexArray"))(vao);
            }
            Resize(width, height);
        }
        catch
        {
            backend.Dispose();
            throw;
        }
    }

    private IntPtr Need(string name, string? alt = null)
    {
        var p = backend.Proc(name);
        if (p == IntPtr.Zero && alt != null) p = backend.Proc(alt);
        return p != IntPtr.Zero ? p : throw new NotSupportedException("OpenGL: " + name);
    }

    /// <summary>コア向けの関数アドレス</summary>
    public IntPtr Proc(string name) => backend.Proc(name);

    /// <summary>描画先の大きさを変える（コアの最大解像度に合わせる）</summary>
    public void Resize(int width, int height)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        if (width == fbWidth && height == fbHeight && fbo != 0) return;
        DeleteFramebuffer();
        fbWidth = width;
        fbHeight = height;

        uint t, f, r;
        glBindBuffer(GL_PIXEL_UNPACK_BUFFER, 0);
        glGenTextures(1, &t);
        colorTex = t;
        glBindTexture(GL_TEXTURE_2D, colorTex);
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_NEAREST);
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_NEAREST);
        glTexImage2D(GL_TEXTURE_2D, 0, (int)GL_RGBA8, width, height, 0, GL_RGBA, GL_UNSIGNED_BYTE, null);
        glBindTexture(GL_TEXTURE_2D, 0);

        glGenFramebuffers(1, &f);
        fbo = f;
        glBindFramebuffer(GL_FRAMEBUFFER, fbo);
        glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, colorTex, 0);

        if (Depth || Stencil)
        {
            glGenRenderbuffers(1, &r);
            depthRb = r;
            glBindRenderbuffer(GL_RENDERBUFFER, depthRb);
            glRenderbufferStorage(GL_RENDERBUFFER, Stencil ? GL_DEPTH24_STENCIL8 : GL_DEPTH_COMPONENT24, width, height);
            glFramebufferRenderbuffer(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, GL_RENDERBUFFER, depthRb);
            if (Stencil) glFramebufferRenderbuffer(GL_FRAMEBUFFER, 0x8D20 /* STENCIL_ATTACHMENT */, GL_RENDERBUFFER, depthRb);
            glBindRenderbuffer(GL_RENDERBUFFER, 0);
        }

        if (glCheckFramebufferStatus(GL_FRAMEBUFFER) != GL_FRAMEBUFFER_COMPLETE)
            throw new NotSupportedException("OpenGL framebuffer is incomplete.");
        // Mac の見えない文脈には 0 番の描画先が無いので、コアが何も選ばずに描いてもよいよう、FBO を選んだままにする
        glBindFramebuffer(GL_FRAMEBUFFER, OperatingSystem.IsMacOS() ? fbo : 0);
    }

    /// <summary>コアが描いた w×h を BGRA32（上が先頭）で dest に読み出す</summary>
    public void ReadFrame(int w, int h, int[] dest, int destStride)
    {
        w = Math.Min(w, fbWidth);
        h = Math.Min(h, fbHeight);
        glBindFramebuffer(GL_READ_FRAMEBUFFER, fbo);
        // コアが読み出しの設定を変えたままのことがあるので、毎回そろえる
        glBindBuffer(GL_PIXEL_PACK_BUFFER, 0);
        glPixelStorei(GL_PACK_ALIGNMENT, 4);
        glPixelStorei(GL_PACK_ROW_LENGTH, 0);
        glPixelStorei(GL_PACK_SKIP_ROWS, 0);
        glPixelStorei(GL_PACK_SKIP_PIXELS, 0);
        if (readBuffer.Length < w * h) readBuffer = new int[w * h];
        fixed (int* p = readBuffer)
            glReadPixels(0, 0, w, h, GL_BGRA, GL_UNSIGNED_INT_8_8_8_8_REV, p);
        glBindFramebuffer(GL_READ_FRAMEBUFFER, OperatingSystem.IsMacOS() ? fbo : 0);

        for (int y = 0; y < h; y++)
        {
            int src = (BottomLeftOrigin ? h - 1 - y : y) * w, o = y * destStride;
            // 読み出した値はアルファが0のことがあるので不透明にする
            for (int x = 0; x < w; x++) dest[o + x] = readBuffer[src + x] | unchecked((int)0xFF000000);
        }
    }

    private void DeleteFramebuffer()
    {
        uint v;
        if (fbo != 0) { v = fbo; glDeleteFramebuffers(1, &v); fbo = 0; }
        if (colorTex != 0) { v = colorTex; glDeleteTextures(1, &v); colorTex = 0; }
        if (depthRb != 0) { v = depthRb; glDeleteRenderbuffers(1, &v); depthRb = 0; }
    }

    public void Dispose()
    {
        try
        {
            DeleteFramebuffer();
            glFinish();
        }
        catch { }
        backend.Dispose();
    }

    // ---------- macOS（CGL） ----------

    private sealed class Cgl : IBackend
    {
        private const string Lib = "/System/Library/Frameworks/OpenGL.framework/OpenGL";
        [DllImport(Lib)] private static extern int CGLChoosePixelFormat(int* attribs, IntPtr* pix, int* count);
        [DllImport(Lib)] private static extern int CGLDestroyPixelFormat(IntPtr pix);
        [DllImport(Lib)] private static extern int CGLCreateContext(IntPtr pix, IntPtr share, IntPtr* ctx);
        [DllImport(Lib)] private static extern int CGLDestroyContext(IntPtr ctx);
        [DllImport(Lib)] private static extern int CGLSetCurrentContext(IntPtr ctx);

        private readonly IntPtr lib;
        private IntPtr ctx;

        public Cgl(RetroHwRenderCallback hw, bool modern)
        {
            lib = NativeLibrary.Load(Lib);
            bool core = hw.ContextType == Retro.HwContextOpenGlCore || hw.VersionMajor >= 3 || modern;
            bool gl4 = hw.VersionMajor > 3 || hw.VersionMajor == 3 && hw.VersionMinor > 2;
            // Mac の OpenGL は、3.2 以上は Core だけ（最大 4.1）。まず 4.1、だめなら 3.2。古い版を求めるコアには 2.1 を渡す
            int[] profiles = !core ? new[] { 0x1000 } : gl4 || hw.VersionMajor == 0 ? new[] { 0x4100, 0x3200 } : new[] { 0x3200, 0x4100 };
            foreach (var profile in profiles)
                foreach (var accelerated in new[] { true, false })
                    if (Create(profile, accelerated)) return;
            throw new NotSupportedException("CGLCreateContext failed");
        }

        private bool Create(int profile, bool accelerated)
        {
            int* a = stackalloc int[12];
            int n = 0;
            a[n++] = 99; a[n++] = profile;            // kCGLPFAOpenGLProfile
            a[n++] = 8; a[n++] = 24;                  // ColorSize
            a[n++] = 11; a[n++] = 8;                  // AlphaSize
            if (accelerated) a[n++] = 73;             // Accelerated
            a[n] = 0;
            IntPtr pix, c;
            int count;
            if (CGLChoosePixelFormat(a, &pix, &count) != 0 || pix == IntPtr.Zero) return false;
            int err = CGLCreateContext(pix, IntPtr.Zero, &c);
            CGLDestroyPixelFormat(pix);
            if (err != 0) return false;
            if (CGLSetCurrentContext(c) != 0) { CGLDestroyContext(c); return false; }
            ctx = c;
            return true;
        }

        public IntPtr Proc(string name) => NativeLibrary.TryGetExport(lib, name, out var p) ? p : IntPtr.Zero;

        public void Dispose()
        {
            if (ctx == IntPtr.Zero) return;
            CGLSetCurrentContext(IntPtr.Zero);
            CGLDestroyContext(ctx);
            ctx = IntPtr.Zero;
        }
    }

    // ---------- Windows（WGL。動作確認用） ----------

    private sealed class Wgl : IBackend
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct PIXELFORMATDESCRIPTOR
        {
            public ushort nSize, nVersion;
            public uint dwFlags;
            public byte iPixelType, cColorBits, cRedBits, cRedShift, cGreenBits, cGreenShift, cBlueBits, cBlueShift,
                cAlphaBits, cAlphaShift, cAccumBits, cAccumRedBits, cAccumGreenBits, cAccumBlueBits, cAccumAlphaBits,
                cDepthBits, cStencilBits, cAuxBuffers, iLayerType, bReserved;
            public uint dwLayerMask, dwVisibleMask, dwDamageMask;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName, int style, int x, int y, int w, int h,
            IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
        [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("gdi32.dll")] private static extern int ChoosePixelFormat(IntPtr dc, ref PIXELFORMATDESCRIPTOR pfd);
        [DllImport("gdi32.dll")] private static extern bool SetPixelFormat(IntPtr dc, int format, ref PIXELFORMATDESCRIPTOR pfd);
        [DllImport("opengl32.dll")] private static extern IntPtr wglCreateContext(IntPtr dc);
        [DllImport("opengl32.dll")] private static extern bool wglMakeCurrent(IntPtr dc, IntPtr rc);
        [DllImport("opengl32.dll")] private static extern bool wglDeleteContext(IntPtr rc);
        [DllImport("opengl32.dll", CharSet = CharSet.Ansi)] private static extern IntPtr wglGetProcAddress(string name);

        private readonly IntPtr hwnd, dc, lib;
        private IntPtr rc;

        public Wgl(RetroHwRenderCallback hw)
        {
            hwnd = CreateWindowEx(0, "STATIC", "JPEmuGL", 0, 0, 0, 16, 16, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (hwnd == IntPtr.Zero) throw new InvalidOperationException("CreateWindowEx failed");
            dc = GetDC(hwnd);
            var pfd = new PIXELFORMATDESCRIPTOR
            {
                nSize = (ushort)sizeof(PIXELFORMATDESCRIPTOR), nVersion = 1, dwFlags = 0x4 | 0x20 | 0x1,
                cColorBits = 32, cDepthBits = 24, cStencilBits = 8
            };
            int pf = ChoosePixelFormat(dc, ref pfd);
            if (pf == 0 || !SetPixelFormat(dc, pf, ref pfd)) throw new InvalidOperationException("SetPixelFormat failed");
            var legacy = wglCreateContext(dc);
            if (legacy == IntPtr.Zero || !wglMakeCurrent(dc, legacy)) throw new InvalidOperationException("wglCreateContext failed");
            rc = legacy;
            var create = (delegate* unmanaged<IntPtr, IntPtr, int*, IntPtr>)wglGetProcAddress("wglCreateContextAttribsARB");
            // Mac と同じ条件（3 以上は Core だけ）で確かめる
            if (create != null && (hw.ContextType == Retro.HwContextOpenGlCore || hw.VersionMajor >= 3))
            {
                int* attribs = stackalloc int[]
                {
                    0x2091, (int)Math.Max(3, hw.VersionMajor), 0x2092, hw.VersionMajor < 3 ? 2 : (int)hw.VersionMinor, 0x9126, 1, 0
                };
                var modern = create(dc, IntPtr.Zero, attribs);
                if (modern != IntPtr.Zero)
                {
                    wglMakeCurrent(dc, modern);
                    wglDeleteContext(legacy);
                    rc = modern;
                }
            }
            lib = NativeLibrary.Load("opengl32.dll");
        }

        public IntPtr Proc(string name)
        {
            var p = wglGetProcAddress(name);
            if ((long)p is 0 or 1 or 2 or 3 or -1) NativeLibrary.TryGetExport(lib, name, out p);
            return p;
        }

        public void Dispose()
        {
            if (rc != IntPtr.Zero)
            {
                wglMakeCurrent(IntPtr.Zero, IntPtr.Zero);
                wglDeleteContext(rc);
                rc = IntPtr.Zero;
            }
            ReleaseDC(hwnd, dc);
            DestroyWindow(hwnd);
        }
    }
}

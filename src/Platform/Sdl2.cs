// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using System.Runtime.InteropServices;

namespace JPEmuRenamer.Platform;

/// <summary>音とゲームパッドに使う SDL2 の関数。使うものだけを直接呼ぶ</summary>
internal static unsafe partial class Sdl2
{
    private const string Lib = "SDL2";

    public const uint InitAudio = 0x10, InitJoystick = 0x200, InitGameController = 0x2000;
    /// <summary>音の初期化（エミュレーションのスレッド）とパッドの初期化（画面のスレッド）が重ならないようにする</summary>
    public static readonly object InitLock = new();

    static Sdl2()
    {
        NativeLibrary.SetDllImportResolver(typeof(Sdl2).Assembly, Resolve);
    }

    private static IntPtr sdl;

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? path)
    {
        if (name != Lib) return IntPtr.Zero;
        if (sdl != IntPtr.Zero) return sdl;
        string[] files = OperatingSystem.IsMacOS()
            ? new[] { "libSDL2-2.0.dylib", "libSDL2.dylib", "runtimes/osx/native/libSDL2-2.0.dylib" }
            : new[] { "SDL2.dll", "runtimes/win-x64/native/SDL2.dll" };
        foreach (var f in files)
            if (NativeLibrary.TryLoad(System.IO.Path.Combine(AppContext.BaseDirectory, f), out sdl)) return sdl;
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct AudioSpec
    {
        public int Freq;
        public ushort Format;
        public byte Channels, Silence;
        public ushort Samples, Padding;
        public uint Size;
        public delegate* unmanaged[Cdecl]<void*, byte*, int, void> Callback;
        public void* UserData;
    }

    public const ushort AudioF32 = 0x8120;

    [DllImport(Lib, EntryPoint = "SDL_InitSubSystem", CallingConvention = CallingConvention.Cdecl)] public static extern int InitSubSystem(uint flags);
    [DllImport(Lib, EntryPoint = "SDL_QuitSubSystem", CallingConvention = CallingConvention.Cdecl)] public static extern void QuitSubSystem(uint flags);
    [DllImport(Lib, EntryPoint = "SDL_SetMainReady", CallingConvention = CallingConvention.Cdecl)] public static extern void SetMainReady();
    [DllImport(Lib, EntryPoint = "SDL_GetError", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr GetErrorPtr();
    [DllImport(Lib, EntryPoint = "SDL_SetHint", CallingConvention = CallingConvention.Cdecl)]
    public static extern int SetHint([MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);

    [DllImport(Lib, EntryPoint = "SDL_GetNumAudioDevices", CallingConvention = CallingConvention.Cdecl)] public static extern int GetNumAudioDevices(int capture);
    [DllImport(Lib, EntryPoint = "SDL_GetAudioDeviceName", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr GetAudioDeviceNamePtr(int index, int capture);
    [DllImport(Lib, EntryPoint = "SDL_OpenAudioDevice", CallingConvention = CallingConvention.Cdecl)]
    public static extern uint OpenAudioDevice([MarshalAs(UnmanagedType.LPUTF8Str)] string? device, int capture, AudioSpec* want, AudioSpec* got, int allowedChanges);
    [DllImport(Lib, EntryPoint = "SDL_PauseAudioDevice", CallingConvention = CallingConvention.Cdecl)] public static extern void PauseAudioDevice(uint dev, int pause);
    [DllImport(Lib, EntryPoint = "SDL_CloseAudioDevice", CallingConvention = CallingConvention.Cdecl)] public static extern void CloseAudioDevice(uint dev);

    [DllImport(Lib, EntryPoint = "SDL_PumpEvents", CallingConvention = CallingConvention.Cdecl)] public static extern void PumpEvents();
    [DllImport(Lib, EntryPoint = "SDL_FlushEvents", CallingConvention = CallingConvention.Cdecl)] public static extern void FlushEvents(uint min, uint max);
    [DllImport(Lib, EntryPoint = "SDL_JoystickUpdate", CallingConvention = CallingConvention.Cdecl)] public static extern void JoystickUpdate();
    [DllImport(Lib, EntryPoint = "SDL_NumJoysticks", CallingConvention = CallingConvention.Cdecl)] public static extern int NumJoysticks();
    [DllImport(Lib, EntryPoint = "SDL_JoystickGetDeviceInstanceID", CallingConvention = CallingConvention.Cdecl)] public static extern int JoystickGetDeviceInstanceID(int index);
    [DllImport(Lib, EntryPoint = "SDL_IsGameController", CallingConvention = CallingConvention.Cdecl)] public static extern int IsGameController(int index);
    [DllImport(Lib, EntryPoint = "SDL_GameControllerOpen", CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr GameControllerOpen(int index);
    [DllImport(Lib, EntryPoint = "SDL_GameControllerClose", CallingConvention = CallingConvention.Cdecl)] public static extern void GameControllerClose(IntPtr c);
    [DllImport(Lib, EntryPoint = "SDL_GameControllerGetJoystick", CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr GameControllerGetJoystick(IntPtr c);
    [DllImport(Lib, EntryPoint = "SDL_GameControllerName", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr GameControllerNamePtr(IntPtr c);
    [DllImport(Lib, EntryPoint = "SDL_GameControllerGetButton", CallingConvention = CallingConvention.Cdecl)] public static extern byte GameControllerGetButton(IntPtr c, int button);
    [DllImport(Lib, EntryPoint = "SDL_GameControllerGetAxis", CallingConvention = CallingConvention.Cdecl)] public static extern short GameControllerGetAxis(IntPtr c, int axis);
    [DllImport(Lib, EntryPoint = "SDL_GameControllerRumble", CallingConvention = CallingConvention.Cdecl)] public static extern int GameControllerRumble(IntPtr c, ushort low, ushort high, uint ms);
    [DllImport(Lib, EntryPoint = "SDL_JoystickOpen", CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr JoystickOpen(int index);
    [DllImport(Lib, EntryPoint = "SDL_JoystickClose", CallingConvention = CallingConvention.Cdecl)] public static extern void JoystickClose(IntPtr j);
    [DllImport(Lib, EntryPoint = "SDL_JoystickName", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JoystickNamePtr(IntPtr j);
    [DllImport(Lib, EntryPoint = "SDL_JoystickNumButtons", CallingConvention = CallingConvention.Cdecl)] public static extern int JoystickNumButtons(IntPtr j);
    [DllImport(Lib, EntryPoint = "SDL_JoystickNumAxes", CallingConvention = CallingConvention.Cdecl)] public static extern int JoystickNumAxes(IntPtr j);
    [DllImport(Lib, EntryPoint = "SDL_JoystickNumHats", CallingConvention = CallingConvention.Cdecl)] public static extern int JoystickNumHats(IntPtr j);
    [DllImport(Lib, EntryPoint = "SDL_JoystickGetButton", CallingConvention = CallingConvention.Cdecl)] public static extern byte JoystickGetButton(IntPtr j, int i);
    [DllImport(Lib, EntryPoint = "SDL_JoystickGetAxis", CallingConvention = CallingConvention.Cdecl)] public static extern short JoystickGetAxis(IntPtr j, int i);
    [DllImport(Lib, EntryPoint = "SDL_JoystickGetHat", CallingConvention = CallingConvention.Cdecl)] public static extern byte JoystickGetHat(IntPtr j, int i);

    private static string? Text(IntPtr p) => p == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(p);
    public static string GetError() => Text(GetErrorPtr()) ?? "";
    public static string? GetAudioDeviceName(int index) => Text(GetAudioDeviceNamePtr(index, 0));
    public static string? GameControllerName(IntPtr c) => Text(GameControllerNamePtr(c));
    public static string? JoystickName(IntPtr j) => Text(JoystickNamePtr(j));
}

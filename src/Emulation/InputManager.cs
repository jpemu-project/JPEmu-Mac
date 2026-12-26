// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using JPEmuRenamer.Models;
using JPEmuRenamer.Platform;
using AvKey = Avalonia.Input.Key;

namespace JPEmuRenamer.Emulation;

/// <summary>
/// キーボードとゲームパッドの状態を集める。
/// パッドの認識はSDL2（Xbox・Switch Proコントローラー・DualSenseなど）。Mac ではパッドの知らせが画面のスレッドに届くので、
/// 画面のスレッドのタイマーで約125回/秒読み取り、最新の状態を保持する。
/// キーボードとマウスのボタンは、このアプリのウィンドウに届いた分だけを受け取る（ほかのアプリの入力は読まない）。
/// キーの番号は、設定を Windows版とそろえるため、Windows の仮想キー（VK）で持つ。
/// </summary>
public sealed class InputManager : IDisposable
{
    public static InputManager Instance { get; } = new();

    public const int MaxButtons = 21;
    public const int MaxAxes = 6;

    /// <summary>パッド1台分の状態</summary>
    public sealed class Pad
    {
        public int InstanceId;
        public string Name = "";
        public bool IsController;
        public readonly bool[] Buttons = new bool[MaxButtons];
        public readonly short[] Axes = new short[MaxAxes];
        public bool[] JoyButtons = Array.Empty<bool>();
        public short[] JoyAxes = Array.Empty<short>();
        public byte[] JoyHats = Array.Empty<byte>();
        internal IntPtr Controller;
        internal IntPtr Joystick;
    }

    private readonly object gate = new();
    private readonly bool[] keys = new bool[256];
    private List<Pad> pads = new();
    private DispatcherTimer? timer;
    private bool sdlReady;
    private int users;

    public double DeadzoneRatio { get; set; } = 0.25;

    private InputManager() { }

    /// <summary>使い始める（参照カウント）。プレイ画面や割り当て画面が開いている間だけ動かす</summary>
    public void Acquire()
    {
        lock (gate) users++;
        Dispatcher.UIThread.Post(StartOrStop, DispatcherPriority.Input);
    }

    public void Release()
    {
        lock (gate) users = Math.Max(0, users - 1);
        Dispatcher.UIThread.Post(StartOrStop, DispatcherPriority.Input);
    }

    public void Dispose()
    {
        lock (gate) users = 0;
        StartOrStop();
    }

    private readonly Stopwatch lastScan = new();

    private void StartOrStop()
    {
        bool need;
        lock (gate) need = users > 0;
        if (need == (timer != null)) return;
        if (!need)
        {
            timer!.Stop();
            timer = null;
            foreach (var p in pads) ClosePad(p);
            lock (gate) pads = new List<Pad>();
            return;
        }
        InitSdl();
        lastScan.Reset();
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(8), DispatcherPriority.Input, (_, _) => Tick());
        timer.Start();
    }

    private void InitSdl()
    {
        if (sdlReady) return;
        try
        {
            Sdl2.SetMainReady();
            Sdl2.SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1");
            Sdl2.SetHint("SDL_JOYSTICK_HIDAPI_PS4_RUMBLE", "1");
            Sdl2.SetHint("SDL_JOYSTICK_HIDAPI_PS5_RUMBLE", "1");
            Sdl2.SetHint("SDL_JOYSTICK_RAWINPUT", "0");
            int r;
            lock (Sdl2.InitLock) r = Sdl2.InitSubSystem(Sdl2.InitGameController | Sdl2.InitJoystick);
            if (r != 0)
            {
                InitError = Sdl2.GetError();
                AppLog.Write("SDL_Init failed: " + InitError);
                return;
            }
            InitError = null;
            sdlReady = true;
        }
        catch (Exception ex)
        {
            // SDL2 が読めなくてもキーボードは使えるようにする。黙って続けず、割り当て画面に理由を出す（#22）
            InitError = ex.GetType().Name + ": " + ex.Message;
            AppLog.Write(ex.ToString());
        }
    }

    private void Tick()
    {
        if (!sdlReady) return;
        try
        {
            Sdl2.PumpEvents();
            Sdl2.FlushEvents(0, uint.MaxValue);
            if (!lastScan.IsRunning || lastScan.ElapsedMilliseconds > 1000)
            {
                Rescan();
                lastScan.Restart();
            }
            ReadPads(WindowActive);
            while (rumbles.TryDequeue(out var r))
                if (r.pad.Controller != IntPtr.Zero) Sdl2.GameControllerRumble(r.pad.Controller, r.low, r.high, r.ms);
        }
        catch (Exception ex) { AppLog.Write("pad: " + ex); }
    }

    private void Rescan()
    {
        int n = Sdl2.NumJoysticks();
        var current = new List<Pad>();
        var old = pads;
        for (int i = 0; i < n; i++)
        {
            int id = Sdl2.JoystickGetDeviceInstanceID(i);
            var existing = old.FirstOrDefault(p => p.InstanceId == id);
            if (existing != null)
            {
                current.Add(existing);
                continue;
            }
            var pad = new Pad { InstanceId = id };
            if (Sdl2.IsGameController(i) != 0)
            {
                pad.Controller = Sdl2.GameControllerOpen(i);
                if (pad.Controller == IntPtr.Zero) continue;
                pad.IsController = true;
                pad.Joystick = Sdl2.GameControllerGetJoystick(pad.Controller);
                pad.Name = Sdl2.GameControllerName(pad.Controller) ?? "Controller";
            }
            else
            {
                pad.Joystick = Sdl2.JoystickOpen(i);
                if (pad.Joystick == IntPtr.Zero) continue;
                pad.Name = Sdl2.JoystickName(pad.Joystick) ?? "Joystick";
            }
            pad.JoyButtons = new bool[Math.Max(0, Sdl2.JoystickNumButtons(pad.Joystick))];
            pad.JoyAxes = new short[Math.Max(0, Sdl2.JoystickNumAxes(pad.Joystick))];
            pad.JoyHats = new byte[Math.Max(0, Sdl2.JoystickNumHats(pad.Joystick))];
            AppLog.Write($"pad: {pad.Name} controller={pad.IsController}");
            current.Add(pad);
        }
        foreach (var p in old.Where(o => !current.Contains(o))) ClosePad(p);
        lock (gate) pads = current;
    }

    private static void ClosePad(Pad p)
    {
        if (p.Controller != IntPtr.Zero) Sdl2.GameControllerClose(p.Controller);
        else if (p.Joystick != IntPtr.Zero) Sdl2.JoystickClose(p.Joystick);
        p.Controller = p.Joystick = IntPtr.Zero;
    }

    /// <param name="active">このアプリが前面にあるか。ほかのアプリをパッドで操作しているときに、ゲームが動かないように、false なら離したことにする</param>
    private void ReadPads(bool active)
    {
        var list = pads;
        foreach (var p in list)
        {
            bool[] b = new bool[MaxButtons];
            short[] a = new short[MaxAxes];
            if (active && p.Controller != IntPtr.Zero)
            {
                for (int i = 0; i < MaxButtons; i++) b[i] = Sdl2.GameControllerGetButton(p.Controller, i) != 0;
                for (int i = 0; i < MaxAxes; i++) a[i] = Sdl2.GameControllerGetAxis(p.Controller, i);
            }
            var jb = new bool[p.JoyButtons.Length];
            var ja = new short[p.JoyAxes.Length];
            var jh = new byte[p.JoyHats.Length];
            if (active && p.Joystick != IntPtr.Zero)
            {
                for (int i = 0; i < jb.Length; i++) jb[i] = Sdl2.JoystickGetButton(p.Joystick, i) != 0;
                for (int i = 0; i < ja.Length; i++) ja[i] = Sdl2.JoystickGetAxis(p.Joystick, i);
                for (int i = 0; i < jh.Length; i++) jh[i] = Sdl2.JoystickGetHat(p.Joystick, i);
            }
            lock (gate)
            {
                Array.Copy(b, p.Buttons, MaxButtons);
                Array.Copy(a, p.Axes, MaxAxes);
                p.JoyButtons = jb;
                p.JoyAxes = ja;
                p.JoyHats = jh;
            }
        }
    }

    // ---------- キーボードとマウスのボタン（ウィンドウに届いたもの） ----------

    /// <summary>このアプリのどれかのウィンドウが前面にあるか</summary>
    public static bool WindowActive =>
        Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime d
        && d.Windows.Any(w => w.IsActive);

    /// <summary>押しているキー（実際の位置 → VK）。離したときに、同じ VK を離すため</summary>
    private readonly Dictionary<PhysicalKey, int> held = new();
    private readonly string?[] symbols = new string?[256];

    /// <summary>アプリの始めに1回だけ呼ぶ。すべてのウィンドウのキーとマウスのボタンを受け取る</summary>
    public void Hook()
    {
        InputElement.KeyDownEvent.AddClassHandler<Avalonia.Controls.TopLevel>((_, e) => OnKey(e, true), RoutingStrategies.Tunnel, true);
        InputElement.KeyUpEvent.AddClassHandler<Avalonia.Controls.TopLevel>((_, e) => OnKey(e, false), RoutingStrategies.Tunnel, true);
        InputElement.PointerPressedEvent.AddClassHandler<Avalonia.Controls.TopLevel>((_, e) => OnPointer(e), RoutingStrategies.Tunnel, true);
        InputElement.PointerReleasedEvent.AddClassHandler<Avalonia.Controls.TopLevel>((_, e) => OnPointer(e), RoutingStrategies.Tunnel, true);
        Avalonia.Controls.WindowBase.IsActiveProperty.Changed.Subscribe(new Avalonia.Reactive.AnonymousObserver<Avalonia.AvaloniaPropertyChangedEventArgs<bool>>(e =>
        {
            // 別のアプリに切り替えると、離した知らせが届かない。押しっぱなしにならないよう、すべて離したことにする
            if (!e.NewValue.GetValueOrDefault()) Dispatcher.UIThread.Post(() => { if (!WindowActive) ReleaseAll(); });
        }));
    }

    public void ReleaseAll()
    {
        held.Clear();
        lock (gate) Array.Clear(keys);
    }

    private void OnPointer(PointerEventArgs e)
    {
        var p = e.GetCurrentPoint(null).Properties;
        lock (gate)
        {
            keys[1] = p.IsLeftButtonPressed;
            keys[2] = p.IsRightButtonPressed;
            keys[4] = p.IsMiddleButtonPressed;
        }
    }

    private void OnKey(KeyEventArgs e, bool down)
    {
        int vk = KeyboardMap.VkOf(e.Key, e.PhysicalKey);
        if (down)
        {
            if (vk == 0) return;
            if (e.PhysicalKey != PhysicalKey.None) held[e.PhysicalKey] = vk;
            symbols[vk] = e.KeySymbol;
        }
        else if (held.Remove(e.PhysicalKey, out var pressed)) vk = pressed;
        if (vk == 0) return;
        lock (gate)
        {
            keys[vk] = down;
            // Mac では、⌘ を押しているあいだに離したキーの知らせが来ない。⌘ を離したら、ほかのキーも離したことにする
            if (!down && vk is 0x5B or 0x5C)
                for (int i = 8; i < 256; i++) if (i is not (>= 0xA0 and <= 0xA5)) keys[i] = false;
            keys[0x10] = keys[0xA0] || keys[0xA1];
            keys[0x11] = keys[0xA2] || keys[0xA3];
            keys[0x12] = keys[0xA4] || keys[0xA5];
        }
        if (!down && vk is 0x5B or 0x5C) held.Clear();
    }

    /// <summary>そのキーが最後に打った文字（文字にならないキーは 0）</summary>
    public uint Symbol(int vk)
    {
        var s = vk is > 0 and < 256 ? symbols[vk] : null;
        return s is { Length: 1 } && s[0] >= 0x20 && s[0] != 0x7F ? s[0] : 0u;
    }

    /// <summary>動作確認用：キーを押した・離したことにする</summary>
    internal void Inject(int vk, bool down)
    {
        lock (gate) keys[vk] = down;
    }

    // ---------- 状態の読み取り ----------

    /// <summary>パッドを読む仕組み（SDL2）を使えなかったときの理由。使えていれば null</summary>
    public volatile string? InitError;

    /// <summary>パッドの一覧（接続順。プレイヤーNはN番目のパッド）</summary>
    public IReadOnlyList<Pad> Pads
    {
        get { lock (gate) return pads.ToList(); }
    }

    public bool KeyDown(int vk)
    {
        if (vk <= 0 || vk > 255) return false;
        lock (gate) return keys[vk];
    }

    /// <summary>1つの割り当てが押されているか。player はパッドを選ぶのに使う（キーは誰でも）</summary>
    public bool IsActive(InputBinding b, int player)
    {
        lock (gate)
        {
            if (b.Kind == "Key")
            {
                if (b.Code <= 0 || b.Code > 255 || !keys[b.Code]) return false;
                return b.With == 0 || (b.With is > 0 and < 256 && keys[b.With]);
            }
            if (player < 0 || player >= pads.Count) return false;
            var p = pads[player];
            short threshold = (short)(32767 * Math.Clamp(DeadzoneRatio, 0.05, 0.95));
            switch (b.Kind)
            {
                case "Button":
                    return b.Code is >= 0 and < MaxButtons && p.IsController && p.Buttons[b.Code]
                        && (b.With == 0 || (b.With - 1 is >= 0 and < MaxButtons && p.Buttons[b.With - 1]));
                case "Axis":
                    if (!p.IsController || b.Code is < 0 or >= MaxAxes) return false;
                    return b.Dir >= 0 ? p.Axes[b.Code] > threshold : p.Axes[b.Code] < -threshold;
                case "JoyButton":
                    return b.Code >= 0 && b.Code < p.JoyButtons.Length && p.JoyButtons[b.Code]
                        && (b.With == 0 || (b.With > 0 && b.With <= p.JoyButtons.Length && p.JoyButtons[b.With - 1]));
                case "JoyAxis":
                    if (b.Code < 0 || b.Code >= p.JoyAxes.Length) return false;
                    return b.Dir >= 0 ? p.JoyAxes[b.Code] > threshold : p.JoyAxes[b.Code] < -threshold;
                case "JoyHat":
                {
                    int hat = b.Code >> 4;
                    return hat >= 0 && hat < p.JoyHats.Length && (p.JoyHats[hat] & b.Dir) != 0;
                }
            }
            return false;
        }
    }

    public bool AnyActive(IEnumerable<InputBinding>? list, int player) => list != null && list.Any(b => IsActive(b, player));

    /// <summary>
    /// スティックの値（-32768〜32767）。デッドゾーン内は0。
    /// SDL が配置を知らないパッドは、十字キーに割り当てた軸を左スティックにする（割り当てが無ければ1・2番目の軸）。
    /// 右スティックは、どの軸か分からないので出さない
    /// </summary>
    public short Stick(int player, int axis, PlayerMap? map = null)
    {
        lock (gate)
        {
            if (player < 0 || player >= pads.Count || axis is < 0 or >= MaxAxes) return 0;
            var v = pads[player].IsController ? pads[player].Axes[axis] : JoyStick(pads[player], axis, map);
            var dz = 32767 * Math.Clamp(DeadzoneRatio, 0, 0.95);
            if (Math.Abs((int)v) < dz) return 0;
            return v;
        }
    }

    private static short JoyStick(Pad p, int axis, PlayerMap? map)
    {
        if (axis > InputProfile.AxisLeftY) return 0;
        short Read(int code, int sign) =>
            code >= 0 && code < p.JoyAxes.Length ? (short)Math.Clamp(p.JoyAxes[code] * sign, short.MinValue, short.MaxValue) : (short)0;
        InputBinding? Assigned(string control) => map?.Buttons.GetValueOrDefault(control)?.FirstOrDefault(b => b.Kind == "JoyAxis");
        var (plus, minus) = axis == InputProfile.AxisLeftX ? ("Right", "Left") : ("Down", "Up");
        if (Assigned(plus) is { } a) return Read(a.Code, a.Dir >= 0 ? 1 : -1);
        if (Assigned(minus) is { } b) return Read(b.Code, b.Dir >= 0 ? -1 : 1);
        return Read(axis, 1);
    }

    private readonly System.Collections.Concurrent.ConcurrentQueue<(Pad pad, ushort low, ushort high, uint ms)> rumbles = new();

    /// <summary>振動。SDL は画面のスレッドで使うので、頼むだけにして、次に読み取るときに送る</summary>
    public void Rumble(int player, ushort low, ushort high, uint ms)
    {
        Pad? p;
        lock (gate) p = player >= 0 && player < pads.Count ? pads[player] : null;
        if (p != null && p.IsController) rumbles.Enqueue((p, low, high, ms));
    }

    // ---------- 割り当て画面用：次に押された入力を取る ----------

    /// <summary>今押されているものを除き、新たに押された入力を1つ返す（無ければ null）</summary>
    public sealed class Capture
    {
        private readonly InputManager m;
        private readonly HashSet<string> baseline;
        // パッドの2つ同時押しも取るとき（ホットキー）：1つめのボタンは、離すか2つめを押すまで待つ
        private readonly bool combo;
        private (string sig, InputBinding binding) first;

        internal Capture(InputManager m, bool combo)
        {
            this.m = m;
            this.combo = combo;
            baseline = m.ActiveSignatures().Select(x => x.sig).ToHashSet();
        }

        public InputBinding? Poll()
        {
            var now = m.ActiveSignatures();
            // 離されたものは基準から外す（同じボタンを押し直しても取れるように）
            baseline.IntersectWith(now.Select(x => x.sig));
            if (combo)
            {
                var buttons = now.Where(x => x.binding.Kind is "Button" or "JoyButton" && !baseline.Contains(x.sig)).ToList();
                if (first.binding == null && buttons.Count > 0) first = buttons[0];
                if (first.binding != null)
                {
                    // 2つめは同じパッドのボタンだけ（印の「:」より前がパッドの番号）
                    var pad = first.sig[..(first.sig.IndexOf(':') + 1)];
                    var second = buttons.FirstOrDefault(x => x.sig != first.sig && x.sig.StartsWith(pad, StringComparison.Ordinal));
                    if (second.binding == null) return buttons.Any(x => x.sig == first.sig) ? null : first.binding;
                    second.binding.With = first.binding.Code + 1;
                    return second.binding;
                }
            }
            var fresh = now.FirstOrDefault(x => !baseline.Contains(x.sig));
            if (fresh.binding == null) return null;
            var b = fresh.binding;
            if (b.Kind == "Key")
            {
                // 押しっぱなしのキーがあれば同時押しとして扱う（修飾キーを優先）
                var held = now.Where(x => x.binding.Kind == "Key" && x.binding.Code != b.Code && baseline.Contains(x.sig))
                              .Select(x => x.binding.Code).ToList();
                var modifier = held.FirstOrDefault(c => c is 0x10 or 0x11 or 0x12 or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5);
                if (modifier == 0 && held.Count > 0) modifier = held[0];
                b.With = modifier;
            }
            return b;
        }
    }

    /// <param name="combo">パッドの2つのボタンの同時押しも取るか</param>
    public Capture StartCapture(bool combo = false) => new(this, combo);

    private List<(string sig, InputBinding binding)> ActiveSignatures()
    {
        var list = new List<(string, InputBinding)>();
        lock (gate)
        {
            for (int i = 1; i < 256; i++)
            {
                // 左右を区別しない Shift/Ctrl/Alt（0x10〜0x12）は、左右別のコードと重複するので除く
                if (i is 0x10 or 0x11 or 0x12) continue;
                if (keys[i]) list.Add(("K" + i, InputBinding.Key(i)));
            }
            short threshold = 32767 / 2;
            for (int pi = 0; pi < pads.Count; pi++)
            {
                var p = pads[pi];
                if (p.IsController)
                {
                    for (int i = 0; i < MaxButtons; i++)
                        if (p.Buttons[i]) list.Add(($"B{pi}:{i}", InputBinding.Button(i)));
                    for (int i = 0; i < MaxAxes; i++)
                    {
                        if (p.Axes[i] > threshold) list.Add(($"A{pi}:{i}+", InputBinding.Axis(i, 1)));
                        // トリガーは負側に振れないので、負側は取らない
                        else if (p.Axes[i] < -threshold && i < 4) list.Add(($"A{pi}:{i}-", InputBinding.Axis(i, -1)));
                    }
                }
                else
                {
                    for (int i = 0; i < p.JoyButtons.Length; i++)
                        if (p.JoyButtons[i]) list.Add(($"JB{pi}:{i}", new InputBinding { Kind = "JoyButton", Code = i }));
                    for (int i = 0; i < p.JoyAxes.Length; i++)
                    {
                        if (p.JoyAxes[i] > threshold) list.Add(($"JA{pi}:{i}+", new InputBinding { Kind = "JoyAxis", Code = i, Dir = 1 }));
                        else if (p.JoyAxes[i] < -threshold) list.Add(($"JA{pi}:{i}-", new InputBinding { Kind = "JoyAxis", Code = i, Dir = -1 }));
                    }
                    for (int i = 0; i < p.JoyHats.Length; i++)
                        foreach (var d in new[] { 1, 2, 4, 8 })
                            if ((p.JoyHats[i] & d) != 0) list.Add(($"JH{pi}:{i}:{d}", new InputBinding { Kind = "JoyHat", Code = i << 4, Dir = d }));
                }
            }
        }
        return list;
    }

    // ---------- 表示用 ----------

    private static readonly string[] PadButtonNames =
        { "A", "B", "X", "Y", "Back", "Guide", "Start", "LS", "RS", "LB", "RB", "↑", "↓", "←", "→", "Misc", "P1", "P2", "P3", "P4", "Touchpad" };
    // スティックの名前は言語で変わるので Loc から（Axis_0 〜 Axis_3）。トリガーは LT/RT のまま
    private static string PadAxisName(int code) => code switch
    {
        4 => "LT",
        5 => "RT",
        >= 0 and < 4 => Services.Loc.T("Axis_" + code),
        _ => "#" + code
    };

    private static string PadButtonName(int code) => code >= 0 && code < PadButtonNames.Length ? PadButtonNames[code] : "#" + code;

    public static string Describe(InputBinding b)
    {
        switch (b.Kind)
        {
            case "Key":
                var name = KeyName(b.Code);
                return b.With != 0 ? KeyName(b.With) + "+" + name : name;
            case "Button":
                return "🎮 " + (b.With > 0 ? PadButtonName(b.With - 1) + "+" : "") + PadButtonName(b.Code);
            case "Axis":
                if (b.Code is 4 or 5) return "🎮 " + PadAxisName(b.Code);
                return "🎮 " + PadAxisName(b.Code) + (b.Dir >= 0 ? "+" : "−");
            case "JoyButton":
                return "🕹 " + (b.With > 0 ? b.With + "+" : "") + (b.Code + 1);
            case "JoyAxis":
                return "🕹 " + Services.Loc.F("JoyAxis", b.Code + 1) + (b.Dir >= 0 ? "+" : "−");
            case "JoyHat":
                return "🕹 " + b.Dir switch { 1 => "↑", 2 => "→", 4 => "↓", 8 => "←", _ => "?" };
        }
        return "?";
    }

    private static string KeyName(int vk) => KeyboardMap.NameOf(vk);
}

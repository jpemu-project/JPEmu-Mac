// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using JPEmuRenamer.Models;
using JPEmuRenamer.Platform;
using JPEmuRenamer.Services;

namespace JPEmuRenamer.Emulation;

/// <summary>内蔵コアで1本のゲームを遊ぶための情報</summary>
public record SessionRequest(
    string CoreName,
    string RomPath,
    string? InnerName,
    SystemConfig System,
    string GameKey,
    string Title,
    PlaySettings Settings,
    string BiosDir,
    PreviewOptions? Preview = null,
    IReadOnlyList<CheatEntry>? Cheats = null);

/// <summary>
/// 自動プレビュー（とスクショの一括作成）で動かすときの指定。音・入力・セーブは使わない。
/// </summary>
/// <param name="Speed">再生速度（倍）。0 は待たずに最速で動かす（一括作成用）</param>
/// <param name="SkipSeconds">起動から表示せずに進める秒数（メーカーロゴなどを飛ばす）</param>
/// <param name="LoopSeconds">表示を始めてから冒頭に戻すまでの秒数（0 なら戻さない）</param>
public record PreviewOptions(double Speed, double SkipSeconds, double LoopSeconds);

/// <summary>
/// 内蔵コアでゲームを動かす。専用スレッドでコアを毎フレーム実行し、映像・音声・入力・セーブを受け持つ。
/// 画面（PlayWindow）とのやりとりは、フレームの取得（TryGetFrame）とイベント・コマンドで行う。
/// </summary>
public sealed unsafe class EmulatorSession : IRetroHost, IDisposable
{
    private readonly SessionRequest req;
    private readonly ConcurrentQueue<Action> commands = new();
    private readonly InputManager input = InputManager.Instance;
    private Thread? thread;
    private volatile bool running;
    private LibretroCore? core;
    private List<CheatEntry> cheats = new();
    private AudioOutput? audio;
    private GlContext? gl;
    private RetroHwRenderCallback hwCallback;
    private bool useHw;
    private string? tempDir;

    private PlaySettings settings;
    private volatile bool optionsChanged;
    private uint pixelFormat = Retro.Pixel0Rgb1555;

    // 映像（エミュレーションスレッドで書き、UIスレッドで読む）
    private readonly object frameLock = new();
    private int[] backBuffer = Array.Empty<int>();
    private int[] frontBuffer = Array.Empty<int>();
    private int frontW, frontH;
    private long frameSerial;

    // 入力
    /// <summary>縦に持って遊ぶワンダースワンのゲームか（向きを自分で選んでいなければ、縦で始める）</summary>
    private bool portraitCartridge;
    private readonly ushort[] padMask = new ushort[4];
    private readonly short[,] analog = new short[4, 4];
    private readonly Dictionary<string, bool> hotkeyPrev = new();
    private long frameCount;

    // プレビュー：冒頭を飛ばしている間は映像を渡さない。画面が変化しているかも見る
    private volatile bool publishFrames = true;
    private int lastSignature;
    private readonly Stopwatch sinceChange = Stopwatch.StartNew();

    /// <summary>実行したフレーム数</summary>
    public long FrameCount => Interlocked.Read(ref frameCount);

    /// <summary>映像を表示し始めたか（プレビューで冒頭を飛ばし終えたか）</summary>
    public bool Publishing => publishFrames;

    /// <summary>画面が最後に変化してからの秒数（タイトル画面で止まっているかの判定に使う）</summary>
    public double SecondsSinceChange => sinceChange.Elapsed.TotalSeconds;

    // セーブ
    private readonly SaveMemory sram = new(exactSize: false), rtc = new(exactSize: true);
    private bool saveWarned;
    private readonly Stopwatch sramTimer = new();

    public string SaveDir { get; private set; } = "";
    public string StateDir { get; private set; } = "";
    public string ScreenshotDir { get; private set; } = "";
    public string RomBaseName { get; }

    public int Slot { get; private set; }
    public bool Paused { get; private set; }
    public bool MenuPaused
    {
        get => menuPaused;
        set
        {
            menuPaused = value;
            // メニューを閉じたとき、メニューの操作に使ったキーをゲームに送らないよう、キーの状態を合わせ直す
            if (!value) keySyncNeeded = true;
        }
    }
    private volatile bool menuPaused;

    // ---------- パソコン系の機種のキーボード ----------

    /// <summary>キーボードをゲームに送るか（パソコン系のコアのとき）。このときキーボードのホットキーは F11・F12 だけ</summary>
    public bool KeyboardMode { get; private set; }
    /// <summary>キーボードのうち、アプリが使うのでゲームに送らないキー（F11＝全画面、F12＝メニュー）</summary>
    private const int VkFullscreen = 0x7A, VkMenu = 0x7B;
    /// <summary>ゲームに「押されている」と伝えているキー（VK ごと）</summary>
    private readonly bool[] gameKeys = new bool[256];
    /// <summary>メニューを閉じたとき（と起動したとき）に押していたキー。離すまでゲームには送らない</summary>
    private readonly bool[] ignoredKeys = new bool[256];
    private volatile bool keySyncNeeded = true;

    private bool RawGameKey(int vk) => vk != VkFullscreen && vk != VkMenu && input.KeyDown(vk);
    private bool GameKey(int vk) => vk is > 0 and < 256 && gameKeys[vk];

    /// <summary>キーボードの状態を読み、押された・離されたキーをキーボードのコールバックでコアに知らせる（エミュレーションのスレッド）</summary>
    private void SendKeyboardEvents()
    {
        if (core == null) return;
        bool sync = keySyncNeeded;
        keySyncNeeded = false;
        // Alt と組み合わせたホットキー（クイックセーブの Alt+F2 など）を押したら、そのキーと Alt はゲームに送らない
        // （PC-98 では Alt が GRPH、F2 がファンクションキーなので、セーブと同時にゲームにも入ってしまう）。離すまで止めておく
        if (settings.Input?.Hotkeys is { } hk)
            foreach (var list in hk.Values)
                foreach (var b in list)
                    if (b.Kind == "Key" && b.With is 0x12 or 0xA4 or 0xA5 && b.Code is > 0 and < 256
                        && input.KeyDown(b.With) && input.KeyDown(b.Code))
                    {
                        ignoredKeys[b.Code] = true;
                        ignoredKeys[0x12] = ignoredKeys[0xA4] = ignoredKeys[0xA5] = true;
                    }
        foreach (var vk in KeyboardMap.MappedKeys)
        {
            bool raw = RawGameKey(vk);
            if (sync && raw) ignoredKeys[vk] = true;
            if (ignoredKeys[vk] && !raw) ignoredKeys[vk] = false;
            bool now = raw && !ignoredKeys[vk];
            if (now == gameKeys[vk]) continue;
            gameKeys[vk] = now;
            core.SendKey(now, KeyboardMap.ToRetro(vk), now ? KeyboardMap.Character(vk) : 0, KeyboardMap.Modifiers(GameKey));
        }
    }

    /// <summary>パッドの割り当てのうち、キーボードモードのときはキーボードの分を除く（キーはゲームに直接送るため）</summary>
    private IEnumerable<InputBinding>? PadBindings(IEnumerable<InputBinding>? list) =>
        KeyboardMode && list != null ? list.Where(b => b.Kind != "Key") : list;

    /// <summary>ホットキーの割り当て。キーボードモードでも、Alt と組み合わせたキー（クイックセーブの Alt+F2 など）は使う</summary>
    private IEnumerable<InputBinding>? HotkeyBindings(IEnumerable<InputBinding>? list) =>
        KeyboardMode && list != null ? list.Where(b => b.Kind != "Key" || b.With is 0x12 or 0xA4 or 0xA5) : list;

    // ---------- マウス（Amiga・X68000・PC-98 など） ----------

    /// <summary>マウスをゲームに渡せるコアか。画面をクリックすると渡し、メニューを開くかほかのウィンドウに切り替えると戻す</summary>
    public bool MouseMode { get; private set; }

    private volatile bool mouseCaptured;
    private volatile int mouseCenterX, mouseCenterY;
    private int mouseDx, mouseDy;
    private bool mouseLeft, mouseRight, mouseMiddle;
    /// <summary>マウスを渡したときに押していたボタン（渡すためのクリック）は、離すまでゲームに送らない</summary>
    private bool mouseButtonsHeld;

    /// <summary>
    /// マウスをゲームに渡す・戻す（UIスレッドから呼ぶ）。渡している間は、カーソルを毎回画面の中央（cx, cy：画面の座標）に戻し、
    /// その動いた分をゲームに送るので、ウィンドウの端で止まらずに動かせる
    /// </summary>
    public void SetMouseCapture(bool on, int cx, int cy)
    {
        mouseCenterX = cx;
        mouseCenterY = cy;
        if (on && !mouseCaptured)
        {
            mouseButtonsHeld = true;
            PointerControl.Set(cx, cy);
        }
        mouseCaptured = on;
    }

    public bool MouseCaptured => mouseCaptured;

    /// <summary>このフレームのマウスの動きとボタンを読む（エミュレーションのスレッド）</summary>
    private void ReadMouse()
    {
        if (!mouseCaptured || MenuPaused)
        {
            mouseDx = mouseDy = 0;
            mouseLeft = mouseRight = mouseMiddle = false;
            return;
        }
        if (PointerControl.Get(out var p))
        {
            mouseDx = p.X - mouseCenterX;
            mouseDy = p.Y - mouseCenterY;
            if (mouseDx != 0 || mouseDy != 0) PointerControl.Set(mouseCenterX, mouseCenterY);
        }
        bool l = input.KeyDown(0x01), r = input.KeyDown(0x02), m = input.KeyDown(0x04);
        if (mouseButtonsHeld && !l && !r && !m) mouseButtonsHeld = false;
        mouseLeft = l && !mouseButtonsHeld;
        mouseRight = r && !mouseButtonsHeld;
        mouseMiddle = m && !mouseButtonsHeld;
    }

    // ---------- ディスクの入れ替え ----------

    /// <summary>ディスクの枚数（コアが入れ替えに対応していなければ 0）と、いま入っているディスク（0から）。UIスレッドから読む</summary>
    public int DiskCount { get; private set; }
    public int DiskIndex { get; private set; }

    /// <summary>次のディスクに入れ替える（最後の次は1枚目）</summary>
    public void RequestNextDisk() => Post(() =>
    {
        if (core == null) return;
        int count = core.DiskCount;
        DiskCount = count;
        if (count < 2) return;
        int next = (core.DiskIndex + 1) % count;
        bool ok = core.ChangeDisk(next);
        DiskIndex = core.DiskIndex;
        Message?.Invoke(ok ? Loc.F("MsgDisk", next + 1, count) : Loc.T("MsgDiskFailed"));
    });
    // ---------- 倍速とスロー ----------

    /// <summary>いま倍速で進めているか（押している間だけ、または入・切の切り替え）</summary>
    public bool FastForwarding { get; private set; }
    /// <summary>コアに伝える値。DOSBox Pure は、これを見ると自分でも時間を早め、選んだ速さと合わなくなるので伝えない</summary>
    bool IRetroHost.FastForwarding => FastForwarding && !req.CoreName.StartsWith("dosbox", StringComparison.OrdinalIgnoreCase);
    /// <summary>入・切の切り替えで倍速にしているか（メニューの表示に使う）</summary>
    public bool FastToggled { get; private set; }
    /// <summary>倍速の速さ（2 / 3 / 4 倍。0 は最速）。はじめは設定の値で、メニューから変えるとこのゲームを閉じるまで続く</summary>
    public int FastSpeed { get; private set; }

    /// <summary>いまスローで進めているか</summary>
    public bool SlowMotion { get; private set; }
    /// <summary>入・切の切り替えでスローにしているか（メニューの表示に使う）</summary>
    public bool SlowToggled { get; private set; }
    /// <summary>スローの速さ（75 / 50 / 25 パーセント）。はじめは設定の値で、メニューから変えるとこのゲームを閉じるまで続く</summary>
    public int SlowSpeed { get; private set; }

    private static int SlowSpeedOf(PlaySettings s) => s.SlowSpeed is 75 or 25 ? s.SlowSpeed.Value : 50;

    /// <summary>メニューから：切 → 0.75倍 → 0.5倍 → 0.25倍 → 切</summary>
    public void CycleSlow() => Post(() =>
    {
        if (!SlowToggled) { SlowToggled = true; FastToggled = false; SlowSpeed = 75; }
        else if (SlowSpeed <= 25) { SlowToggled = false; SlowSpeed = SlowSpeedOf(settings); }
        else SlowSpeed -= 25;
        UpdateSpeed();
    });

    private bool fastHeld, slowHeld;
    /// <summary>このコマは画面に出さない（倍速の間は、画面の更新より多いコマを写さずに軽くする）</summary>
    private bool skipVideo;
    /// <summary>絵が変わらないコマで何も送ってこないコア。新しい絵を省くと、次に変わるまで古い絵が残るので省かない</summary>
    private bool sendsEmptyFrames;

    private static int FastSpeedOf(PlaySettings s) => s.FastSpeed is int n and >= 2 ? Math.Min(n, 4) : s.FastSpeed == null ? 2 : 0;

    /// <summary>メニューから：切 → 2倍 → 3倍 → 4倍 → 最速 → 切</summary>
    public void CycleFast() => Post(() =>
    {
        if (!FastToggled) { FastToggled = true; SlowToggled = false; FastSpeed = 2; }
        else if (FastSpeed == 0) { FastToggled = false; FastSpeed = FastSpeedOf(settings); }
        else FastSpeed = FastSpeed >= 4 ? 0 : FastSpeed + 1;
        UpdateSpeed();
    });

    /// <summary>押している間のものを、入・切より優先する。両方押している間は倍速</summary>
    private void UpdateSpeed()
    {
        bool fast = fastHeld || FastToggled && !slowHeld;
        bool slow = !fast && (slowHeld || SlowToggled);
        if ((FastForwarding || SlowMotion) && !fast && !slow) audio?.Clear();
        FastForwarding = fast;
        SlowMotion = slow;
        SpeedChanged?.Invoke();
    }

    public double Fps { get; private set; } = 60;
    public double AspectRatio { get; private set; } = 4.0 / 3.0;
    public int BaseWidth { get; private set; } = 256;
    public int BaseHeight { get; private set; } = 240;
    public uint Rotation { get; private set; }

    /// <summary>正しい向きにしたときの縦横比（設定と回転を反映）</summary>
    public double PictureAspect => PictureAspectFor(settings.Aspect);

    /// <summary>
    /// 遊ぶ画面は、変えたばかりの設定を渡す（この中の settings は少し遅れて変わるので、待つと画面にすぐ出ない）
    /// </summary>
    public double PictureAspectFor(string? aspect)
    {
        double a = aspect == "4:3" ? 4.0 / 3.0
            : AspectRatio > 0 ? AspectRatio : (double)Math.Max(1, frontW) / Math.Max(1, frontH);
        if (Rotation % 2 == 0) return a;
        // 縦横比は回す前の向きで伝えるのが libretro の決まり。ただしワンダースワンと Lynx のコアは回したあとの値を伝えるので、
        // そのまま使ったときだけ画素が正方形になるなら、逆にしない
        double shape = (double)Math.Max(1, frontW) / Math.Max(1, frontH);
        bool turned = Math.Abs(a * shape - 1) < 0.03 && Math.Abs(a / shape - 1) > 0.2;
        return turned ? a : 1 / a;
    }
    public string CoreDisplayName { get; private set; } = "";

    /// <summary>コアの読み込みが終わって動き始めた</summary>
    public event Action? Started;
    /// <summary>起動に失敗した（理由）</summary>
    public event Action<string>? Failed;
    /// <summary>画面に短く出すメッセージ</summary>
    public event Action<string>? Message;

    /// <summary>起動の準備中に、いま何をしているか（コアの部品のダウンロードなど）</summary>
    public event Action<string>? Loading;
    /// <summary>画面側で処理するホットキー（Menu / Fullscreen / Screenshot / Exit）</summary>
    public event Action<string>? Hotkey;
    /// <summary>映像の大きさや縦横比が変わった</summary>
    public event Action? GeometryChanged;
    /// <summary>倍速・スローの入・切か速さが変わった</summary>
    public event Action? SpeedChanged;
    /// <summary>保存スロットが替わった（エミュレーションのスレッドから呼ぶ）</summary>
    public event Action? SlotChanged;
    /// <summary>エミュレーションスレッドが終わった</summary>
    public event Action? Stopped;

    public EmulatorSession(SessionRequest req)
    {
        this.req = req;
        settings = req.Settings.Clone();
        FastSpeed = FastSpeedOf(settings);
        SlowSpeed = SlowSpeedOf(settings);
        RomBaseName = System.IO.Path.GetFileNameWithoutExtension(req.RomPath);
        if (req.Preview == null && req.Cheats != null) cheats = req.Cheats.Select(Copy).ToList();
        ResolveDirectories();
    }

    public PlaySettings Settings => settings;
    public SessionRequest Request => req;

    // ---------- 保存先 ----------

    private void ResolveDirectories()
    {
        (SaveDir, StateDir, ScreenshotDir) = SaveFolders.Resolve(settings, req.System.Name, req.RomPath);
        // プレビューでは本物のセーブに触れないよう、コアが書き込むセーブも一時フォルダに向ける
        if (req.Preview != null)
            SaveDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "JPEmuRenamer", "preview-saves");
    }

    /// <summary>
    /// いま遊んでいる ROM（終わるときにセーブを書くので、その間は名前を変えない）。
    /// 前のゲームが終わりきる前に次を始めることがあるので、セッションごとに持つ
    /// </summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<EmulatorSession, string> Playing = new();
    public static bool AnyPlaying => !Playing.IsEmpty;
    public static bool IsPlaying(string romPath) => Playing.Values.Any(p => string.Equals(p, romPath, StringComparison.OrdinalIgnoreCase));

    private string SramPath => System.IO.Path.Combine(SaveDir, RomBaseName + ".srm");
    /// <summary>ゲームボーイなどの時計（ポケモン金・銀など）</summary>
    private string RtcPath => System.IO.Path.Combine(SaveDir, RomBaseName + ".rtc");
    public string StatePath(int slot) => System.IO.Path.Combine(StateDir, RomBaseName + (slot == 0 ? ".state" : ".state" + slot));

    // 日本語などを含むパスを開けないコアがあるので、コアには英数字だけのパスを渡す（AsciiPaths）
    private string? coreSystemDir, coreSaveDir;
    string IRetroHost.SystemDirectory => coreSystemDir ?? req.BiosDir;
    string IRetroHost.SaveDirectory => coreSaveDir ?? SaveDir;

    // ---------- 開始・終了 ----------

    public void Start()
    {
        CleanupStaleTemp();
        running = true;
        if (req.Preview == null)
        {
            input.Acquire();
            Playing[this] = req.RomPath;
        }
        // Mac の既定（512KB）では足りないコアがあるので、大きめのスタックにする
        thread = new Thread(ThreadMain, Platform.CallbackBridge.StackSize) { IsBackground = true, Name = "Emulation", Priority = ThreadPriority.AboveNormal };
        thread.Start();
    }

    public void Stop()
    {
        running = false;
        if (thread != null && thread != Thread.CurrentThread) thread.Join(5000);
    }

    public void Dispose() => Stop();

    // 画面が更新されるたびに、遊ぶ画面が知らせる（「画面の更新に合わせる」の設定で使う）
    private static readonly AutoResetEvent VBlank = new(false);
    public static void SignalVBlank() => VBlank.Set();

    private void ThreadMain()
    {
        AppLog.Write($"start core={req.CoreName} system={req.System.Name} preview={req.Preview != null}");
        try
        {
            if (!Load(out var error))
            {
                // 待っている間に閉じられただけなら、失敗ではない
                if (error.Length > 0) { AppLog.Write("load failed: " + error); Failed?.Invoke(error); }
                return;
            }
            Started?.Invoke();
            RunLoop();
        }
        catch (Exception ex)
        {
            AppLog.Write("core error: " + ex);
            Failed?.Invoke(Loc.Error(ex));
        }
        finally
        {
            Unload();
            AppLog.Write("core stopped");
            if (req.Preview == null)
            {
                input.Release();
                Playing.TryRemove(this, out _);
            }
            Stopped?.Invoke();
        }
    }

    private bool Load(out string error)
    {
        error = "";
        var dll = CoreCatalog.DllPath(req.CoreName);
        if (!File.Exists(dll))
        {
            error = Loc.F("CoreMissing", req.CoreName);
            return false;
        }
        Directory.CreateDirectory(SaveDir);
        Directory.CreateDirectory(req.BiosDir);
        // BIOSは BIOSフォルダの直下に置くだけでよい。コアが決まったサブフォルダ（Mupen64plus\ など）に探すものは、ここで写しておく
        BiosCatalog.Stage(req.System, req.CoreName, req.BiosDir);

        // PPSSPP などは、フォントなどの部品が BIOSフォルダに要る。無ければ初めての起動のときに配布サイトから取ってくる
        if (CoreCatalog.NeedsCoreAssets(req.CoreName, req.BiosDir)) Loading?.Invoke(Loc.F("CoreAssetsDownloading", req.CoreName));
        try { CoreCatalog.EnsureCoreAssetsAsync(req.CoreName, req.BiosDir, CancellationToken.None).GetAwaiter().GetResult(); }
        catch (Exception ex)
        {
            error = Loc.F("CoreAssetsFailed", req.CoreName, Loc.Error(ex));
            return false;
        }

        coreSystemDir = AsciiPaths.Dir(req.BiosDir, "system");
        coreSaveDir = AsciiPaths.Dir(SaveDir, "saves");
        // 前のゲームのコアが終わりきっていなければ、終わるのを待つ（同時に動かせるコアは1つ）
        for (int i = 0; i < 300 && running && LibretroCore.AnyRunning; i++) Thread.Sleep(100);
        if (!running) return false;
        if (LibretroCore.AnyRunning)
        {
            error = Loc.T("CoreStillClosing");
            return false;
        }
        core = new LibretroCore(dll, this);
        core.Init();
        CoreDisplayName = string.IsNullOrEmpty(core.LibraryName) ? req.CoreName : core.LibraryName;
        AppLog.Write($"core loaded: {core.LibraryName} {core.LibraryVersion}");

        // ZIPに対応していないコアには、中のROMを一時フォルダに取り出して渡す。
        // 多くのコアは日本語を含むパスを開けないため、一時ファイルは英数字だけの名前にする
        string loadPath = req.RomPath;
        bool isZip = System.IO.Path.GetExtension(req.RomPath).Equals(".zip", StringComparison.OrdinalIgnoreCase);
        if (isZip && !core.ValidExtensions.Contains("zip"))
        {
            // 古いZIPは中のファイル名がShift-JISのことがあるので、UTF-8の印が無い名前はShift-JISとして読む
            using var zip = Archives.OpenZip(req.RomPath);
            var entry = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name))
                                   .OrderByDescending(e => core.ValidExtensions.Contains(System.IO.Path.GetExtension(e.Name).TrimStart('.')))
                                   .ThenByDescending(e => e.FullName == req.InnerName)
                                   .ThenByDescending(e => e.Length).FirstOrDefault();
            if (entry == null)
            {
                error = Loc.T("ZipEmpty");
                return false;
            }
            loadPath = TempContentPath(System.IO.Path.GetExtension(entry.Name));
            renamedContent = true;
            entry.ExtractToFile(loadPath, true);
        }
        else if (Archives.IsOther(req.RomPath) && !core.ValidExtensions.Contains(System.IO.Path.GetExtension(req.RomPath).TrimStart('.').ToLowerInvariant()))
        {
            // 7z・RAR：開けないコアには、中の ROM を取り出して渡す（ZIP と同じ選び方）
            var entries = Archives.List(req.RomPath);
            var entry = entries.OrderByDescending(e => core.ValidExtensions.Contains(System.IO.Path.GetExtension(e.FullName).TrimStart('.')))
                               .ThenByDescending(e => e.FullName == req.InnerName)
                               .ThenByDescending(e => e.Length).FirstOrDefault();
            if (entry == null)
            {
                error = Loc.T("ZipEmpty");
                return false;
            }
            loadPath = TempContentPath(System.IO.Path.GetExtension(entry.FullName));
            renamedContent = true;
            try { Archives.Extract(req.RomPath, entry.FullName, loadPath); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // 中身が壊れている・パスワードが付いているなど（取り出す部品の英語のお知らせは出さない）
                Debug.WriteLine(ex);
                error = Loc.F("ArchiveBroken", System.IO.Path.GetFileName(req.RomPath));
                return false;
            }
        }
        else if (!AsciiPaths.IsAscii(req.RomPath))
        {
            // CD のシートは、中のトラックのファイルもいっしょに英数字の名前で並べる。
            // ファイルの名前はゲームごとに変える（ROMの名前からセーブを作るコアで、別のゲームのセーブが混ざらないように）
            var work = TempDir();
            loadPath = AsciiPaths.Sheet(req.RomPath, work, ContentName) ?? AsciiPaths.File(req.RomPath, work, ContentName);
            renamedContent = true;
        }

        // 別の名前で渡すときは、コアが ROM の名前で作るセーブ（.sav・.dsv・メモリーカードなど）を、その名前に写しておく
        // セーブを読めないまま始めると、空のセーブで元のセーブを上書きしてしまうので、始めない
        if (req.Preview == null)
        {
            Exception? unreadable = renamedContent ? SyncCoreSaves(RomBaseName, ContentName, keepSource: true) : null;
            try
            {
                sram.Read(SramPath);
                rtc.Read(RtcPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { unreadable = ex; }
            if (unreadable != null)
            {
                error = Loc.F("SaveUnreadable", Loc.Error(unreadable));
                return false;
            }
        }
        if (req.Preview == null) WriteDolphinCheats();
        byte[]? data = core.NeedFullpath ? null : File.ReadAllBytes(loadPath);
        portraitCartridge = req.CoreName == "mednafen_wswan" && WonderSwan.IsPortrait(loadPath);
        if (!core.LoadGame(loadPath, data))
        {
            error = useHw && gl == null ? Loc.T("HwNotSupported") : Loc.F("LoadGameFailed", CoreDisplayName);
            return false;
        }

        for (uint p = 0; p < 4; p++) core.SetControllerPortDevice(p, CoreCatalog.PadDevice(req.CoreName));
        ApplyAvInfo(core.AvInfo);

        // パソコン系の機種：キーボードはそのままゲームに送る（メニューは F12、全画面は F11）
        KeyboardMode = req.Preview == null && CoreCatalog.UsesKeyboard(req.CoreName);
        MouseMode = req.Preview == null && CoreCatalog.UsesMouse(req.CoreName);
        DiskCount = core.DiskCount;
        DiskIndex = core.DiskIndex;

        if (useHw)
        {
            if (gl == null)
            {
                error = Loc.T("HwNotSupported");
                return false;
            }
            gl.Resize((int)Math.Max(core.AvInfo.Geometry.MaxWidth, core.AvInfo.Geometry.BaseWidth),
                      (int)Math.Max(core.AvInfo.Geometry.MaxHeight, core.AvInfo.Geometry.BaseHeight));
            if (hwCallback.ContextReset != IntPtr.Zero)
                ((delegate* unmanaged[Cdecl]<void>)hwCallback.ContextReset)();
        }

        if (req.Preview == null)
        {
            LoadSram();
            CreateAudio();
        }
        ApplyRuntimeSettings();
        // 改造コードは、ゲームを読み込んだあとに渡す（エミュレーションのスレッド）
        if (req.Preview == null) ApplyCheatsNow(false);
        return true;
    }

    // ---------- 改造コード ----------

    private static CheatEntry Copy(CheatEntry c) => new() { Enabled = c.Enabled, Name = c.Name, Format = c.Format, Code = c.Code };

    private bool AnyCheatOn => cheats.Any(c => c.Enabled && CheatSupport.Lines(c.Code).Count > 0);

    /// <summary>改造コードを変えたときに呼ぶ（遊んでいる最中でもその場で反映）</summary>
    public void SetCheats(IEnumerable<CheatEntry> list)
    {
        var copy = list.Select(Copy).ToList();
        Post(() =>
        {
            bool before = AnyCheatOn;
            cheats = copy;
            // PPSSPP などは、コアの設定を ON にしないと効かない
            if (before != AnyCheatOn && CheatSupport.RequiredOption(req.CoreName, req.CoreName == "dolphin" ? "dolphin_cheats_enabled" : "ppsspp_cheats") != null)
                optionsChanged = true;
            WriteDolphinCheats();
            ApplyCheatsNow(true);
        });
    }

    private void ApplyCheatsNow(bool notify)
    {
        if (core == null || !CheatSupport.Supports(req.CoreName)) return;
        var codes = CheatSupport.AllForCore(req.CoreName, cheats);
        try { core.ApplyCheats(codes); }
        catch (Exception ex) { Message?.Invoke(Loc.F("CheatApplyFailed", Loc.Error(ex))); return; }
        if (notify || codes.Count > 0) Message?.Invoke(Loc.F("CheatApplied", cheats.Count(c => c.Enabled && CheatSupport.ForCore(req.CoreName, c).Any())));
    }

    /// <summary>Dolphin は、ゲームの INI に書いたコードしか ON にできないので、先に書いておく</summary>
    private void WriteDolphinCheats()
    {
        if (!string.Equals(req.CoreName, "dolphin", StringComparison.OrdinalIgnoreCase)) return;
        if (cheats.Count == 0 && !AnyDolphinIni()) return;
        var id = DolphinCheats.GameId(req.RomPath);
        if (id == null) return;
        try { DolphinCheats.Write(System.IO.Path.Combine(coreSaveDir ?? SaveDir, "User"), id, cheats); }
        catch { }
    }

    private bool AnyDolphinIni() => Directory.Exists(System.IO.Path.Combine(coreSaveDir ?? SaveDir, "User", "GameSettings"));

    /// <summary>前回までに消せなかった一時フォルダ（異常終了したときなど）を消す</summary>
    private static void CleanupStaleTemp()
    {
        try
        {
            // 一時フォルダの中は、ハードリンクとコピーだけ（元のファイルは消えない）。ジャンクションは別の場所（links）に作る
            foreach (var root in new[] { System.IO.Path.Combine(System.IO.Path.GetTempPath(), "JPEmuRenamer"), TempRoot }.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(root)) continue;
                foreach (var dir in Directory.GetDirectories(root))
                {
                    try
                    {
                        if (new DirectoryInfo(dir).LinkTarget != null) continue;
                        if (Directory.GetLastWriteTimeUtc(dir) < DateTime.UtcNow.AddHours(-1)) Directory.Delete(dir, true);
                    }
                    catch { }
                }
            }
        }
        catch { }
    }

    /// <summary>
    /// 一時フォルダ（英数字だけの場所）。Windows のユーザー名が日本語だと %TEMP% にも日本語が入るので、
    /// まず AsciiPaths の作業場所、だめなら %TEMP% の短い名前、最後に %TEMP% を使う
    /// </summary>
    private static string TempRoot
    {
        get
        {
            if (AsciiPaths.Root is string root) return System.IO.Path.Combine(root, "temp");
            var t = System.IO.Path.GetTempPath();
            if (!AsciiPaths.IsAscii(t) && AsciiPaths.ShortPath(t) is string s && AsciiPaths.IsAscii(s)) t = s;
            return System.IO.Path.Combine(t, "JPEmuRenamer");
        }
    }

    private string TempDir()
    {
        tempDir ??= System.IO.Path.Combine(TempRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        return tempDir;
    }

    /// <summary>ROM を一時ファイルの名前（game_CRC）で渡したか</summary>
    private bool renamedContent;

    /// <summary>コアが ROM の名前で作るセーブを、別の名前へ写す（CoreSaves.Sync）</summary>
    private Exception? SyncCoreSaves(string fromName, string toName, bool keepSource) =>
        CoreSaves.Sync(SaveDir, fromName, toName, keepSource, f => SaveCarrier.IsNotCoreSave(f, fromName, req.RomPath, req.System));

    /// <summary>一時ファイルの名前（ゲームごとに違う英数字。CRC を使う）</summary>
    private string ContentName => "game_" + new string(req.GameKey.Where(c => c < 0x7F && char.IsLetterOrDigit(c)).ToArray());

    /// <summary>一時フォルダ内の、英数字だけのパス（拡張子は元のまま）</summary>
    private string TempContentPath(string ext) =>
        System.IO.Path.Combine(TempDir(), ContentName + AsciiPaths.SafeExt(ext));

    private void Unload()
    {
        try
        {
            if (core != null)
            {
                if (req.Preview == null) SaveSram(force: true);
                if (useHw && hwCallback.ContextDestroy != IntPtr.Zero)
                    ((delegate* unmanaged[Cdecl]<void>)hwCallback.ContextDestroy)();
            }
        }
        catch (Exception ex) { Debug.WriteLine(ex); }
        WaitWrite(stateWrite);
        WaitWrite(sramWrite);
        core?.Dispose();
        core = null;
        // 終わったら、元のゲームの名前に書き戻す（ほかの版や、ほかのソフトからも同じ名前で見える）
        if (renamedContent && req.Preview == null) SyncCoreSaves(ContentName, RomBaseName, keepSource: false);
        gl?.Dispose();
        gl = null;
        audio?.Dispose();
        audio = null;
        if (req.Preview == null)
            for (int i = 0; i < 4; i++) input.Rumble(i, 0, 0, 0);
        if (tempDir != null)
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    private void CreateAudio()
    {
        audio?.Dispose();
        audio = null;
        if (core == null) return;
        audio = new AudioOutput(core.AvInfo.Timing.SampleRate, settings.AudioDevice ?? "", settings.SampleRate ?? 48000,
            settings.LatencyMs ?? 64);
    }

    private void ApplyAvInfo(RetroSystemAvInfo av)
    {
        Fps = av.Timing.Fps > 1 ? av.Timing.Fps : 60;
        audio?.SetInputRate(av.Timing.SampleRate);
        ApplyGeometry(av.Geometry);
        if (gl != null)
            gl.Resize((int)Math.Max(av.Geometry.MaxWidth, av.Geometry.BaseWidth), (int)Math.Max(av.Geometry.MaxHeight, av.Geometry.BaseHeight));
    }

    private void ApplyGeometry(RetroGameGeometry g)
    {
        if (g.BaseWidth > 0) BaseWidth = (int)g.BaseWidth;
        if (g.BaseHeight > 0) BaseHeight = (int)g.BaseHeight;
        AspectRatio = g.AspectRatio > 0 ? g.AspectRatio : (double)BaseWidth / Math.Max(1, BaseHeight);
        GeometryChanged?.Invoke();
    }

    // ---------- メインループ ----------

    private void RunLoop()
    {
        if (req.Preview != null)
        {
            RunPreviewLoop(req.Preview);
            return;
        }
        var sw = Stopwatch.StartNew();
        double next = sw.Elapsed.TotalSeconds;
        sramTimer.Restart();
        double refresh = DisplayInfo.CurrentRefreshRate();
        double shownAt = 0;

        while (running)
        {
            while (commands.TryDequeue(out var cmd))
            {
                try { cmd(); }
                catch (Exception ex) { Debug.WriteLine(ex); }
            }

            HandleHotkeys();

            if (Paused || MenuPaused)
            {
                audio?.Clear();
                Thread.Sleep(10);
                next = sw.Elapsed.TotalSeconds;
                continue;
            }

            if (FastForwarding)
            {
                // 画面の更新に間に合わないコマは写さない（計算は全部する）
                double t = sw.Elapsed.TotalSeconds;
                skipVideo = t - shownAt < 0.9 / Math.Max(30, refresh);
                if (!skipVideo) shownAt = t;
            }
            else skipVideo = false;

            core!.Run();
            frameCount++;

            if (sramTimer.ElapsedMilliseconds > 10_000)
            {
                SaveSram(force: false);
                sramTimer.Restart();
            }

            if (FastForwarding)
            {
                if (FastSpeed > 0) WaitFrame(sw, ref next, Fps * FastSpeed);
                else next = sw.Elapsed.TotalSeconds;
                continue;
            }

            if (SlowMotion)
            {
                WaitSlow(sw, ref next);
                continue;
            }

            bool vsync = settings.VSync == true && Math.Abs(refresh - Fps) / Fps < 0.01;
            if (vsync)
            {
                // 画面の更新に合わせる（音のずれは音ずれ補正で吸収する）
                WaitDisplay(sw, ref next);
            }
            else if (audio is { IsPlaying: true } && settings.RateControl == true)
            {
                // 音の残量で速度を合わせる（残りが目標を超えている間は待つ）
                var limit = sw.Elapsed.TotalSeconds + 0.1;
                while (running && audio.BufferedMs > audio.TargetLatencyMs && sw.Elapsed.TotalSeconds < limit)
                    Thread.Sleep(1);
                next = sw.Elapsed.TotalSeconds;
            }
            else
            {
                WaitFrame(sw, ref next);
            }
        }
    }

    /// <summary>
    /// 自動プレビュー：冒頭を表示せずに最速で進め、その時点を覚えておき、指定の速さで流して一定時間ごとにそこへ戻す
    /// </summary>
    private void RunPreviewLoop(PreviewOptions p)
    {
        var sw = Stopwatch.StartNew();
        long skipFrames = (long)(Math.Max(0, p.SkipSeconds) * Fps);
        byte[]? loopState = null;
        double loopStart = 0, next = 0;
        publishFrames = skipFrames == 0;

        while (running)
        {
            while (commands.TryDequeue(out var cmd))
            {
                try { cmd(); }
                catch (Exception ex) { Debug.WriteLine(ex); }
            }

            core!.Run();
            frameCount++;

            if (frameCount < skipFrames) continue;
            if (!publishFrames)
            {
                // ここから表示する。戻り先として今の状態を覚える
                publishFrames = true;
                if (p.LoopSeconds > 0) loopState = core.SaveState();
                loopStart = next = sw.Elapsed.TotalSeconds;
                continue;
            }

            if (loopState != null && sw.Elapsed.TotalSeconds - loopStart > p.LoopSeconds)
            {
                core.LoadState(loopState);
                loopStart = sw.Elapsed.TotalSeconds;
            }

            if (p.Speed > 0) WaitFrame(sw, ref next, Fps * p.Speed);
        }
    }

    /// <summary>
    /// 画面の更新に合わせて1コマ待つ。更新の知らせが遅いとき（窓が隠れている、画面が消えている、パソコンが忙しい）は、
    /// 待ち続けるとゲームまで遅くなるので、時計で進める。予定の時刻は、知らせのほうへ少しずつ寄せる
    /// </summary>
    private void WaitDisplay(Stopwatch sw, ref double next)
    {
        double frame = 1.0 / Fps;
        next += frame;
        double now = sw.Elapsed.TotalSeconds;
        if (next < now - 0.1) next = now; // 大きく遅れたら追いつこうとしない
        while (true)
        {
            double limit = next + frame / 4 - sw.Elapsed.TotalSeconds;
            if (limit <= 0 || !VBlank.WaitOne(TimeSpan.FromSeconds(limit))) return;
            now = sw.Elapsed.TotalSeconds;
            if (now < next - frame / 2) continue; // 前のコマのぶんの、遅れて届いた知らせ
            next += Math.Clamp(now - next, -0.0002, 0.0002);
            return;
        }
    }

    /// <summary>
    /// スローの1コマ分を待つ。0.25倍では1コマが約67msあり、短く押したボタンを取りこぼすので、待つ間も割り当てを見る
    /// </summary>
    private void WaitSlow(Stopwatch sw, ref double next)
    {
        double now = sw.Elapsed.TotalSeconds;
        next += 100.0 / SlowSpeed / Fps;
        if (next < now - 0.1) next = now;
        while (running && sw.Elapsed.TotalSeconds < next)
        {
            Thread.Sleep(1);
            HandleHotkeys();
            if (SlowMotion && !Paused) continue;
            next = sw.Elapsed.TotalSeconds; // スローをやめた。残りは待たない
            return;
        }
    }

    private void WaitFrame(Stopwatch sw, ref double next) => WaitFrame(sw, ref next, Fps);

    private void WaitFrame(Stopwatch sw, ref double next, double fps)
    {
        next += 1.0 / fps;
        double now = sw.Elapsed.TotalSeconds;
        if (next < now - 0.1) next = now; // 大きく遅れたら追いつこうとしない
        while (true)
        {
            double remain = next - sw.Elapsed.TotalSeconds;
            if (remain <= 0) break;
            if (remain > 0.002) Thread.Sleep(1);
            else Thread.SpinWait(50);
        }
    }

    // ---------- 画面側からの操作（エミュレーションスレッドで実行） ----------

    private void Post(Action a) => commands.Enqueue(a);

    public void RequestSaveState() => Post(() => SaveState(Slot));
    public void RequestLoadState() => Post(() => LoadState(Slot));
    public void RequestReset() => Post(() => { core?.Reset(); Message?.Invoke(Loc.T("MsgReset")); });

    public void ChangeSlot(int delta) => Post(() => ChangeSlotNow(delta));

    public void SetPaused(bool paused) => Post(() => Paused = paused);

    /// <summary>設定を変えたときに呼ぶ（その場で反映）</summary>
    public void ApplySettings(PlaySettings newSettings)
    {
        var copy = newSettings.Clone();
        Post(() =>
        {
            var old = settings;
            settings = copy;
            if (old.FastSpeed != copy.FastSpeed || old.SlowSpeed != copy.SlowSpeed)
            {
                if (old.FastSpeed != copy.FastSpeed) FastSpeed = FastSpeedOf(copy);
                if (old.SlowSpeed != copy.SlowSpeed) SlowSpeed = SlowSpeedOf(copy);
                UpdateSpeed();
            }
            // スロットの数を減らしたら、選べない番号のままにしない
            int slots = Math.Max(1, copy.StateSlots ?? 10);
            if (Slot >= slots)
            {
                Slot = slots - 1;
                SlotChanged?.Invoke();
            }
            bool optionsDiffer = !DictEquals(old.CoreOptions, copy.CoreOptions);
            if (optionsDiffer) optionsChanged = true;
            if (old.AudioDevice != copy.AudioDevice || old.SampleRate != copy.SampleRate ||
                old.Exclusive != copy.Exclusive || old.LatencyMs != copy.LatencyMs)
                CreateAudio();
            if (old.SaveDir != copy.SaveDir || old.StateDir != copy.StateDir || old.ScreenshotDir != copy.ScreenshotDir ||
                old.FolderMode != copy.FolderMode || old.SaveNextToRom != copy.SaveNextToRom)
            {
                SaveSram(force: true);
                var before = SramPath;
                ResolveDirectories();
                // 新しいフォルダに前からあるセーブは、このあとの保存で上書きされるので、控えを残す
                if (!string.Equals(before, SramPath, StringComparison.OrdinalIgnoreCase))
                    foreach (var f in new[] { SramPath, RtcPath }.Where(File.Exists))
                    {
                        try { File.Copy(f, f + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bak"); }
                        catch (Exception ex) { Debug.WriteLine(ex); }
                    }
            }
            ApplyRuntimeSettings();
        });
    }

    private void ApplyRuntimeSettings()
    {
        if (audio != null)
        {
            audio.Volume = settings.Mute == true ? 0 : Math.Clamp(settings.Volume ?? 80, 0, 100) / 100f;
            audio.RateControl = settings.RateControl == true;
        }
        input.DeadzoneRatio = Math.Clamp(settings.Deadzone ?? 25, 0, 95) / 100.0;
    }

    private static bool DictEquals(Dictionary<string, string>? a, Dictionary<string, string>? b)
    {
        a ??= new();
        b ??= new();
        return a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v == kv.Value);
    }

    // ---------- ステートセーブ ----------

    private void SaveState(int slot)
    {
        if (core == null) return;
        var data = core.SaveState();
        if (data == null)
        {
            Message?.Invoke(Loc.T("MsgStateUnsupported"));
            return;
        }
        // 大きいものは書き切るのに時間がかかるので、ゲームを止めないように別のスレッドで書く。続けて押されたら、順番に書く
        string path = StatePath(slot), dir = StateDir;
        stateWrite = stateWrite.ContinueWith(_ => WriteState(path, dir, data, slot), TaskScheduler.Default);
    }

    /// <summary>クイックセーブを書いている途中のもの（読むときと終わるときは、終わるのを待つ）</summary>
    private Task stateWrite = Task.CompletedTask;

    private void WriteState(string path, string dir, byte[] data, int slot)
    {
        var tmp = path + ".tmp";
        try
        {
            // 途中で失敗したり電源が切れたりしても前のデータが壊れないように、別の名前で書き切ってから入れ替える
            Directory.CreateDirectory(dir);
            DurableFile.Write(tmp, data);
            File.Move(tmp, path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // ここで捕まえないと、ゲームごと止まる
            try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            Message?.Invoke(Loc.F("MsgStateSaveFailed", Loc.Error(ex)));
            return;
        }
        Message?.Invoke(Loc.F("MsgStateSaved", slot));
    }

    private void LoadState(int slot)
    {
        if (core == null) return;
        WaitWrite(stateWrite);
        var path = StatePath(slot);
        if (!File.Exists(path))
        {
            Message?.Invoke(Loc.F("MsgStateNone", slot));
            return;
        }
        byte[] saved;
        try { saved = File.ReadAllBytes(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Message?.Invoke(Loc.T("MsgStateFailed"));
            return;
        }
        bool ok = core.LoadState(saved);
        audio?.Clear();
        Message?.Invoke(ok ? Loc.F("MsgStateLoaded", slot) : Loc.T("MsgStateFailed"));
    }

    // ---------- バッテリーバックアップ ----------

    private void LoadSram()
    {
        if (core == null) return;
        sram.Apply(core.Memory(Retro.MemorySaveRam));
        rtc.Apply(core.Memory(Retro.MemoryRtc));
    }

    private void SaveSram(bool force)
    {
        if (core == null) return;
        if (force)
        {
            WaitWrite(sramWrite);
            WriteSram(SramPath, core.Memory(Retro.MemorySaveRam), RtcPath, core.Memory(Retro.MemoryRtc), true);
            return;
        }
        // 遊んでいる間は、書き切るのを待つとゲームが引っかかるので、写しを別のスレッドで書く
        if (!sramWrite.IsCompleted) return;
        byte[] ram = core.Memory(Retro.MemorySaveRam).ToArray(), clock = core.Memory(Retro.MemoryRtc).ToArray();
        string ramPath = SramPath, clockPath = RtcPath;
        sramWrite = Task.Run(() => WriteSram(ramPath, ram, clockPath, clock, false));
    }

    /// <summary>書き終わるのを待つ。思わぬ失敗があっても、このあとの保存は続ける</summary>
    private static void WaitWrite(Task write)
    {
        try { write.Wait(); }
        catch (AggregateException ex) { AppLog.Write("save: " + ex.InnerException); }
    }

    /// <summary>別のスレッドで書いている途中のセーブ</summary>
    private Task sramWrite = Task.CompletedTask;

    private void WriteSram(string ramPath, ReadOnlySpan<byte> ram, string clockPath, ReadOnlySpan<byte> clock, bool force)
    {
        bool ok = sram.Write(ramPath, ram, force);
        ok &= rtc.Write(clockPath, clock, force);
        // 書けないままなら、遊んでいるうちに知らせる（書けるようになるまで、保存のたびに試し直す）
        if (!ok && !saveWarned) Message?.Invoke(Loc.T("SaveWriteFailed"));
        saveWarned = !ok;
    }

    // ---------- ホットキー ----------

    private long resetPressedAt = long.MinValue / 2;

    private void HandleHotkeys()
    {
        var hk = settings.Input?.Hotkeys;
        if (hk == null) return;
        foreach (var name in InputProfile.HotkeyNames)
        {
            // キーボードモードではキーボードの割り当てを使わず、メニューは F12、全画面は F11 にする（ほかのキーはゲームが使う）
            bool now = hk.TryGetValue(name, out var list) && input.AnyActive(HotkeyBindings(list), 0)
                       || KeyboardMode && (name == "Menu" && input.KeyDown(VkMenu) || name == "Fullscreen" && input.KeyDown(VkFullscreen));
            hotkeyPrev.TryGetValue(name, out var before);
            hotkeyPrev[name] = now;

            if (name == "FastForward")
            {
                if (fastHeld != now && !MenuPaused)
                {
                    fastHeld = now;
                    UpdateSpeed();
                }
                continue;
            }
            if (name == "SlowMotion")
            {
                if (slowHeld != now && !MenuPaused)
                {
                    slowHeld = now;
                    UpdateSpeed();
                }
                continue;
            }
            if (!now || before) continue;
            if (MenuPaused && name != "Menu" && name != "Exit") continue;

            switch (name)
            {
                case "FastForwardToggle":
                    FastToggled = !FastToggled;
                    if (FastToggled) SlowToggled = false;
                    UpdateSpeed();
                    break;
                case "SlowMotionToggle":
                    SlowToggled = !SlowToggled;
                    if (SlowToggled) FastToggled = false;
                    UpdateSpeed();
                    break;
                case "SaveState": SaveState(Slot); break;
                case "LoadState": LoadState(Slot); break;
                case "SlotPrev": ChangeSlotNow(-1); break;
                case "SlotNext": ChangeSlotNow(1); break;
                case "Reset":
                    // 1つのキーで進み具合が消えないように、続けて2回押したときだけリセットする
                    if (Environment.TickCount64 - resetPressedAt < 3000)
                    {
                        resetPressedAt = long.MinValue / 2;
                        core?.Reset();
                        Message?.Invoke(Loc.T("MsgReset"));
                    }
                    else
                    {
                        resetPressedAt = Environment.TickCount64;
                        Message?.Invoke(Loc.T("MsgResetAgain"));
                    }
                    break;
                case "Pause":
                    Paused = !Paused;
                    Message?.Invoke(Paused ? Loc.T("MsgPaused") : Loc.T("MsgResumed"));
                    break;
                default: Hotkey?.Invoke(name); break;
            }
        }
    }

    private void ChangeSlotNow(int delta)
    {
        int slots = Math.Max(1, settings.StateSlots ?? 10);
        Slot = ((Slot + delta) % slots + slots) % slots;
        SlotChanged?.Invoke();
        Message?.Invoke(Loc.F("MsgSlot", Slot));
    }

    // ---------- 映像 ----------

    /// <summary>新しいフレームがあれば dst に写す（UIスレッドから呼ぶ）</summary>
    public bool TryGetFrame(ref int[] dst, out int width, out int height, ref long serial)
    {
        lock (frameLock)
        {
            width = frontW;
            height = frontH;
            if (serial == frameSerial || frontW == 0) return false;
            if (dst.Length < frontW * frontH) dst = new int[frontW * frontH];
            Array.Copy(frontBuffer, dst, frontW * frontH);
            serial = frameSerial;
            return true;
        }
    }

    public void OnPixelFormat(uint format) => pixelFormat = format;

    public void OnVideo(IntPtr data, uint width, uint height, nuint pitch)
    {
        if (data == IntPtr.Zero || width == 0 || height == 0) // 前のフレームをそのまま使う
        {
            sendsEmptyFrames = true;
            return;
        }
        if (!publishFrames) return; // プレビューで冒頭を飛ばしている間は変換もしない
        if (skipVideo && !sendsEmptyFrames) return;
        int w = (int)width, h = (int)height;
        if (backBuffer.Length < w * h) backBuffer = new int[w * h];

        if (data == Retro.HwFrameBufferValid)
        {
            gl?.ReadFrame(w, h, backBuffer, w);
        }
        else
        {
            byte* src = (byte*)data;
            fixed (int* dstBase = backBuffer)
            {
                for (int y = 0; y < h; y++)
                {
                    byte* row = src + (long)y * (long)pitch;
                    int* d = dstBase + y * w;
                    switch (pixelFormat)
                    {
                        case Retro.PixelXrgb8888:
                        {
                            uint* s = (uint*)row;
                            for (int x = 0; x < w; x++) d[x] = (int)(s[x] | 0xFF000000);
                            break;
                        }
                        case Retro.PixelRgb565:
                        {
                            ushort* s = (ushort*)row;
                            for (int x = 0; x < w; x++)
                            {
                                int c = s[x];
                                int r = (c >> 11) & 0x1F, g = (c >> 5) & 0x3F, b = c & 0x1F;
                                d[x] = unchecked((int)0xFF000000) | ((r << 3 | r >> 2) << 16) | ((g << 2 | g >> 4) << 8) | (b << 3 | b >> 2);
                            }
                            break;
                        }
                        default:
                        {
                            ushort* s = (ushort*)row;
                            for (int x = 0; x < w; x++)
                            {
                                int c = s[x];
                                int r = (c >> 10) & 0x1F, g = (c >> 5) & 0x1F, b = c & 0x1F;
                                d[x] = unchecked((int)0xFF000000) | ((r << 3 | r >> 2) << 16) | ((g << 3 | g >> 2) << 8) | (b << 3 | b >> 2);
                            }
                            break;
                        }
                    }
                }
            }
        }

        lock (frameLock)
        {
            (frontBuffer, backBuffer) = (backBuffer, frontBuffer);
            frontW = w;
            frontH = h;
            frameSerial++;
        }

        // ときどき画面の一部を見て、変化したかを記録する
        if (frameSerial % 10 == 0)
        {
            int sig = 17;
            var buf = frontBuffer;
            for (int i = 0; i < w * h; i += 61) sig = sig * 31 + buf[i];
            if (sig != lastSignature)
            {
                lastSignature = sig;
                sinceChange.Restart();
            }
        }
    }

    public void OnGeometry(RetroGameGeometry geometry) => ApplyGeometry(geometry);

    public void OnAvInfo(RetroSystemAvInfo info) => ApplyAvInfo(info);

    public void OnRotation(uint rotation)
    {
        Rotation = rotation & 3;
        GeometryChanged?.Invoke();
    }

    public void OnMessage(string text, int frames)
    {
        if (!string.IsNullOrWhiteSpace(text)) Message?.Invoke(text);
    }

    public void OnShutdown() => running = false;

    // ---------- 音声 ----------

    public void OnAudio(IntPtr frames, int count)
    {
        if (FastForwarding || SlowMotion || audio == null) return;
        audio.Write((short*)frames, count);
    }

    // ---------- 入力 ----------

    public void OnInputPoll()
    {
        var profile = settings.Input;
        // プレビューでは何も押さない（タイトル画面のデモを見せる）
        if (profile == null || req.Preview != null) return;
        if (KeyboardMode) SendKeyboardEvents();
        if (MouseMode) ReadMouse();
        int turboRate = Math.Max(1, settings.TurboRate ?? 3);
        bool turboOn = frameCount / turboRate % 2 == 0;
        for (int p = 0; p < 4; p++)
        {
            ushort mask = 0;
            if (p < profile.Players.Count)
            {
                var map = profile.Players[p];
                for (int id = 0; id < InputProfile.Controls.Length; id++)
                {
                    var name = InputProfile.Controls[id];
                    if (!map.Buttons.TryGetValue(name, out var list) || !input.AnyActive(PadBindings(list), p)) continue;
                    if (map.Turbo.Contains(name) && !turboOn) continue;
                    mask |= (ushort)(1 << ControlToRetro(id));
                }
            }
            // パッドの同時押しのホットキー（メニューの Back＋Start など）を押している間は、そのパッドのボタンをゲームに送らない
            if (mask != 0 && PadComboHeld(p)) mask = 0;
            padMask[p] = mask;
            analog[p, 0] = input.Stick(p, InputProfile.AxisLeftX, profile.Players.ElementAtOrDefault(p));
            analog[p, 1] = input.Stick(p, InputProfile.AxisLeftY, profile.Players.ElementAtOrDefault(p));
            analog[p, 2] = input.Stick(p, InputProfile.AxisRightX, profile.Players.ElementAtOrDefault(p));
            analog[p, 3] = input.Stick(p, InputProfile.AxisRightY, profile.Players.ElementAtOrDefault(p));
        }
    }

    private bool PadComboHeld(int player) =>
        player == 0 && settings.Input?.Hotkeys is { } hk
        && hk.Values.Any(list => list.Any(b => b.Kind is "Button" or "JoyButton" && b.With > 0 && input.IsActive(b, 0)));

    /// <summary>InputProfile.Controls の並び → libretro のボタン番号</summary>
    private static int ControlToRetro(int index) => index switch
    {
        0 => Retro.JoyUp, 1 => Retro.JoyDown, 2 => Retro.JoyLeft, 3 => Retro.JoyRight,
        4 => Retro.JoyA, 5 => Retro.JoyB, 6 => Retro.JoyX, 7 => Retro.JoyY,
        8 => Retro.JoyL, 9 => Retro.JoyR, 10 => Retro.JoyL2, 11 => Retro.JoyR2,
        12 => Retro.JoyL3, 13 => Retro.JoyR3, 14 => Retro.JoySelect, _ => Retro.JoyStart
    };

    public short OnInputState(uint port, uint device, uint index, uint id)
    {
        if (port >= 4 || MenuPaused) return 0;
        switch (device & 0xFF)
        {
            case Retro.DeviceJoypad:
                if (id == Retro.DeviceIdJoypadMask) return (short)padMask[port];
                return id < 16 && (padMask[port] & (1 << (int)id)) != 0 ? (short)1 : (short)0;
            case Retro.DeviceAnalog:
                if (index == Retro.AnalogLeft && id <= 1) return analog[port, (int)id];
                if (index == Retro.AnalogRight && id <= 1) return analog[port, 2 + (int)id];
                if (index == 2 && id < 16) return (padMask[port] & (1 << (int)id)) != 0 ? short.MaxValue : (short)0;
                return 0;
            case Retro.DeviceMouse:
            {
                // 1人目だけ。X・Y は前のフレームからの動き、2〜：左・右ボタン、6：中ボタン
                if (!MouseMode || port != 0) return 0;
                return id switch
                {
                    0 => (short)Math.Clamp(mouseDx, short.MinValue, short.MaxValue),
                    1 => (short)Math.Clamp(mouseDy, short.MinValue, short.MaxValue),
                    2 => mouseLeft ? (short)1 : (short)0,
                    3 => mouseRight ? (short)1 : (short)0,
                    6 => mouseMiddle ? (short)1 : (short)0,
                    _ => 0
                };
            }
            case Retro.DeviceKeyboard:
            {
                // パソコン系の機種：id は RETROK_*。キーボードモードのときだけ答える
                if (!KeyboardMode) return 0;
                return GameKey(KeyboardMap.ToVk(id)) ? (short)1 : (short)0;
            }
            case Retro.DevicePointer:
                // DS・3DS のタッチ画面：ゲーム画面上のマウス（1人目だけ、1本指）
                if (port != 0 || index != 0 || req.Preview != null) return 0;
                var (px, py, down, inside) = pointer;
                return id switch
                {
                    0 => px,
                    1 => py,
                    2 => down && inside ? (short)1 : (short)0,
                    3 => down && inside ? (short)1 : (short)0,
                    15 => inside ? (short)0 : (short)1,
                    _ => 0
                };
        }
        return 0;
    }

    private volatile Tuple<short, short, bool, bool> pointerState = Tuple.Create((short)0, (short)0, false, false);
    private (short x, short y, bool down, bool inside) pointer => (pointerState.Item1, pointerState.Item2, pointerState.Item3, pointerState.Item4);

    /// <summary>ゲーム画面上のマウスの位置（-0x7FFF〜0x7FFF、画面の左上が負）と左ボタンの状態。UIスレッドから呼ぶ</summary>
    public void SetPointer(short x, short y, bool down, bool inside) => pointerState = Tuple.Create(x, y, down, inside);

    private readonly ushort[,] rumble = new ushort[4, 2];

    public bool OnRumble(uint port, int effect, ushort strength)
    {
        if (port >= 4 || effect is < 0 or > 1) return false;
        if (rumble[port, effect] == strength) return true;
        rumble[port, effect] = strength;
        input.Rumble((int)port, rumble[port, 0], rumble[port, 1], strength == 0 && rumble[port, 1 - effect] == 0 ? 0u : 5000u);
        return true;
    }

    // ---------- コア固有の設定 ----------

    /// <summary>プレイ設定で選んだ値。無ければ、機種ごとの初期値（ビデオパック+ なら G7400 など）</summary>
    public string? GetOptionValue(string key) =>
        AnyCheatOn && CheatSupport.RequiredOption(req.CoreName, key) is string forced ? forced :
        settings.CoreOptions != null && settings.CoreOptions.TryGetValue(key, out var v) ? v
        : portraitCartridge && key == WonderSwan.RotateOption ? "portrait"
        : CoreCatalog.DefaultCoreOption(req.System, req.CoreName, key);

    public bool ConsumeOptionsChanged()
    {
        if (!optionsChanged) return false;
        optionsChanged = false;
        return true;
    }

    public IReadOnlyList<CoreOption> DeclaredOptions { get; private set; } = Array.Empty<CoreOption>();

    public void OnOptionsDeclared(IReadOnlyList<CoreOption> options)
    {
        DeclaredOptions = options.ToList();
        Storage.SaveCoreOptions(req.CoreName, options);
    }

    // ---------- ハードウェア描画 ----------

    public bool OnHwRender(ref RetroHwRenderCallback hw)
    {
        if (hw.ContextType is not (Retro.HwContextOpenGl or Retro.HwContextOpenGlCore))
            return false;
        useHw = true;
        try
        {
            gl?.Dispose();
            // Mupen64Plus-Next の描画部品（GLideN64）は OpenGL 3.3 以上の形でしか動かないが、版を指定せずに頼んでくる。
            // Windows では何も言わなくても最新版が渡るが、Mac では 2.1 になってしまうので、新しいほうを渡す
            gl = new GlContext(hw, 1024, 1024, modern: req.CoreName == "mupen64plus_next");
            AppLog.Write($"OpenGL: type={hw.ContextType} {hw.VersionMajor}.{hw.VersionMinor} -> {gl.Description}");
            hwCallback = hw;
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Write($"OpenGL failed: type={hw.ContextType} {hw.VersionMajor}.{hw.VersionMinor}: {ex.Message}");
            gl = null;
            return false;
        }
    }

    public IntPtr HwGetCurrentFramebuffer() => (IntPtr)(gl?.Framebuffer ?? 0);

    public IntPtr HwGetProcAddress(string name) => gl?.Proc(name) ?? IntPtr.Zero;
}

/// <summary>画面の情報</summary>
public static class DisplayInfo
{
    public static double CurrentRefreshRate()
    {
        try { return OperatingSystem.IsMacOS() ? MacNative.RefreshRate() : 60; }
        catch { return 60; }
    }

    /// <summary>主画面で使える画面モード（"1920x1080@60" の形）</summary>
    public static List<string> Modes()
    {
        try { return OperatingSystem.IsMacOS() ? MacNative.DisplayModes().Select(m => $"{m.w}x{m.h}@{m.f}").ToList() : new(); }
        catch { return new(); }
    }

    /// <summary>全画面のあいだだけ画面モードを変える（成功したら true）</summary>
    public static bool ChangeMode(string mode)
    {
        var m = System.Text.RegularExpressions.Regex.Match(mode ?? "", @"^(\d+)x(\d+)@(\d+)$");
        if (!m.Success || !OperatingSystem.IsMacOS()) return false;
        try { return MacNative.SetDisplayMode(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)); }
        catch { return false; }
    }

    public static void RestoreMode()
    {
        try { if (OperatingSystem.IsMacOS()) MacNative.RestoreDisplayMode(); }
        catch { }
    }
}

/// <summary>マウスのカーソルの位置を読む・動かす（マウスを使う機種で、画面の端で止まらないように）</summary>
internal static class PointerControl
{
    public struct Point { public int X, Y; }

    public static bool Get(out Point p)
    {
        p = default;
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                var c = MacNative.CursorPosition();
                p = new Point { X = (int)Math.Round(c.X), Y = (int)Math.Round(c.Y) };
                return true;
            }
            return GetCursorPos(out p);
        }
        catch { return false; }
    }

    public static void Set(int x, int y)
    {
        try
        {
            if (OperatingSystem.IsMacOS()) MacNative.MoveCursor(new MacNative.CGPoint { X = x, Y = y });
            else SetCursorPos(x, y);
        }
        catch { }
    }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
}

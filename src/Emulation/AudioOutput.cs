// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using JPEmuRenamer.Platform;

namespace JPEmuRenamer.Emulation;

/// <summary>
/// コアが出す音（16bitステレオ）を、出力デバイスの周波数に変換して再生する（SDL2。Mac では CoreAudio で鳴る）。
/// 音ずれ補正を有効にすると、バッファの残量に合わせて変換の比率をわずかに変え、音切れや遅れの蓄積を防ぐ。
/// </summary>
public sealed unsafe class AudioOutput : IDisposable
{
    private readonly object gate = new();
    private readonly float[] ring;
    private int readPos, writePos, count;
    private uint device;
    private GCHandle self;
    private bool initialized;
    private double inputRate;
    private double frac;
    private float lastL, lastR;

    public int OutputRate { get; }
    public float Volume { get; set; } = 1f;
    public bool RateControl { get; set; } = true;
    public int TargetLatencyMs { get; }

    /// <param name="deviceId">出力先の名前（空なら、いまの既定の出力先）</param>
    public AudioOutput(double inputRate, string deviceId, int sampleRate, int latencyMs)
    {
        this.inputRate = inputRate > 0 ? inputRate : 44100;
        TargetLatencyMs = Math.Clamp(latencyMs, 16, 500);
        int rate = sampleRate is 44100 or 48000 ? sampleRate : 48000;
        OutputRate = rate;
        // リングバッファは目標遅延の4倍（最低0.5秒）
        ring = new float[Math.Max(rate / 2, rate * TargetLatencyMs * 4 / 1000) * 2];

        try
        {
            lock (Sdl2.InitLock) initialized = Sdl2.InitSubSystem(Sdl2.InitAudio) == 0;
            if (!initialized)
            {
                AppLog.Write("audio init failed: " + Sdl2.GetError());
                return;
            }
            self = GCHandle.Alloc(this);
            // 1回に渡す量は、目標の遅れの半分以下で、2のべき乗
            int samples = 128;
            while (samples * 2 <= rate * TargetLatencyMs / 2000 && samples < 4096) samples *= 2;
            var want = new Sdl2.AudioSpec
            {
                Freq = rate, Format = Sdl2.AudioF32, Channels = 2, Samples = (ushort)samples,
                Callback = &Fill, UserData = (void*)GCHandle.ToIntPtr(self)
            };
            Sdl2.AudioSpec got;
            if (!string.IsNullOrEmpty(deviceId)) device = Sdl2.OpenAudioDevice(deviceId, 0, &want, &got, 0);
            // 選んだ出力先が外されているときは、既定の出力先で鳴らす
            if (device == 0) device = Sdl2.OpenAudioDevice(null, 0, &want, &got, 0);
            if (device == 0) AppLog.Write("audio open failed: " + Sdl2.GetError());
            else Sdl2.PauseAudioDevice(device, 0);
        }
        catch (Exception ex)
        {
            AppLog.Write("audio: " + ex);
        }
    }

    public bool IsPlaying => device != 0;

    public void SetInputRate(double rate)
    {
        if (rate > 0) lock (gate) inputRate = rate;
    }

    /// <summary>バッファに溜まっている音の長さ（ミリ秒）</summary>
    public double BufferedMs
    {
        get { lock (gate) return count / 2 * 1000.0 / OutputRate; }
    }

    public void Clear()
    {
        lock (gate) { readPos = writePos = count = 0; }
    }

    /// <summary>コアの音（16bit、左右交互）を受け取り、変換してバッファに積む</summary>
    public void Write(short* frames, int frameCount)
    {
        if (frameCount <= 0) return;
        lock (gate)
        {
            double ratio = inputRate / OutputRate;
            if (RateControl)
            {
                // 残量が目標より多ければ少し速く（出力を減らす）、少なければ少し遅く
                double target = TargetLatencyMs / 1000.0 * OutputRate * 2;
                double delta = Math.Clamp((count - target) / Math.Max(1, target), -1, 1);
                ratio *= 1 + 0.005 * delta;
            }

            for (int i = 0; i < frameCount; i++)
            {
                float l = frames[i * 2] / 32768f, r = frames[i * 2 + 1] / 32768f;
                // 直前のサンプルとの間を直線で補間して出力の周波数に合わせる
                while (frac < 1.0)
                {
                    Push(lastL + (l - lastL) * (float)frac, lastR + (r - lastR) * (float)frac);
                    frac += ratio;
                }
                frac -= 1.0;
                lastL = l;
                lastR = r;
            }
        }
    }

    private void Push(float l, float r)
    {
        if (count + 2 > ring.Length)
        {
            // 溢れたら古いものを捨てる
            readPos = (readPos + 2) % ring.Length;
            count -= 2;
        }
        ring[writePos] = l;
        ring[writePos + 1] = r;
        writePos = (writePos + 2) % ring.Length;
        count += 2;
    }

    /// <summary>再生側（SDL の音のスレッド）から呼ばれる</summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void Fill(void* user, byte* stream, int bytes)
    {
        try
        {
            if (GCHandle.FromIntPtr((IntPtr)user).Target is AudioOutput a) a.Read((float*)stream, bytes / 4);
            else new Span<byte>(stream, bytes).Clear();
        }
        catch { new Span<byte>(stream, bytes).Clear(); }
    }

    private void Read(float* dest, int samples)
    {
        float vol = Volume;
        lock (gate)
        {
            for (int i = 0; i < samples; i++)
            {
                float v = 0;
                if (count > 0)
                {
                    v = ring[readPos] * vol;
                    readPos = (readPos + 1) % ring.Length;
                    count--;
                }
                dest[i] = v;
            }
        }
    }

    public void Dispose()
    {
        try
        {
            // 閉じるのは、再生側の呼び出しが終わってから返ってくる
            if (device != 0) Sdl2.CloseAudioDevice(device);
            device = 0;
            if (initialized) lock (Sdl2.InitLock) Sdl2.QuitSubSystem(Sdl2.InitAudio);
            initialized = false;
        }
        catch (Exception ex) { Debug.WriteLine(ex); }
        if (self.IsAllocated) self.Free();
    }

    /// <summary>出力デバイスの一覧（ID, 名前）。SDL では名前がそのまま ID になる</summary>
    public static List<(string id, string name)> Devices()
    {
        var list = new List<(string, string)>();
        try
        {
            lock (Sdl2.InitLock)
            {
                if (Sdl2.InitSubSystem(Sdl2.InitAudio) != 0) return list;
                int n = Sdl2.GetNumAudioDevices(0);
                for (int i = 0; i < n; i++)
                    if (Sdl2.GetAudioDeviceName(i) is { Length: > 0 } name) list.Add((name, name));
                Sdl2.QuitSubSystem(Sdl2.InitAudio);
            }
        }
        catch (Exception ex) { AppLog.Write("audio devices: " + ex.Message); }
        return list;
    }
}

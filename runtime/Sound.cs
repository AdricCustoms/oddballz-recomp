// WAVEMIX.DLL, rewritten: the game opens each sound from memory (an MMIOINFO pointing at a RIFF WAVE image it read
// from a breed file) and plays it on one of 8 channels with "use the least recently used channel". Here every wave
// is decoded once to 22050 Hz 16-bit mono, and a background thread mixes the channels into a waveOut stream.
// Unlike the original, sound keeps playing while the game is inactive (desktop mode is inactive most of the time),
// unless the player switched that off (Options.BackgroundSound). sndPlaySound sounds in memory use a ninth channel.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using static Recomp.Cpu;
using static Recomp.Imp;

namespace Recomp;

public static unsafe partial class Imp
{
    public static void WAVEMIX_15() { var a = new Args(4); a.L(); Mixer.Start(); a.Ret(Mixer.Session); }       // ConfigureInit(lpConfig) -> hMix
    public static void WAVEMIX_4() { var a = new Args(4); a.W(); Mixer.Activate(a.W() != 0); a.Ret(0); }     // Activate(hMix, f)
    public static void WAVEMIX_5()      // OpenWave(hMix, szWave, hInst, flags) -> LPMIXWAVE
    {
        var a = new Args(12); a.W(); uint name = a.L(); a.W(); uint flags = a.L();
        a.Ret32(Mixer.Open(name, flags));
    }
    public static void WAVEMIX_6() { var a = new Args(8); a.W(); a.W(); a.L(); a.Ret(0); }                    // OpenChannel: all 8 are always open
    public static void WAVEMIX_7() { var a = new Args(4); a.Ret(Mixer.Play(a.L())); }                         // Play(lpMixPlayParams)
    public static void WAVEMIX_8() { var a = new Args(8); a.W(); int ch = (short)a.W(); uint f = a.L(); Mixer.Flush(ch, (f & 1) != 0); a.Ret(0); }   // FlushChannel(hMix, ch, flags)
    public static void WAVEMIX_9() { var a = new Args(8); a.W(); int ch = (short)a.W(); uint f = a.L(); Mixer.Flush(ch, (f & 1) != 0); a.Ret(0); }   // CloseChannel(hMix, ch, flags)
    public static void WAVEMIX_10() { var a = new Args(6); a.W(); Mixer.Free(a.L()); a.Ret(0); }              // FreeWave(hMix, lpMixWave)
    public static void WAVEMIX_11() { var a = new Args(2); a.W(); Mixer.Flush(0, true); a.Ret(0); }           // CloseSession(hMix)
    public static void WAVEMIX_12() { Ret(0); }                                                               // Pump: mixing runs on its own thread
}

public static unsafe class Mixer
{
    public const uint Session = 0x5A5A;
    const int Rate = 22050, Channels = 8, Snd = Channels, BlockSamples = 441, Blocks = 4;     // 20 ms blocks, 80 ms queued

    class Wave { public short[] Pcm; public uint Block; }
    class Voice { public Wave W; public int Pos, Loops; }

    static readonly object sync = new();
    static readonly Dictionary<uint, Wave> waves = new();       // by the LPMIXWAVE handed to the game
    static readonly List<Voice>[] queue = new List<Voice>[Channels + 1];    // the last one is sndPlaySound's
    static readonly long[] lastUsed = new long[Channels];
    static long useCount;
    static bool started;
    static readonly ManualResetEventSlim ready = new();
    static volatile bool live, active = true;                                  // the output device is open; until then nothing is queued
    static IntPtr dev;

    public static void Start()
    {
        if (started) return;
        started = true;
        for (int i = 0; i <= Channels; i++) queue[i] = new List<Voice>();
        if (Host.NoSound) return;
        var t = new Thread(Run) { IsBackground = true, Name = "Mixer", Priority = ThreadPriority.AboveNormal };
        t.Start();
        ready.Wait(1000);                           // so the first sounds aren't dropped
    }

    // ---- the game's side (called on the game thread) ----

    public static uint Open(uint name, uint flags)
    {
        Start();
        byte[] riff = null;
        if ((flags & 4) != 0)                       // WMIX_MEMORY: name is an MMIOINFO whose buffer holds the file
        {
            byte* mi = Ptr(name);
            uint len = *(uint*)(mi + 0x10), buf = *(uint*)(mi + 0x14);
            if (buf != 0 && len > 12) { riff = new byte[len]; Marshal.Copy((IntPtr)Ptr(buf), riff, 0, (int)len); }
        }
        else if ((flags & 1) != 0 && name != 0)     // WMIX_FILE (not used by Oddballz)
        {
            try { riff = System.IO.File.ReadAllBytes(Files.Resolve(Str(name))); } catch { }
        }
        short[] pcm = riff == null ? null : Decode(riff);
        if (pcm == null) { Host.Log($"WaveMixOpenWave: unreadable sound (flags {flags:X})"); return 0; }

        uint sel = Mem16.Alloc(64);                 // a MIXWAVE: PCMWAVEFORMAT, WAVEHDR, file name
        byte* p = Ptr(sel << 16);
        new Span<byte>(p, 64).Clear();
        *(ushort*)p = 1; *(ushort*)(p + 2) = 1; *(uint*)(p + 4) = Rate; *(uint*)(p + 8) = Rate * 2;
        *(ushort*)(p + 12) = 2; *(ushort*)(p + 14) = 16;
        *(uint*)(p + 20) = (uint)pcm.Length * 2;
        lock (sync) waves[sel << 16] = new Wave { Pcm = pcm, Block = sel };
        if (Host.Trace) Host.Log($"WaveMixOpenWave -> {sel:X}: {pcm.Length * 1000 / Rate} ms");
        return sel << 16;
    }

    public static uint Play(uint lpParams)
    {
        byte* p = Ptr(lpParams);
        int ch = *(short*)(p + 4);
        uint lpWave = *(uint*)(p + 6), flags = *(uint*)(p + 12);
        int loops = *(ushort*)(p + 16);
        lock (sync)
        {
            if (!waves.TryGetValue(lpWave, out var w)) return 1;
            if (!live || !active) return 0;
            if ((flags & 2) != 0)                   // WMIX_USELRUCHANNEL: an idle channel, else the least recently used
            {
                ch = -1;
                for (int i = 0; i < Channels; i++)
                    if (queue[i].Count == 0 && (ch < 0 || lastUsed[i] < lastUsed[ch])) ch = i;
                if (ch < 0) { ch = 0; for (int i = 1; i < Channels; i++) if (lastUsed[i] < lastUsed[ch]) ch = i; }
            }
            if (ch < 0 || ch >= Channels) return 1;
            if ((flags & 1) != 0) queue[ch].Clear();    // WMIX_CLEARQUEUE
            queue[ch].Add(new Voice { W = w, Loops = loops == 0xFFFF ? int.MaxValue : loops });
            lastUsed[ch] = ++useCount;
            if (Host.Trace) Host.Log($"WaveMixPlay {lpWave >> 16:X} on {ch}, flags {flags:X}, loops {loops}");
        }
        return 0;
    }

    public static void Activate(bool on)
    {
        if (Options.BackgroundSound) return;
        active = on;
        if (!on) lock (sync) foreach (var q in queue) q?.Clear();
    }

    /// <summary>sndPlaySound with SND_MEMORY (4): lpSound is a whole RIFF file. Plays on its own channel, replacing
    /// what was there; SND_LOOP (8) repeats until stopped. Returns false if the data can't be read.</summary>
    public static bool PlaySnd(uint lpSound, uint flags)
    {
        Start();
        if (!live) return false;
        byte* p = Ptr(lpSound);
        if (*(uint*)p != 0x46464952) return false;                    // "RIFF"
        uint len = *(uint*)(p + 4) + 8;
        if (len > 16 << 20) return false;
        var riff = new byte[len]; Marshal.Copy((IntPtr)p, riff, 0, (int)len);
        var pcm = Decode(riff);
        if (pcm == null) return false;
        lock (sync)
        {
            queue[Snd].Clear();
            if (active) queue[Snd].Add(new Voice { W = new Wave { Pcm = pcm }, Loops = (flags & 8) != 0 ? int.MaxValue : 0 });
        }
        return true;
    }
    public static void StopSnd() { lock (sync) queue[Snd]?.Clear(); }

    public static void Flush(int ch, bool all)
    {
        lock (sync)
            for (int i = 0; i < Channels; i++)
                if (all || i == ch) queue[i]?.Clear();
    }

    public static void Free(uint lpWave)
    {
        lock (sync)
        {
            if (!waves.Remove(lpWave, out var w)) return;
            foreach (var q in queue) q?.RemoveAll(v => v.W == w);
            Mem16.Free(w.Block);
        }
    }

    // RIFF WAVE (PCM, 8 or 16 bit, any rate and channel count) -> 22050 Hz 16-bit mono
    static short[] Decode(byte[] f)
    {
        if (f.Length < 12 || f[0] != 'R' || f[1] != 'I' || f[2] != 'F' || f[3] != 'F') return null;
        int fmtTag = 0, chans = 0, rate = 0, bits = 0, dataOff = -1, dataLen = 0;
        for (int o = 12; o + 8 <= f.Length;)
        {
            string id = System.Text.Encoding.ASCII.GetString(f, o, 4);
            int len = BitConverter.ToInt32(f, o + 4);
            if (len < 0) break;
            if (id == "fmt " && len >= 16)
            {
                fmtTag = BitConverter.ToUInt16(f, o + 8); chans = BitConverter.ToUInt16(f, o + 10);
                rate = BitConverter.ToInt32(f, o + 12); bits = BitConverter.ToUInt16(f, o + 22);
            }
            else if (id == "data") { dataOff = o + 8; dataLen = Math.Min(len, f.Length - dataOff); }
            o += 8 + len + (len & 1);
        }
        if (fmtTag != 1 || chans < 1 || rate <= 0 || (bits != 8 && bits != 16) || dataOff < 0) return null;
        int frame = chans * bits / 8, n = dataLen / frame;
        var src = new float[n];
        for (int i = 0; i < n; i++)
        {
            float s = 0;
            for (int c = 0; c < chans; c++)
            {
                int at = dataOff + i * frame + c * bits / 8;
                s += bits == 8 ? (f[at] - 128) * 256 : BitConverter.ToInt16(f, at);
            }
            src[i] = s / chans;
        }
        if (rate == Rate) return Array.ConvertAll(src, x => (short)x);
        int m = (int)((long)n * Rate / rate);
        var dst = new short[m];
        double step = (double)rate / Rate;
        for (int i = 0; i < m; i++)
        {
            double x = i * step; int a = (int)x; double t = x - a;
            float s0 = src[Math.Min(a, n - 1)], s1 = src[Math.Min(a + 1, n - 1)];
            dst[i] = (short)(s0 + (s1 - s0) * t);
        }
        return dst;
    }

    // ---- the output side (background thread) ----

    static void Mix(short* outp, int count)
    {
        var acc = new int[count];
        lock (sync)
            for (int c = 0; c <= Channels; c++)
            {
                var q = queue[c];
                int i = 0;
                while (i < count && q.Count > 0)
                {
                    var v = q[0]; var pcm = v.W.Pcm;
                    int take = Math.Min(count - i, pcm.Length - v.Pos);
                    for (int k = 0; k < take; k++) acc[i + k] += pcm[v.Pos + k];
                    i += take; v.Pos += take;
                    if (v.Pos >= pcm.Length)
                    {
                        if (v.Loops > 0) { v.Loops--; v.Pos = 0; if (pcm.Length == 0) q.RemoveAt(0); }
                        else q.RemoveAt(0);
                    }
                }
            }
        int vol = Options.Volume;
        for (int i = 0; i < count; i++) outp[i] = (short)Math.Clamp(acc[i] * vol / 100, short.MinValue, short.MaxValue);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WAVEFORMATEX { public ushort wFormatTag, nChannels; public uint nSamplesPerSec, nAvgBytesPerSec; public ushort nBlockAlign, wBitsPerSample, cbSize; }
    [StructLayout(LayoutKind.Sequential)]
    struct WAVEHDR { public IntPtr lpData; public uint dwBufferLength, dwBytesRecorded; public IntPtr dwUser; public uint dwFlags, dwLoops; public IntPtr lpNext, reserved; }
    [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, uint dev, ref WAVEFORMATEX fmt, IntPtr callback, IntPtr inst, uint flags);
    [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, WAVEHDR* hdr, int size);
    [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, WAVEHDR* hdr, int size);
    [DllImport("kernel32.dll")] static extern IntPtr CreateEventW(IntPtr sa, bool manual, bool initial, IntPtr name);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);

    static void Run()
    {
        try
        {
            var fmt = new WAVEFORMATEX { wFormatTag = 1, nChannels = 1, nSamplesPerSec = Rate, nAvgBytesPerSec = Rate * 2, nBlockAlign = 2, wBitsPerSample = 16 };
            IntPtr ev = CreateEventW(IntPtr.Zero, false, false, IntPtr.Zero);
            int r = waveOutOpen(out dev, 0xFFFFFFFF, ref fmt, ev, IntPtr.Zero, 0x50000);   // WAVE_MAPPER, CALLBACK_EVENT
            if (r != 0) { Host.Log($"Mixer: waveOutOpen failed ({r}), no sound"); ready.Set(); return; }
            Host.Log("Mixer: playing");
            live = true; ready.Set();
            var hdr = (WAVEHDR*)Marshal.AllocHGlobal(sizeof(WAVEHDR) * Blocks);
            for (int b = 0; b < Blocks; b++)
            {
                hdr[b] = new WAVEHDR { lpData = Marshal.AllocHGlobal(BlockSamples * 2), dwBufferLength = BlockSamples * 2 };
                waveOutPrepareHeader(dev, hdr + b, sizeof(WAVEHDR));
                Mix((short*)hdr[b].lpData, BlockSamples);
                waveOutWrite(dev, hdr + b, sizeof(WAVEHDR));
            }
            while (true)
            {
                WaitForSingleObject(ev, 100);
                for (int b = 0; b < Blocks; b++)
                    if ((hdr[b].dwFlags & 1) != 0)          // WHDR_DONE: refill and requeue
                    {
                        Mix((short*)hdr[b].lpData, BlockSamples);
                        waveOutWrite(dev, hdr + b, sizeof(WAVEHDR));
                    }
            }
        }
        catch (Exception e) { live = false; ready.Set(); Host.Log("Mixer stopped: " + e.Message); }
    }
}

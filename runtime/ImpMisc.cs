// The smaller libraries: MMSYSTEM, WAVEMIX (in Sound.cs), SHELL, TOOLHELP, CTL3D, COMMDLG.
using System;
using static Recomp.Cpu;

namespace Recomp;

public static unsafe partial class Imp
{
    // ---- MMSYSTEM ----
    public static void MMSYSTEM_2()     // sndPlaySound(lpszSound, flags): sounds in memory go through the mixer (volume)
    {
        var a = new Args(6); uint snd = a.L(), flags = a.W();
        bool ok = true;
        if (Host.NoSound) { }
        else if (snd == 0) { Mixer.StopSnd(); W.sndPlaySoundA(null, flags); }
        else if ((flags & 4) == 0 || !Mixer.PlaySnd(snd, flags)) ok = W.sndPlaySoundA(Ptr(snd), flags);
        a.Ret(ok);
    }
    public static void MMSYSTEM_607() { Ret32(0, (uint)Environment.TickCount); }       // timeGetTime
    public static void MMSYSTEM_604()   // timeGetDevCaps(lpTimeCaps, size)
    {
        var a = new Args(6); ushort* p = (ushort*)Ptr(a.L()); a.W();
        p[0] = 1; p[1] = 65535; a.Ret(0);
    }

    // ---- WAVEMIX: see Sound.cs ----

    // ---- SHELL registry (file associations; ignored) ----
    public static void SHELL_2() { var a = new Args(12); a.L(); a.L(); uint lp = a.L(); if (lp != 0) *(uint*)Ptr(lp) = 1; a.Ret32(0); }
    public static void SHELL_5() { var a = new Args(20); a.L(); a.L(); a.L(); a.L(); a.L(); a.Ret32(0); }

    // ---- TOOLHELP ----
    public static void TOOLHELP_80()    // TimerCount(lpTimerInfo)
    {
        var a = new Args(4); uint* p = (uint*)Ptr(a.L());
        p[1] = (uint)Environment.TickCount; p[2] = (uint)Environment.TickCount;
        a.Ret(1);
    }
    public static void TOOLHELP_54()    // GlobalEntryHandle(lpGlobalEntry, hItem)
    {
        var a = new Args(6); byte* p = Ptr(a.L()); uint h = a.W();
        bool ok = Mem16.Valid(h);
        if (ok) { *(uint*)(p + 4) = (h >> 3) << 16; *(uint*)(p + 8) = Mem16.Size(h); *(ushort*)(p + 12) = (ushort)h; }
        a.Ret(ok);
    }

    // ---- CTL3D ----
    public static void CTL3DV2_12() { Ret(2, 1); }
    public static void CTL3DV2_13() { Ret(2, 1); }
    public static void CTL3DV2_16() { Ret(2, 1); }
    public static void CTL3DV2_6() { Ret(0, 1); }

    // ---- COMMDLG (not implemented: behaves as if the user cancelled) ----
    public static void COMMDLG_1() { Host.Log("GetOpenFileName (not implemented)"); Ret(4, 0); }
    public static void COMMDLG_2() { Host.Log("GetSaveFileName (not implemented)"); Ret(4, 0); }
}

// Player options, passed in by the launcher as environment variables (all optional):
//   ODDBALLZ_VOLUME=0..100           sound volume (the mixer scales every sound)
//   ODDBALLZ_BACKGROUND_SOUND=0      silence the game while none of its windows is active (as the original did)
//   ODDBALLZ_HIDE_LOGO=0             keep the www.oddballz.com logo in the top-right corner of desktop mode
//   ODDBALLZ_START_FULLSCREEN=1      go into desktop ("Fullscreen") mode once the game has started
//   ODDBALLZ_PUSH_ICONS=1           desktop mode: now and then a pet pounces on a desktop icon and runs off with it (World.cs)
//   ODDBALLZ_RIDE_WINDOWS=1         desktop mode: a pet standing on a title bar rides along when the window is dragged
//   ODDBALLZ_REACTIONS=1            desktop mode: pets notice the cursor and windows opening and closing
//   RECOMP_NOSOUND=1                 no sound at all (see Host.NoSound)
using System;
using static Recomp.Cpu;

namespace Recomp;

public static unsafe class Options
{
    static bool Flag(string name, bool def) { var v = Environment.GetEnvironmentVariable(name); return v == null ? def : v.Trim() == "1"; }
    public static readonly int Volume = int.TryParse(Environment.GetEnvironmentVariable("ODDBALLZ_VOLUME"), out int v) ? Math.Clamp(v, 0, 100) : 100;
    public static readonly bool BackgroundSound = Flag("ODDBALLZ_BACKGROUND_SOUND", true);
    public static readonly bool HideLogo = Flag("ODDBALLZ_HIDE_LOGO", true);
    public static readonly bool PushIcons = Flag("ODDBALLZ_PUSH_ICONS", false);
    public static readonly bool RideWindows = Flag("ODDBALLZ_RIDE_WINDOWS", false);
    public static readonly bool Reactions = Flag("ODDBALLZ_REACTIONS", false);
    static bool startFullscreen = Flag("ODDBALLZ_START_FULLSCREEN", false);
    static int firstPoll;

    /// <summary>Called from the game's message loop. Starting in desktop mode posts the same request the console's
    /// Fullscreen button does: the main loop (F55_28DF) reads a request code from the object at DS:811E (+4) and
    /// code 9 is what the Fullscreen button sends (F43_0E3C). Posted a few seconds in, once start-up is over and nothing else is asked.</summary>
    // research: RECOMP_REQTEST="9@4000,10@12000" posts console requests at those times after the first poll
    static readonly System.Collections.Generic.List<(int code, int at)> reqTest = ParseReq(Environment.GetEnvironmentVariable("RECOMP_REQTEST"));
    static System.Collections.Generic.List<(int, int)> ParseReq(string v)
    {
        var l = new System.Collections.Generic.List<(int, int)>();
        if (v != null) foreach (var part in v.Split(',')) { var a = part.Split('@'); if (a.Length == 2) l.Add((int.Parse(a[0]), int.Parse(a[1]))); }
        return l;
    }

    public static void Poll()
    {
        World.Tick();
        if (reqTest.Count > 0 && firstPoll != 0 && Environment.TickCount - firstPoll >= reqTest[0].at)
        {
            uint o = *(uint*)Imp.Ptr(Prog.DataSel << 16 | 0x811E);
            if (o != 0 && *(ushort*)(Imp.Ptr(o) + 4) == 0) { *(ushort*)(Imp.Ptr(o) + 4) = (ushort)reqTest[0].code; Host.Log($"Options: test request {reqTest[0].code}"); reqTest.RemoveAt(0); }
        }
        if (firstPoll == 0) firstPoll = Environment.TickCount | 1;
        uint obj = *(uint*)Imp.Ptr(Prog.DataSel << 16 | 0x811E);
        if (obj == 0 || !Mem16.Valid(obj >> 16)) return;
        ushort* req = (ushort*)(Imp.Ptr(obj) + 4);
        // a second "desktop mode" while already in it (or "playpen" while in the playpen) hides every window
        // for good: drop it
        if (*req == 9 || *req == 10)
        {
            bool desk = DesktopShowing();
            if ((*req == 9 && desk) || (*req == 10 && !desk)) { Host.Log($"Options: dropped a repeated request {*req}"); *req = 0; }
        }
        if (!startFullscreen) return;
        int now = Environment.TickCount;
        if (now - firstPoll < 4000 || now - lastCheck < 500) return;
        lastCheck = now;
        if (DesktopShowing()) { startFullscreen = false; return; }      // the player got there first
        if (!PlaypenShowing()) { playpenSince = 0; return; }
        if (playpenSince == 0) { playpenSince = now; return; }
        if (now - playpenSince < 1500 || *req != 0) return;            // start-up over and nothing else asked
        *req = 9;
        startFullscreen = false;
        Host.Log("Options: asked for desktop mode");
    }
    static int lastCheck, playpenSince;

    static bool DesktopShowing()
    {
        foreach (var h in Desktop.Windows) if (W.IsWindowVisible(h)) return true;
        return false;
    }

    delegate bool EnumProc(IntPtr h, IntPtr l);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool EnumThreadWindows(uint thread, EnumProc f, IntPtr l);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    /// <summary>The windowed playpen is up: a big visible window of the game's that isn't a desktop-mode one.</summary>
    static bool PlaypenShowing()
    {
        bool found = false;
        EnumThreadWindows(GetCurrentThreadId(), (h, _) =>
        {
            if (!Desktop.Windows.Contains(h) && W.IsWindowVisible(h) && W.GetWindowRect(h, out RECT r) && r.r - r.l >= 400 && r.b - r.t >= 300) found = true;
            return !found;
        }, IntPtr.Zero);
        return found;
    }
}

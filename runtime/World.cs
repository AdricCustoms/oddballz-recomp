// Desktop-mode extras: the Oddballz notice the real desktop around them.
//
// Where the pets are: the runtime already keeps the picture of the full-screen desktop windows (Desktop.Pictures),
// so the pets are simply what is drawn there and moving. The picture is looked at in 8x8 cells; a cell is "live" if
// it is drawn (not see-through) and changed in the last couple of seconds, which leaves out the toy box, the help
// bar and toys lying still (Oddballz never stop moving). Touching live cells make one blob per pet.
//
// Playing with icons (Options.PushIcons): now and then (every 45-150 s at most, 35% of fresh touches) a pet that
// runs into a desktop icon pounces on it: the icon hops onto the pet, rides along for 6-16 s and is dropped in the
// nearest free spot. Icons are moved through the desktop's list view (LVM_SETITEMPOSITION);
// their rectangles are read with LVM_GETITEMRECT through a buffer in Explorer's memory.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Recomp;

public static unsafe class World
{
    public struct Blob { public RECT R; public int Cx, Cy, Vx, Vy; public bool PetSized => R.r - R.l >= 64 && R.b - R.t >= 48; }
    public static readonly List<Blob> Blobs = new();

    const int Cell = 8, LiveMs = 2500;
    static int lastTick, lastLog;

    /// <summary>Called from the game's message loop.</summary>
    public static void Tick()
    {
        if (!Options.PushIcons && !Options.Reactions && !Options.RideWindows && !PosProbe.On) return;
        int now = Environment.TickCount;
        if (now - lastTick < 50) return;
        lastTick = now;
        try
        {
            FindBlobs(now);
            PosProbe.Sample(Blobs, now);
            if (Host.Trace && now - lastLog > 1000)
            {
                lastLog = now;
                Host.Log("World: blobs " + string.Join(" ", Blobs.ConvertAll(b => $"[{b.R.l},{b.R.t} {b.R.r - b.R.l}x{b.R.b - b.R.t} v{b.Vx},{b.Vy}]")));
            }
            if (Options.PushIcons) Icons.Push(now);
            if (Options.RideWindows) Rides.Tick(now);
            if (Options.Reactions && !Hand.Holding) Cursor.Tick();
        }
        catch (Exception e) { Host.Log("World: " + e.Message); }
    }

    // ---- finding the pets ----
    static uint[] hash; static int[] changed; static int gw, gh;
    static List<Blob> previous = new();

    static void FindBlobs(int now)
    {
        previous = new List<Blob>(Blobs);
        Blobs.Clear();
        foreach (var (at, pxp, w, h) in Desktop.Pictures())
        {
            uint* px = (uint*)pxp;
            int cw = (w + Cell - 1) / Cell, ch = (h + Cell - 1) / Cell;
            if (hash == null || gw != cw || gh != ch) { gw = cw; gh = ch; hash = new uint[cw * ch]; changed = new int[cw * ch]; }
            var live = new bool[cw * ch]; var drawnAt = new bool[cw * ch];
            for (int cy = 0; cy < ch; cy++)
                for (int cx = 0; cx < cw; cx++)
                {
                    uint hsh = 0; bool drawn = false;
                    for (int sy = 1; sy < Cell; sy += 3)
                    {
                        int y = cy * Cell + sy; if (y >= h) break;
                        for (int sx = 1; sx < Cell; sx += 3)
                        {
                            int x = cx * Cell + sx; if (x >= w) break;
                            uint p = px[(long)y * w + x];
                            if ((p >> 24) != 0) drawn = true;
                            hsh = hsh * 31 + p;
                        }
                    }
                    int i = cy * cw + cx;
                    if (hash[i] != hsh) { hash[i] = hsh; changed[i] = now; }
                    drawnAt[i] = drawn;
                    live[i] = drawn && now - changed[i] < LiveMs;
                }
            // scenery: the help bar (a row drawn most of the way across) and the toy box (a big drawn area);
            // its carton eggs wobble, and a pet sitting on it is left alone
            var scenery = new bool[cw * ch];
            for (int cy = 0; cy < ch; cy++)
            {
                int n = 0; for (int cx = 0; cx < cw; cx++) if (drawnAt[cy * cw + cx]) n++;
                if (n > cw * 6 / 10) for (int cx = 0; cx < cw; cx++) { scenery[cy * cw + cx] = true; drawnAt[cy * cw + cx] = false; }
            }
            foreach (var comp in Components(drawnAt, cw, ch))
                if ((comp.x1 - comp.x0 + 1) * Cell >= 220 && (comp.y1 - comp.y0 + 1) * Cell >= 200)
                    foreach (int i in comp.cells) scenery[i] = true;
            for (int i = 0; i < live.Length; i++) if (scenery[i]) live[i] = false;
            // connected live cells (8-neighbours) -> blobs
            var stack = new Stack<int>();
            for (int start = 0; start < live.Length; start++)
            {
                if (!live[start]) continue;
                int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1, n = 0;
                live[start] = false; stack.Push(start);
                while (stack.Count > 0)
                {
                    int i = stack.Pop(), cx = i % cw, cy = i / cw; n++;
                    x0 = Math.Min(x0, cx); x1 = Math.Max(x1, cx); y0 = Math.Min(y0, cy); y1 = Math.Max(y1, cy);
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = cx + dx, ny = cy + dy;
                            if (nx < 0 || ny < 0 || nx >= cw || ny >= ch) continue;
                            int j = ny * cw + nx;
                            if (live[j]) { live[j] = false; stack.Push(j); }
                        }
                }
                if (n < 4) continue;                                    // specks: sparkles, a blinking light
                int bw = (x1 - x0 + 1) * Cell, bh = (y1 - y0 + 1) * Cell;
                if (bw > 400 || bh > 400) continue;                      // not a pet
                var b = new Blob { R = new RECT { l = at.l + x0 * Cell, t = at.t + y0 * Cell, r = at.l + (x1 + 1) * Cell, b = at.t + (y1 + 1) * Cell } };
                b.Cx = (b.R.l + b.R.r) / 2; b.Cy = (b.R.t + b.R.b) / 2;
                int best = 90 * 90;                                       // motion: the nearest blob of the last look
                foreach (var p in previous)
                {
                    int d = (p.Cx - b.Cx) * (p.Cx - b.Cx) + (p.Cy - b.Cy) * (p.Cy - b.Cy);
                    if (d < best) { best = d; b.Vx = b.Cx - p.Cx; b.Vy = b.Cy - p.Cy; }
                }
                Blobs.Add(b);
            }
        }
    }

    static List<(int x0, int y0, int x1, int y1, List<int> cells)> Components(bool[] on, int cw, int ch)
    {
        var seen = new bool[on.Length]; var res = new List<(int, int, int, int, List<int>)>(); var stack = new Stack<int>();
        for (int start = 0; start < on.Length; start++)
        {
            if (!on[start] || seen[start]) continue;
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1; var cells = new List<int>();
            seen[start] = true; stack.Push(start);
            while (stack.Count > 0)
            {
                int i = stack.Pop(), cx = i % cw, cy = i / cw; cells.Add(i);
                x0 = Math.Min(x0, cx); x1 = Math.Max(x1, cx); y0 = Math.Min(y0, cy); y1 = Math.Max(y1, cy);
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = cx + dx, ny = cy + dy;
                        if (nx < 0 || ny < 0 || nx >= cw || ny >= ch) continue;
                        int j = ny * cw + nx;
                        if (on[j] && !seen[j]) { seen[j] = true; stack.Push(j); }
                    }
            }
            res.Add((x0, y0, x1, y1, cells));
        }
        return res;
    }

    // ---- the cursor: the pets see it all over the desktop, not just over their own pixels ----
    // In desktop mode the see-through parts of the full-screen window let the mouse through to the programs
    // underneath, so the game hears nothing while the cursor is there. Each look, if the cursor moved and is over
    // another program, the game gets a WM_MOUSEMOVE at that point, as if the cursor were over its window.
    public static class Cursor
    {
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        static readonly uint me = (uint)Environment.ProcessId;
        static POINT last;
        /// <summary>True while the cursor is over another program (the game must not change its shape there).</summary>
        public static bool Elsewhere;

        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern int GetWindowTextLengthA(IntPtr h);
        [DllImport("user32.dll")] static extern int GetWindowLongA(IntPtr h, int i);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int v, int size);
        static Dictionary<IntPtr, POINT> windows;           // other programs' main windows -> centre
        static int lastScan, attentionUntil;
        static POINT attention;

        /// <summary>Other programs' ordinary visible windows (titled, not tool windows, not cloaked), by centre.</summary>
        static Dictionary<IntPtr, POINT> Scan()
        {
            var d = new Dictionary<IntPtr, POINT>();
            EnumWindows((h, _) =>
            {
                if (!W.IsWindowVisible(h) || IsIconic(h) || GetWindowTextLengthA(h) == 0) return true;
                if ((GetWindowLongA(h, -20) & 0x80) != 0) return true;                         // WS_EX_TOOLWINDOW
                if (DwmGetWindowAttribute(h, 14 /* DWMWA_CLOAKED */, out int cloaked, 4) == 0 && cloaked != 0) return true;
                GetWindowThreadProcessId(h, out uint pid);
                if (pid == me || !W.GetWindowRect(h, out RECT r) || r.r - r.l < 150 || r.b - r.t < 100) return true;
                d[h] = new POINT { x = (r.l + r.r) / 2, y = r.t + Math.Min(60, (r.b - r.t) / 2) };
                return true;
            }, IntPtr.Zero);
            return d;
        }

        public static void Tick()
        {
            if (!W.GetCursorPos(out POINT p)) return;
            GetWindowThreadProcessId(GetAncestor(WindowFromPoint(p), 2), out uint pid);
            Elsewhere = pid != me;
            int now = Environment.TickCount;
            // a window opening or closing catches their eye for a moment
            if (now - lastScan > 400)
            {
                lastScan = now;
                var cur = Scan();
                if (windows != null)
                {
                    foreach (var kv in cur) if (!windows.ContainsKey(kv.Key)) { attention = kv.Value; attentionUntil = now + 2000; Host.Log("World: a window opened"); }
                    foreach (var kv in windows) if (!cur.ContainsKey(kv.Key)) { attention = kv.Value; attentionUntil = now + 2000; Host.Log("World: a window closed"); }
                }
                windows = cur;
            }
            if (!Elsewhere) { attentionUntil = 0; return; }                 // the player's hand is on a pet: that wins
            bool moved = p.x != last.x || p.y != last.y;
            if (moved) { last = p; attentionUntil = 0; }                      // and so does the player moving the mouse
            if (now < attentionUntil) Point(attention);
            else if (moved) Point(p);
        }

        /// <summary>Tells the game the cursor is at screen point p (over whichever desktop window covers it).</summary>
        static void Point(POINT p)
        {
            foreach (var h in Desktop.Windows)
            {
                if (!W.IsWindowVisible(h) || !W.GetWindowRect(h, out RECT r) || p.x < r.l || p.x >= r.r || p.y < r.t || p.y >= r.b) continue;
                var c = p; W.ScreenToClient(h, ref c);
                W.PostMessageA(h, 0x200 /* WM_MOUSEMOVE */, IntPtr.Zero, (IntPtr)((c.y << 16) | (c.x & 0xFFFF)));
                return;
            }
        }
    }

    // ---- the runtime's own hand: picks a pet up the way the player does (right button), for riding on windows ----
    public static class Hand
    {
        public static bool Holding;
        public static void Post(uint msg, int keys, int x, int y)
        {
            foreach (var h in Desktop.Windows)
            {
                if (!W.IsWindowVisible(h) || !W.GetWindowRect(h, out RECT r) || x < r.l || x >= r.r || y < r.t || y >= r.b) continue;
                var c = new POINT { x = x, y = y }; W.ScreenToClient(h, ref c);
                W.PostMessageA(h, msg, (IntPtr)keys, (IntPtr)((c.y << 16) | (c.x & 0xFFFF)));
                return;
            }
        }
        public static void Down(int x, int y) { Holding = true; Post(0x204 /* WM_RBUTTONDOWN */, 2, x, y); }
        public static void Move(int x, int y) => Post(0x200, 2, x, y);
        public static void Up(int x, int y) { Post(0x205 /* WM_RBUTTONUP */, 0, x, y); Holding = false; }
    }

    // ---- riding on windows ----
    // A pet standing on a window's title bar when the player starts dragging that window is picked up by the
    // runtime's hand at that spot and carried along with the window; when the window stops it is set down (a few
    // still moves first, so the game doesn't throw it). A window closing under a pet makes it hop.
    static class Rides
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        static IntPtr fg; static RECT fgRect;
        static readonly List<(IntPtr h, RECT r, POINT grab)> standing = new();
        static IntPtr riding; static POINT offset, at; static int stillSince, settle;
        static (POINT p, int step) hop = (default, -1);

        public static void Tick(int now)
        {
            if (hop.step >= 0) { Hop(); return; }
            IntPtr h = GetForegroundWindow();
            RECT r = default;
            bool have = h != IntPtr.Zero && W.GetWindowRect(h, out r);
            if (riding != IntPtr.Zero)
            {
                if (settle > 0) { Hand.Move(at.x, at.y); if (--settle == 0) { Hand.Up(at.x, at.y); riding = IntPtr.Zero; Host.Log("World: pet set down"); } return; }
                if (!have || h != riding) { settle = 3; return; }
                var p = new POINT { x = r.l + offset.x, y = r.t + offset.y };
                if (p.x != at.x || p.y != at.y) { at = p; stillSince = now; Hand.Move(p.x, p.y); }
                bool buttonDown = GetAsyncKeyState(1) < 0;
                if (!buttonDown || now - stillSince > 600) settle = 3;
                return;
            }
            // the window under the player's drag moved: was a pet standing on its title bar just before?
            if (have && h == fg && (r.l != fgRect.l || r.t != fgRect.t) && r.r - r.l == fgRect.r - fgRect.l && GetAsyncKeyState(1) < 0)
                foreach (var st in standing)
                    if (st.h == h)
                    {
                        riding = h; at = st.grab; offset = new POINT { x = st.grab.x - fgRect.l, y = st.grab.y - fgRect.t };
                        stillSince = now; settle = 0;
                        Hand.Down(at.x, at.y);
                        Host.Log("World: a pet is riding a window");
                        break;
                    }
            // a window that closed under a pet: it hops
            foreach (var st in standing)
                if (!IsWindow(st.h) || !W.IsWindowVisible(st.h)) { hop = (st.grab, 0); Host.Log("World: window closed under a pet"); break; }
            fg = have ? h : IntPtr.Zero; if (have) fgRect = r;
            // who stands on a title bar now (body centred around the bar)
            standing.Clear();
            if (riding == IntPtr.Zero)
                foreach (var b in World.Blobs)
                {
                    if (!b.PetSized) continue;
                    foreach (var (wh, wr) in Windows())
                        if (b.Cx > wr.l && b.Cx < wr.r && b.Cy > wr.t - 45 && b.Cy < wr.t + 35 && OpaqueNear(b.Cx, b.Cy) is POINT g)
                        { standing.Add((wh, wr, g)); break; }
                }
        }

        static void Hop()
        {
            var p = hop.p; int k = hop.step++;
            if (k == 0) Hand.Down(p.x, p.y);
            else if (k <= 3) Hand.Move(p.x, p.y - k * 18);
            else { Hand.Up(p.x, p.y - 54); hop = (default, -1); }
        }

        /// <summary>The top window first: the foreground one, then the rest of the visible ones.</summary>
        static List<(IntPtr, RECT)> Windows()
        {
            var list = new List<(IntPtr, RECT)>();
            if (fg != IntPtr.Zero) list.Add((fg, fgRect));
            return list;
        }
    }

    /// <summary>A drawn (not see-through) pixel of the desktop picture near (x, y), so a press lands on the pet.</summary>
    static POINT? OpaqueNear(int x, int y)
    {
        foreach (var (at, pxp, w, h) in Desktop.Pictures())
        {
            uint* px = (uint*)pxp;
            for (int rad = 0; rad <= 24; rad += 4)
                for (int dy = -rad; dy <= rad; dy += 4)
                    for (int dx = -rad; dx <= rad; dx += 4)
                    {
                        int sx = x + dx - at.l, sy = y + dy - at.t;
                        if (sx < 0 || sy < 0 || sx >= w || sy >= h) continue;
                        if ((px[(long)sy * w + sx] >> 24) != 0) return new POINT { x = x + dx, y = y + dy };
                    }
        }
        return null;
    }

    // ---- desktop icons ----
    static class Icons
    {
        [DllImport("user32.dll")] static extern IntPtr FindWindowA(string cls, string title);
        [DllImport("user32.dll")] static extern IntPtr FindWindowExA(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeoutA(IntPtr h, uint m, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr result);
        [DllImport("user32.dll")] static extern int MapWindowPoints(IntPtr from, IntPtr to, POINT* pts, uint n);
        [DllImport("user32.dll")] static extern int GetWindowLongA(IntPtr h, int i);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromRect(ref RECT r, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfoA(IntPtr mon, ref MONITORINFO mi);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] static extern IntPtr VirtualAllocEx(IntPtr p, IntPtr at, UIntPtr size, uint type, uint protect);
        [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr p, IntPtr at, void* buf, UIntPtr n, out UIntPtr done);
        [DllImport("kernel32.dll")] static extern bool WriteProcessMemory(IntPtr p, IntPtr at, void* buf, UIntPtr n, out UIntPtr done);
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public uint cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

        const uint LVM_GETITEMCOUNT = 0x1004, LVM_GETITEMRECT = 0x100E, LVM_SETITEMPOSITION = 0x100F, LVM_GETITEMPOSITION = 0x1010,
                   LVM_GETITEMSPACING = 0x1033, LVM_GETEXTENDEDLISTVIEWSTYLE = 0x1037;

        static IntPtr lv, proc, buf;
        static int lastRead, lastFind;
        static bool snap, autoArrange;
        static int cellW = 75, cellH = 75;
        sealed class Icon { public int Index; public RECT R; public POINT Pos; public int Moved; }
        static readonly List<Icon> icons = new();

        static IntPtr Send(uint m, IntPtr w, IntPtr l) { SendMessageTimeoutA(lv, m, w, l, 2 /* ABORTIFHUNG */, 200, out IntPtr r); return r; }

        /// <summary>The desktop's icon list: under Progman, or under a WorkerW when a wallpaper slideshow has moved it.</summary>
        static IntPtr FindListView()
        {
            IntPtr view = FindWindowExA(FindWindowA("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
            for (IntPtr w = IntPtr.Zero; view == IntPtr.Zero && (w = FindWindowExA(IntPtr.Zero, w, "WorkerW", null)) != IntPtr.Zero;)
                view = FindWindowExA(w, IntPtr.Zero, "SHELLDLL_DefView", null);
            return view == IntPtr.Zero ? IntPtr.Zero : FindWindowExA(view, IntPtr.Zero, "SysListView32", null);
        }

        static bool Connect(int now)
        {
            if (lv != IntPtr.Zero && W.IsWindow(lv)) return true;
            if (now - lastFind < 3000) return false;
            lastFind = now;
            lv = FindListView();
            if (lv == IntPtr.Zero) return false;
            GetWindowThreadProcessId(lv, out uint pid);
            proc = OpenProcess(0x0008 | 0x0010 | 0x0020 /* VM_OPERATION, VM_READ, VM_WRITE */, false, pid);
            buf = proc == IntPtr.Zero ? IntPtr.Zero : VirtualAllocEx(proc, IntPtr.Zero, (UIntPtr)64, 0x3000, 0x04);
            if (buf == IntPtr.Zero) { Host.Log("World: can't reach the desktop icons"); lv = IntPtr.Zero; return false; }
            autoArrange = (GetWindowLongA(lv, -16) & 0x100) != 0;                             // LVS_AUTOARRANGE
            snap = ((long)Send(LVM_GETEXTENDEDLISTVIEWSTYLE, IntPtr.Zero, IntPtr.Zero) & 0x80000) != 0;   // LVS_EX_SNAPTOGRID
            long sp = (long)Send(LVM_GETITEMSPACING, IntPtr.Zero, IntPtr.Zero);
            if ((sp & 0xFFFF) > 0) { cellW = (int)(sp & 0xFFFF); cellH = (int)((sp >> 16) & 0xFFFF); }
            Host.Log($"World: desktop icons found (auto arrange {autoArrange}, align to grid {snap}, grid {cellW}x{cellH})");
            lastRead = 0;
            return true;
        }

        static void ReadIcons()
        {
            icons.Clear();
            int n = (int)Send(LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero);
            POINT org = new(); MapWindowPoints(lv, IntPtr.Zero, &org, 1);
            for (int i = 0; i < n && i < 500; i++)
            {
                RECT r = new() { l = 0 /* LVIR_BOUNDS */ }; POINT p;
                WriteProcessMemory(proc, buf, &r, (UIntPtr)16, out _);
                if (Send(LVM_GETITEMRECT, (IntPtr)i, buf) == IntPtr.Zero) continue;
                ReadProcessMemory(proc, buf, &r, (UIntPtr)16, out _);
                if (Send(LVM_GETITEMPOSITION, (IntPtr)i, buf) == IntPtr.Zero) continue;
                ReadProcessMemory(proc, buf, &p, (UIntPtr)8, out _);
                r.l += org.x; r.r += org.x; r.t += org.y; r.b += org.y;
                icons.Add(new Icon { Index = i, R = r, Pos = p });
            }
        }

        // ---- the game: now and then a pet that runs into an icon pounces on it, carries it off and drops it ----
        static readonly Random rnd = new();
        static readonly bool test = Environment.GetEnvironmentVariable("ODDBALLZ_POUNCE_TEST") == "1";
        static int nextPounce = Environment.TickCount + (test ? 3000 : 20000);
        static Icon carried; static int carriedIndex = -1;
        static int phase;                   // 0 none, 1 pounce (hop onto the pet), 2 carrying
        static int phaseStart, carryUntil, lastSeen, stillSince;
        static int carrierX, carrierY;      // where the carrying pet was last seen
        static POINT hopFrom;
        static HashSet<int> touching = new(), touchingNow = new();

        public static void Push(int now)
        {
            if (!Connect(now) || autoArrange) return;
            if (phase == 0 && now - lastRead > 700) { ReadIcons(); lastRead = now; }
            if (phase == 0) { LookForPounce(now); return; }

            // follow the pet that has it: the blob nearest to where it was
            int best = 160 * 160; World.Blob? carrier = null;
            foreach (var b in World.Blobs)
            {
                if (!b.PetSized) continue;
                int d = (b.Cx - carrierX) * (b.Cx - carrierX) + (b.Cy - carrierY) * (b.Cy - carrierY);
                if (d < best) { best = d; carrier = b; }
            }
            if (carrier is World.Blob c)
            {
                carrierX = c.Cx; carrierY = c.Cy; lastSeen = now;
                if (Math.Abs(c.Vx) + Math.Abs(c.Vy) > 6) stillSince = now;
            }
            else if (now - lastSeen > 1200) { Drop(now); return; }          // put away, or gone into the toy box
            // where the icon rides: low on the pet, a little ahead of it
            int w = carried.R.r - carried.R.l, h = carried.R.b - carried.R.t;
            int tx = carrierX - w / 2, ty = carrierY - h / 3;
            if (phase == 1)
            {
                double t = Math.Min(1, (now - phaseStart) / 350.0);
                int x = (int)(hopFrom.x + (tx - hopFrom.x) * t), y = (int)(hopFrom.y + (ty - hopFrom.y) * t - Math.Sin(t * Math.PI) * 40);
                MoveTo(carried, x, y);
                if (t >= 1) { phase = 2; phaseStart = now; stillSince = now; carryUntil = now + (test ? 6000 : rnd.Next(6000, 16000)); }
                return;
            }
            MoveTo(carried, tx, ty);
            if (now > carryUntil || now - stillSince > 4000) Drop(now);          // done playing, or lost interest
        }

        static void LookForPounce(int now)
        {
            touchingNow.Clear();
            foreach (var b in World.Blobs)
                foreach (var ic in icons)
                {
                    if (!b.PetSized) continue;                          // not an egg being carried, not a buzzing bug
                    RECT p = new() { l = b.R.l + 6, t = b.R.t + 6, r = b.R.r - 6, b = b.R.b - 6 };
                    RECT q = new() { l = ic.R.l + 12, t = ic.R.t + 4, r = ic.R.r - 12, b = Math.Min(ic.R.b, ic.R.t + 48) };
                    if (p.r <= q.l || q.r <= p.l || p.b <= q.t || q.b <= p.t) continue;
                    touchingNow.Add(ic.Index);
                    // a fresh touch, when the pets haven't played for a while, and only sometimes
                    if (touching.Contains(ic.Index) || now < nextPounce || (!test && rnd.Next(100) >= 35)) continue;
                    carried = ic; carriedIndex = ic.Index; phase = 1; phaseStart = now; lastSeen = now;
                    hopFrom = new POINT { x = ic.R.l, y = ic.R.t }; carrierX = b.Cx; carrierY = b.Cy;
                    if (snap) Send(0x1036 /* LVM_SETEXTENDEDLISTVIEWSTYLE */, (IntPtr)0x80000, IntPtr.Zero);   // glide, not hop
                    Host.Log($"World: a pet pounced on icon {ic.Index}");
                    touching.Clear(); return;
                }
            (touching, touchingNow) = (touchingNow, touching);
        }

        static void Drop(int now)
        {
            if (carried != null && snap)
            {
                // into the nearest free grid cell
                int gx0 = gridX, gy0 = gridY;
                int bestD = int.MaxValue, mx = 0, my = 0;
                int cx = (int)Math.Round((double)(carried.Pos.x - gx0) / cellW), cy = (int)Math.Round((double)(carried.Pos.y - gy0) / cellH);
                for (int r = 0; r <= 6 && bestD == int.MaxValue; r++)
                    for (int dy = -r; dy <= r; dy++)
                        for (int dx = -r; dx <= r; dx++)
                        {
                            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                            int px = gx0 + (cx + dx) * cellW, py = gy0 + (cy + dy) * cellH;
                            int ddx = px - carried.Pos.x, ddy = py - carried.Pos.y;
                            if (!Free(carried, ddx, ddy)) continue;
                            int d = ddx * ddx + ddy * ddy;
                            if (d < bestD) { bestD = d; mx = ddx; my = ddy; }
                        }
                if (bestD != int.MaxValue) Move(carried, mx, my);
                Send(0x1036, (IntPtr)0x80000, (IntPtr)0x80000);                      // align to grid again
            }
            Host.Log("World: icon dropped");
            carried = null; carriedIndex = -1; phase = 0; lastRead = 0;
            nextPounce = now + (test ? 3000 : rnd.Next(45000, 150000));
        }

        static int Mod(int a, int m) => ((a % m) + m) % m;
        static int gridX => icons.Count > 0 ? Mod(icons[0].Pos.x, cellW) : 0;
        static int gridY => icons.Count > 0 ? Mod(icons[0].Pos.y, cellH) : 0;

        /// <summary>Moves an icon so its rectangle's top-left lands at (x, y) on screen.</summary>
        static void MoveTo(Icon ic, int x, int y)
        {
            int mx = x - ic.R.l, my = y - ic.R.t;
            mx = Math.Max(mx, -ic.Pos.x); my = Math.Max(my, -ic.Pos.y);       // positions are sent as unsigned 16-bit pairs
            if (mx == 0 && my == 0) return;
            ic.Pos.x += mx; ic.Pos.y += my;
            ic.R.l += mx; ic.R.r += mx; ic.R.t += my; ic.R.b += my;
            Send(LVM_SETITEMPOSITION, (IntPtr)ic.Index, (IntPtr)((ic.Pos.y << 16) | (ic.Pos.x & 0xFFFF)));
        }

        /// <summary>Whether the icon's cell moved by (mx, my) is on its screen and has no other icon in it.</summary>
        static bool Free(Icon ic, int mx, int my)
        {
            int cx = (ic.R.l + ic.R.r) / 2 + mx, cy = (ic.R.t + ic.R.b) / 2 + my;
            var mi = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
            if (GetMonitorInfoA(MonitorFromRect(ref ic.R, 2), ref mi))
            {
                var wa = mi.rcWork;
                if (ic.R.l + mx < wa.l || ic.R.r + mx > wa.r || ic.R.t + my < wa.t || ic.R.b + my > wa.b) return false;
            }
            foreach (var o in icons)
            {
                if (o == ic) continue;
                int ox = (o.R.l + o.R.r) / 2, oy = (o.R.t + o.R.b) / 2;
                if (Math.Abs(ox - cx) < cellW * 3 / 4 && Math.Abs(oy - cy) < cellH * 3 / 4) return false;
            }
            return true;
        }

        static void Move(Icon ic, int mx, int my)
        {
            // stay on the icon's own screen, above the taskbar
            var mi = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
            if (GetMonitorInfoA(MonitorFromRect(ref ic.R, 2), ref mi))
            {
                var wa = mi.rcWork;
                if (ic.R.l + mx < wa.l) mx = wa.l - ic.R.l;
                if (ic.R.r + mx > wa.r) mx = wa.r - ic.R.r;
                if (ic.R.t + my < wa.t) my = wa.t - ic.R.t;
                if (ic.R.b + my > wa.b) my = wa.b - ic.R.b;
            }
            if (mx == 0 && my == 0) return;
            ic.Pos.x += mx; ic.Pos.y += my;
            ic.R.l += mx; ic.R.r += mx; ic.R.t += my; ic.R.b += my;
            Send(LVM_SETITEMPOSITION, (IntPtr)ic.Index, (IntPtr)((ic.Pos.y << 16) | (ic.Pos.x & 0xFFFF)));
        }
    }
}

// Dialog boxes: converts Windows 3.1 dialog templates to the modern format and bridges dialog procedures.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using static Recomp.Cpu;

namespace Recomp;

public static unsafe partial class Imp
{
    const string U32 = "user32.dll";
    [DllImport(U32)] static extern IntPtr DialogBoxIndirectParamA(IntPtr inst, byte[] tmpl, IntPtr parent, IntPtr proc, IntPtr param);
    [DllImport(U32)] static extern IntPtr CreateDialogIndirectParamA(IntPtr inst, byte[] tmpl, IntPtr parent, IntPtr proc, IntPtr param);
    [DllImport(U32)] static extern bool EndDialog(IntPtr h, IntPtr result);
    [DllImport(U32)] static extern bool SetDlgItemTextA(IntPtr h, int id, byte* s);
    [DllImport(U32)] static extern uint GetDlgItemTextA(IntPtr h, int id, byte* s, int max);
    [DllImport(U32)] static extern bool SetDlgItemInt(IntPtr h, int id, uint v, bool signed);
    [DllImport(U32)] static extern uint GetDlgItemInt(IntPtr h, int id, out bool ok, bool signed);
    [DllImport(U32)] static extern bool CheckDlgButton(IntPtr h, int id, uint check);
    [DllImport(U32)] static extern bool CheckRadioButton(IntPtr h, int first, int last, int check);
    [DllImport(U32)] static extern uint IsDlgButtonChecked(IntPtr h, int id);
    [DllImport(U32)] static extern bool IsDialogMessageA(IntPtr h, ref MSG m);

    static readonly Dictionary<IntPtr, uint> dlgProcs = new();
    static uint pendingDlgProc;
    static readonly WndProcD hostDlgProc = HostDlgProc;
    static readonly IntPtr hostDlgProcPtr = Marshal.GetFunctionPointerForDelegate(hostDlgProc);

    static IntPtr HostDlgProc(IntPtr h, uint m, IntPtr w, IntPtr l)
    {
        if (Host.Pending != null) return IntPtr.Zero;
        try
        {
            if (!dlgProcs.TryGetValue(h, out uint proc))
            {
                if (pendingDlgProc == 0) return IntPtr.Zero;
                proc = pendingDlgProc; pendingDlgProc = 0; dlgProcs[h] = proc;
            }
            if (!Msg.To16(h, m, w, l, out uint m16, out uint w16, out uint l16)) return IntPtr.Zero;
            uint r = Call.Far(proc, (H.To16(h), false), (m16, false), (w16, false), (l16, true));
            if (m == 0x82) { dlgProcs.Remove(h); H.FreePtr(h); }
            if (m16 == 0x19) return H.From(r & 0xFFFF);
            return (IntPtr)((r & 0xFFFF) != 0 ? 1 : 0);
        }
        catch (Exception e)
        {
            Host.Pending = e;
            EndDialog(h, (IntPtr)(-1));
            return IntPtr.Zero;
        }
    }

    /// <summary>Windows 3.1 DLGTEMPLATE -> Win32 DLGTEMPLATE.</summary>
    static byte[] ConvertTemplate(byte[] d, int p)
    {
        var o = new MemoryStream(); var w = new BinaryWriter(o);
        string Sz() { int s = p; while (d[p] != 0) p++; string r = Encoding.Latin1.GetString(d, s, p - s); p++; return r; }
        void WSz(string s) { foreach (char c in s) w.Write((ushort)c); w.Write((ushort)0); }
        void Align() { while (o.Length % 4 != 0) w.Write((byte)0); }
        uint style = BitConverter.ToUInt32(d, p); p += 4;
        int count = d[p++];
        short x = BitConverter.ToInt16(d, p), y = BitConverter.ToInt16(d, p + 2), cx_ = BitConverter.ToInt16(d, p + 4), cy = BitConverter.ToInt16(d, p + 6); p += 8;
        w.Write(style); w.Write(0u); w.Write((ushort)count); w.Write(x); w.Write(y); w.Write(cx_); w.Write(cy);
        if (d[p] == 0xFF) { w.Write((ushort)0xFFFF); w.Write(BitConverter.ToUInt16(d, p + 1)); p += 3; } else { Sz(); w.Write((ushort)0); }   // menus are not carried over
        WSz(Sz());      // class
        WSz(Sz());      // caption
        if ((style & 0x40) != 0) { w.Write(BitConverter.ToUInt16(d, p)); p += 2; WSz(Sz()); }       // DS_SETFONT
        for (int i = 0; i < count; i++)
        {
            Align();
            short ix = BitConverter.ToInt16(d, p), iy = BitConverter.ToInt16(d, p + 2), icx = BitConverter.ToInt16(d, p + 4), icy = BitConverter.ToInt16(d, p + 6);
            ushort id = BitConverter.ToUInt16(d, p + 8); uint istyle = BitConverter.ToUInt32(d, p + 10); p += 14;
            w.Write(istyle); w.Write(0u); w.Write(ix); w.Write(iy); w.Write(icx); w.Write(icy); w.Write(id);
            if ((d[p] & 0x80) != 0) { w.Write((ushort)0xFFFF); w.Write((ushort)d[p]); p++; } else WSz(Sz());
            if (d[p] == 0xFF) { w.Write((ushort)0xFFFF); w.Write(BitConverter.ToUInt16(d, p + 1)); p += 3; } else WSz(Sz());
            int extra = d[p++]; p += extra;
            w.Write((ushort)0);
        }
        Align();
        return o.ToArray();
    }

    static void Dialog(bool modal, bool hasParam)
    {
        var a = new Args(hasParam ? 16u : 12u); uint hi = a.W(), name = a.L(); IntPtr parent = a.Hnd(); uint proc = a.L(); uint param = hasParam ? a.L() : 0;
        var mod = NeModule.Get(hi) ?? Host.MainModule;
        var r = mod.Find((ushort)5, ResId(name));
        Host.Log($"{(modal ? "DialogBox" : "CreateDialog")}({mod.Name}, {ResId(name)}, proc {proc:X8}){(r == null ? " template not found" : "")}");
        if (r == null) { if (modal) a.Ret(0xFFFF); else a.Ret(0); return; }
        byte[] tmpl = ConvertTemplate(mod.Data, r.Offset);
        pendingDlgProc = proc;
        if (modal)
        {
            long res = Host.NoDialogs ? 1 : (long)DialogBoxIndirectParamA(hInstReal, tmpl, parent, hostDlgProcPtr, (IntPtr)param);
            pendingDlgProc = 0;
            Host.Log($"  dialog ended with {res}");
            a.Ret((uint)res & 0xFFFF);
        }
        else
        {
            IntPtr h = Host.NoDialogs ? IntPtr.Zero : CreateDialogIndirectParamA(hInstReal, tmpl, parent, hostDlgProcPtr, (IntPtr)param);
            pendingDlgProc = 0;
            a.RetH(h);
        }
    }
    public static void USER_87() => Dialog(true, false);
    public static void USER_239() => Dialog(true, true);
    public static void USER_89() => Dialog(false, false);
    public static void USER_241() => Dialog(false, true);
    public static void USER_88() { var a = new Args(4); IntPtr h = a.Hnd(); int res = a.I(); a.Ret(EndDialog(h, (IntPtr)res)); }
    public static void USER_90() { var a = new Args(6); IntPtr h = a.Hnd(); MSG m = Msg.Read16(a.L()); a.Ret(h != IntPtr.Zero && IsDialogMessageA(h, ref m)); }
    public static void USER_92() { var a = new Args(8); IntPtr h = a.Hnd(); int id = a.I(); uint s = a.L(); SetDlgItemTextA(h, id, s == 0 ? null : Ptr(s)); a.Ret(); }
    public static void USER_93() { var a = new Args(10); IntPtr h = a.Hnd(); int id = a.I(); uint s = a.L(); int max = a.I(); a.Ret(GetDlgItemTextA(h, id, Ptr(s), max)); }
    public static void USER_94() { var a = new Args(8); IntPtr h = a.Hnd(); int id = a.I(); uint v = a.W(); bool sg = a.W() != 0; SetDlgItemInt(h, id, sg ? (uint)(short)v : v, sg); a.Ret(); }
    public static void USER_95()
    {
        var a = new Args(10); IntPtr h = a.Hnd(); int id = a.I(); uint lp = a.L(); bool sg = a.W() != 0;
        uint v = GetDlgItemInt(h, id, out bool ok, sg);
        if (lp != 0) *(ushort*)Ptr(lp) = (ushort)(ok ? 1 : 0);
        a.Ret(v & 0xFFFF);
    }
    public static void USER_96() { var a = new Args(8); IntPtr h = a.Hnd(); int f = a.I(), l = a.I(), c = a.I(); CheckRadioButton(h, f, l, c); a.Ret(); }
    public static void USER_97() { var a = new Args(6); IntPtr h = a.Hnd(); int id = a.I(); uint c = a.W(); CheckDlgButton(h, id, c); a.Ret(); }
    public static void USER_98() { var a = new Args(4); IntPtr h = a.Hnd(); int id = a.I(); a.Ret(IsDlgButtonChecked(h, id)); }
    public static void USER_101()       // SendDlgItemMessage
    {
        var a = new Args(12); IntPtr h = a.Hnd(); int id = a.I(); uint m16 = a.W(), w16 = a.W(), l16 = a.L();
        IntPtr ctl = W.GetDlgItem(h, id);
        a.Ret32(SendToControl(ctl, m16, w16, l16));
    }

    /// <summary>Windows 3.1 numbered control messages from WM_USER; modern Windows gives each class its own range.</summary>
    public static uint SendToControl(IntPtr ctl, uint m16, uint w16, uint l16)
    {
        uint m; IntPtr w, l;
        string cls = ctl == IntPtr.Zero ? "" : Msg.ClassName(ctl).ToUpperInvariant();
        if (m16 >= 0x400 && m16 < 0x440 && (cls == "BUTTON" || cls == "EDIT" || cls == "LISTBOX" || cls == "COMBOBOX" || cls == "STATIC"))
        {
            uint n = m16 - 0x400;
            m = cls == "BUTTON" ? 0xF0 + n : cls == "EDIT" ? 0xB0 + n : cls == "LISTBOX" ? 0x17F + n : cls == "COMBOBOX" ? 0x140 + n : 0x170 + n;
            w = (IntPtr)w16;
            l = (l16 >> 16) != 0 && Mem16.Valid(l16 >> 16) ? (IntPtr)Ptr(l16) : (IntPtr)(int)l16;
        }
        else Msg.To32(m16, w16, l16, out m, out w, out l);
        return (uint)(long)W.SendMessageA(ctl, m, w, l);
    }
}

# Saves or restores the desktop icon positions (for testing World.cs icon pushing without losing the layout).
#   icons.ps1 save <file>      icons.ps1 restore <file>      icons.ps1 list
param([string]$Action = "list", [string]$File = "icons.txt")
Add-Type @"
using System; using System.Text; using System.Runtime.InteropServices; using System.Collections.Generic;
public static class DeskIcons {
  [DllImport("user32.dll")] static extern IntPtr FindWindowA(string c, string t);
  [DllImport("user32.dll")] static extern IntPtr FindWindowExA(IntPtr p, IntPtr a, string c, string t);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] static extern IntPtr SendMessageA(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint a, bool i, uint pid);
  [DllImport("kernel32.dll")] static extern IntPtr VirtualAllocEx(IntPtr p, IntPtr a, UIntPtr s, uint t, uint pr);
  [DllImport("kernel32.dll")] static extern bool VirtualFreeEx(IntPtr p, IntPtr a, UIntPtr s, uint t);
  [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr p, IntPtr a, byte[] b, UIntPtr n, out UIntPtr d);
  [DllImport("kernel32.dll")] static extern bool WriteProcessMemory(IntPtr p, IntPtr a, byte[] b, UIntPtr n, out UIntPtr d);
  static IntPtr Lv() {
    IntPtr v = FindWindowExA(FindWindowA("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
    for (IntPtr w = IntPtr.Zero; v == IntPtr.Zero && (w = FindWindowExA(IntPtr.Zero, w, "WorkerW", null)) != IntPtr.Zero;) v = FindWindowExA(w, IntPtr.Zero, "SHELLDLL_DefView", null);
    return FindWindowExA(v, IntPtr.Zero, "SysListView32", null);
  }
  // "name<TAB>x<TAB>y" per icon
  public static List<string> Get() {
    var res = new List<string>(); IntPtr lv = Lv(); uint pid; GetWindowThreadProcessId(lv, out pid);
    IntPtr p = OpenProcess(0x38, false, pid); IntPtr buf = VirtualAllocEx(p, IntPtr.Zero, (UIntPtr)4096, 0x3000, 4);
    int n = (int)SendMessageA(lv, 0x1004, IntPtr.Zero, IntPtr.Zero); UIntPtr d;
    for (int i = 0; i < n; i++) {
      byte[] pt = new byte[8]; SendMessageA(lv, 0x1010, (IntPtr)i, buf); ReadProcessMemory(p, buf, pt, (UIntPtr)8, out d);
      // LVITEMW (64-bit): mask 0, iItem 4, iSubItem 8, ... pszText 24, cchTextMax 32
      byte[] item = new byte[88]; IntPtr text = buf + 512;
      BitConverter.GetBytes(i).CopyTo(item, 4); BitConverter.GetBytes((long)text).CopyTo(item, 24); BitConverter.GetBytes(256).CopyTo(item, 32);
      WriteProcessMemory(p, buf + 128, item, (UIntPtr)88, out d);
      SendMessageA(lv, 0x1073 /* LVM_GETITEMTEXTW */, (IntPtr)i, buf + 128);
      byte[] t = new byte[512]; ReadProcessMemory(p, text, t, (UIntPtr)512, out d);
      string name = Encoding.Unicode.GetString(t); int z = name.IndexOf('\0'); if (z >= 0) name = name.Substring(0, z);
      res.Add(name + "\t" + BitConverter.ToInt32(pt, 0) + "\t" + BitConverter.ToInt32(pt, 4));
    }
    VirtualFreeEx(p, buf, UIntPtr.Zero, 0x8000);
    return res;
  }
  public static int Set(string[] lines) {
    var now = Get(); IntPtr lv = Lv(); int moved = 0;
    var want = new Dictionary<string, int[]>();
    foreach (var l in lines) { var a = l.Split('\t'); if (a.Length == 3) want[a[0]] = new[] { int.Parse(a[1]), int.Parse(a[2]) }; }
    for (int i = 0; i < now.Count; i++) {
      var a = now[i].Split('\t'); int[] w;
      if (want.TryGetValue(a[0], out w) && (w[0] != int.Parse(a[1]) || w[1] != int.Parse(a[2]))) {
        SendMessageA(lv, 0x100F, (IntPtr)i, (IntPtr)((w[1] << 16) | (w[0] & 0xFFFF))); moved++;
      }
    }
    return moved;
  }
}
"@
switch ($Action) {
  "save" { [DeskIcons]::Get() | Set-Content -Encoding UTF8 $File; "saved $((Get-Content $File).Count) icons" }
  "restore" { "moved back $([DeskIcons]::Set((Get-Content -Encoding UTF8 $File)))" }
  default { [DeskIcons]::Get() }
}

// The original NE files as resource containers (the game, its resource-only DLLs).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Recomp;

public sealed class Res
{
    public NeModule Module; public object Type, Name;   // ushort id or string
    public int Offset, Length;
    public uint Handle;      // global memory handle once loaded
}

public sealed class NeModule
{
    public string Path, Name; public uint Handle;
    public byte[] Data;
    public readonly List<Res> Resources = new();

    public static readonly Dictionary<uint, NeModule> ByHandle = new();
    public static readonly List<Res> ResHandles = new() { null };   // hRsrc = index
    static uint nextHandle = 0x0400;

    public static NeModule Load(string path, uint forcedHandle = 0)
    {
        foreach (var m in ByHandle.Values) if (string.Equals(m.Path, path, StringComparison.OrdinalIgnoreCase)) return m;
        if (!File.Exists(path)) return null;
        var mod = new NeModule { Path = path, Name = System.IO.Path.GetFileNameWithoutExtension(path).ToUpperInvariant(), Data = File.ReadAllBytes(path) };
        mod.Parse();
        mod.Handle = forcedHandle != 0 ? forcedHandle : nextHandle; if (forcedHandle == 0) nextHandle += 8;
        ByHandle[mod.Handle] = mod;
        return mod;
    }
    public static NeModule Fake(string name)
    {
        foreach (var m in ByHandle.Values) if (m.Name == name) return m;
        var mod = new NeModule { Name = name, Path = name, Data = Array.Empty<byte>(), Handle = nextHandle }; nextHandle += 8;
        ByHandle[mod.Handle] = mod;
        return mod;
    }
    public static NeModule Get(uint h) => ByHandle.TryGetValue(h, out var m) ? m : null;

    void Parse()
    {
        var d = Data;
        if (d.Length < 0x40 || d[0] != 'M' || d[1] != 'Z') return;
        int o = BitConverter.ToInt32(d, 0x3C);
        if (o + 0x40 > d.Length || d[o] != 'N' || d[o + 1] != 'E') return;
        int rt = o + BitConverter.ToUInt16(d, o + 0x24), rn = o + BitConverter.ToUInt16(d, o + 0x26);
        if (rt == rn) return;
        int shift = BitConverter.ToUInt16(d, rt); int p = rt + 2;
        object IdOrName(ushort v)
        {
            if ((v & 0x8000) != 0) return (ushort)(v & 0x7FFF);
            int q = rt + v; return Encoding.Latin1.GetString(d, q + 1, d[q]).ToUpperInvariant();
        }
        while (true)
        {
            ushort type = BitConverter.ToUInt16(d, p); if (type == 0) break;
            int count = BitConverter.ToUInt16(d, p + 2); p += 8;
            object t = IdOrName(type);
            for (int i = 0; i < count; i++, p += 12)
                Resources.Add(new Res { Module = this, Type = t, Name = IdOrName(BitConverter.ToUInt16(d, p + 6)),
                    Offset = BitConverter.ToUInt16(d, p) << shift, Length = BitConverter.ToUInt16(d, p + 2) << shift });
        }
    }

    // Windows 3.0 name table (resource type 15): maps string type/name pairs to the numbered resources
    Dictionary<(string, string), (ushort type, ushort id)> nameTable;
    void LoadNameTable()
    {
        nameTable = new();
        Res nt = null;
        foreach (var r in Resources) if (r.Type.Equals((ushort)15)) { nt = r; break; }
        if (nt == null) return;
        int q = nt.Offset, end = Math.Min(Data.Length, nt.Offset + nt.Length);
        while (q + 6 <= end)
        {
            int cb = BitConverter.ToUInt16(Data, q); if (cb == 0) break;
            ushort ty = (ushort)(BitConverter.ToUInt16(Data, q + 2) & 0x7FFF), id = (ushort)(BitConverter.ToUInt16(Data, q + 4) & 0x7FFF);
            int a = q + 6, b = a; while (b < q + cb && Data[b] != 0) b++;
            int c = b + 1, e = c; while (e < q + cb && Data[e] != 0) e++;
            string st = Encoding.Latin1.GetString(Data, a, b - a).ToUpperInvariant(), sn = Encoding.Latin1.GetString(Data, c, Math.Max(0, e - c)).ToUpperInvariant();
            nameTable[(st, sn)] = (ty, id);
            q += cb;
        }
    }

    public Res Find(object type, object name)
    {
        foreach (var r in Resources) if (r.Type.Equals(type) && r.Name.Equals(name)) return r;
        if (nameTable == null) LoadNameTable();
        if (nameTable.Count > 0 && (type is string || name is string))
        {
            if (nameTable.TryGetValue((type as string ?? "", name as string ?? ""), out var m))
            {
                object t2 = type is string ? m.type : type, n2 = name is string ? m.id : name;
                foreach (var r in Resources) if (r.Type.Equals(t2) && r.Name.Equals(n2)) return r;
            }
        }
        return null;
    }
    public string LoadString(uint id)
    {
        var r = Find((ushort)6, (ushort)((id >> 4) + 1)); if (r == null) return null;
        int p = r.Offset;
        for (uint i = 0; i < (id & 15); i++) p += 1 + Data[p];
        return Encoding.Latin1.GetString(Data, p + 1, Data[p]);
    }
}

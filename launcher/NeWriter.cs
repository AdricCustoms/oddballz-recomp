// Writes a changed resource back into a Windows 3.1 (NE) resource file such as a breed's .ODD.
using System;
using System.IO;
using System.Text;

namespace OddLauncher;

public static class NeWriter
{
    /// <summary>Replaces the bytes of the resource (type, name) as named through the file's name table.
    /// Uses the existing space when the new data fits; otherwise appends it and repoints the table entry.</summary>
    public static void Replace(string path, string type, string name, byte[] data)
    {
        var d = File.ReadAllBytes(path);
        int o = BitConverter.ToInt32(d, 0x3C);
        int rt = o + BitConverter.ToUInt16(d, o + 0x24);
        int shift = BitConverter.ToUInt16(d, rt), unit = 1 << shift;
        // numeric (type id, resource id) for the named resource, from the name table (type 15)
        int wantType = -1, wantId = -1;
        int p = rt + 2;
        while (true)
        {
            int t = BitConverter.ToUInt16(d, p); if (t == 0) break;
            int n = BitConverter.ToUInt16(d, p + 2); p += 8;
            for (int i = 0; i < n; i++, p += 12)
            {
                if ((t & 0x7FFF) != 15) continue;
                int q = BitConverter.ToUInt16(d, p) << shift;
                while (q + 6 <= d.Length)
                {
                    int cb = BitConverter.ToUInt16(d, q); if (cb == 0) break;
                    var parts = Encoding.Latin1.GetString(d, q + 6, cb - 6).Split('\0');
                    if (parts[0].Equals(type, StringComparison.OrdinalIgnoreCase) && parts.Length > 1 && parts[1].Equals(name, StringComparison.OrdinalIgnoreCase))
                    { wantType = BitConverter.ToUInt16(d, q + 2) & 0x7FFF; wantId = BitConverter.ToUInt16(d, q + 4) & 0x7FFF; }
                    q += cb;
                }
            }
        }
        if (wantType < 0) throw new InvalidDataException($"resource {type}/{name} is not in {Path.GetFileName(path)}");
        ReplaceById(path, wantType, wantId, data);
    }

    /// <summary>Replaces the bytes of the resource with numeric type and id (e.g. string table blocks, type 6).</summary>
    public static void ReplaceById(string path, int wantType, int wantId, byte[] data)
    {
        var d = File.ReadAllBytes(path);
        int o = BitConverter.ToInt32(d, 0x3C);
        int rt = o + BitConverter.ToUInt16(d, o + 0x24);
        int shift = BitConverter.ToUInt16(d, rt), unit = 1 << shift;
        int p = rt + 2;
        while (true)
        {
            int t = BitConverter.ToUInt16(d, p); if (t == 0) break;
            int n = BitConverter.ToUInt16(d, p + 2); p += 8;
            for (int i = 0; i < n; i++, p += 12)
            {
                if ((t & 0x7FFF) != wantType || (BitConverter.ToUInt16(d, p + 6) & 0x7FFF) != wantId) continue;
                int off = BitConverter.ToUInt16(d, p) << shift, len = BitConverter.ToUInt16(d, p + 2) << shift;
                if (data.Length <= len)
                {
                    Array.Clear(d, off, len);
                    Buffer.BlockCopy(data, 0, d, off, data.Length);
                    File.WriteAllBytes(path, d);
                    return;
                }
                int newOff = (d.Length + unit - 1) / unit * unit, newLen = (data.Length + unit - 1) / unit * unit;
                if ((newOff >> shift) > 0xFFFF || (newLen >> shift) > 0xFFFF) throw new InvalidDataException("the file is too large to grow this resource");
                var nd = new byte[newOff + newLen];
                Buffer.BlockCopy(d, 0, nd, 0, d.Length);
                Buffer.BlockCopy(data, 0, nd, newOff, data.Length);
                BitConverter.GetBytes((ushort)(newOff >> shift)).CopyTo(nd, p);
                BitConverter.GetBytes((ushort)(newLen >> shift)).CopyTo(nd, p + 2);
                File.WriteAllBytes(path, nd);
                return;
            }
        }
        throw new InvalidDataException($"resource {wantType}/{wantId} has no table entry");
    }

    /// <summary>True when the file has a resource (type, name) in its name table.</summary>
    public static bool Has(string path, string type, string name) => NeFile.Resources(File.ReadAllBytes(path)).ContainsKey((type.ToUpperInvariant(), name.ToUpperInvariant()));

    /// <summary>Adds a new named resource of a type the file already has (e.g. another WAV), or replaces it if
    /// the name exists. Breed files keep a few hundred spare bytes between their header tables and the first
    /// segment; the new table entry goes there (the tables after it move up), the data is appended at the end,
    /// and the name is added to the file's name table.</summary>
    public static void Add(string path, string type, string name, byte[] data)
    {
        if (Has(path, type, name)) { Replace(path, type, name, data); return; }
        var d = File.ReadAllBytes(path);
        int o = BitConverter.ToInt32(d, 0x3C);
        ushort H(int at) => BitConverter.ToUInt16(d, at);
        int rt = o + H(o + 0x24), shift = H(rt), unit = 1 << shift;
        // the numeric type id used for this type name, and the name table resource, from the name table
        int typeId = -1, ntEntry = -1; int ntOff = 0, ntLen = 0;
        for (int p = rt + 2; H(p) != 0; )
        {
            int t = H(p), n = H(p + 2); p += 8;
            for (int i = 0; i < n; i++, p += 12)
            {
                if ((t & 0x7FFF) != 15) continue;
                ntEntry = p; ntOff = H(p) << shift; ntLen = H(p + 2) << shift;
                for (int q = ntOff; q + 6 <= d.Length && H(q) != 0; q += H(q))
                {
                    var parts = Encoding.Latin1.GetString(d, q + 6, H(q) - 6).Split('\0');
                    if (parts[0].Equals(type, StringComparison.OrdinalIgnoreCase)) typeId = H(q + 2);
                }
            }
        }
        if (typeId < 0 || ntEntry < 0) throw new InvalidDataException($"{Path.GetFileName(path)} has no {type} resources to add to");
        // the type's block: insert one entry at its end
        int block = -1, insertAt = -1, newId = 0, flags = 0;
        for (int p = rt + 2; H(p) != 0; )
        {
            int t = H(p), n = H(p + 2);
            if ((t & 0x7FFF) == (typeId & 0x7FFF))
            {
                block = p;
                for (int i = 0; i < n; i++) { newId = Math.Max(newId, H(p + 8 + 12 * i + 6) & 0x7FFF); flags = H(p + 8 + 12 * i + 4); }
                insertAt = p + 8 + 12 * n;
            }
            p += 8 + 12 * n;
        }
        if (block < 0) throw new InvalidDataException($"no {type} block in {Path.GetFileName(path)}");
        newId++;
        // everything from the insertion point to the end of the non-resident name table moves up 12 bytes
        int nonres = BitConverter.ToInt32(d, o + 0x2C), tablesEnd = nonres + H(o + 0x20);
        int firstData = int.MaxValue;
        for (int i = 0, seg = o + H(o + 0x22); i < H(o + 0x1C); i++) if (H(seg + 8 * i) != 0) firstData = Math.Min(firstData, H(seg + 8 * i) << H(o + 0x32));
        for (int p = rt + 2; H(p) != 0; ) { int n = H(p + 2); p += 8; for (int i = 0; i < n; i++, p += 12) firstData = Math.Min(firstData, H(p) << shift); }
        if (tablesEnd + 12 > firstData) throw new InvalidDataException($"no room left in {Path.GetFileName(path)}'s header for another resource");
        Buffer.BlockCopy(d, insertAt, d, insertAt + 12, tablesEnd - insertAt);
        int rel = insertAt - o;
        foreach (int f in new[] { 0x04, 0x26, 0x28, 0x2A }) if (H(o + f) >= rel) BitConverter.GetBytes((ushort)(H(o + f) + 12)).CopyTo(d, o + f);
        BitConverter.GetBytes(nonres + 12).CopyTo(d, o + 0x2C);
        BitConverter.GetBytes((ushort)(H(block + 2) + 1)).CopyTo(d, block + 2);
        if (ntEntry >= insertAt) ntEntry += 12;
        // the data, appended at the end
        int newOff = (d.Length + unit - 1) / unit * unit, newLen = (data.Length + unit - 1) / unit * unit;
        var nd = new byte[newOff + newLen];
        Buffer.BlockCopy(d, 0, nd, 0, d.Length); Buffer.BlockCopy(data, 0, nd, newOff, data.Length);
        BitConverter.GetBytes((ushort)(newOff >> shift)).CopyTo(nd, insertAt);
        BitConverter.GetBytes((ushort)(newLen >> shift)).CopyTo(nd, insertAt + 2);
        BitConverter.GetBytes((ushort)flags).CopyTo(nd, insertAt + 4);
        BitConverter.GetBytes((ushort)(newId | 0x8000)).CopyTo(nd, insertAt + 6);
        BitConverter.GetBytes(0).CopyTo(nd, insertAt + 8);
        d = nd;
        // the name table: its records, plus one for the new resource, written back (moving it if it grew)
        int end = ntOff; while (end + 6 <= d.Length && H(end) != 0) end += H(end);
        var rec = Encoding.Latin1.GetBytes(type.ToUpperInvariant() + "\0" + name.ToUpperInvariant() + "\0");
        int cb = 6 + rec.Length; cb += cb & 1;
        var table = new byte[end - ntOff + cb + 2];
        Buffer.BlockCopy(d, ntOff, table, 0, end - ntOff);
        BitConverter.GetBytes((ushort)cb).CopyTo(table, end - ntOff);
        BitConverter.GetBytes((ushort)typeId).CopyTo(table, end - ntOff + 2);
        BitConverter.GetBytes((ushort)(newId | 0x8000)).CopyTo(table, end - ntOff + 4);
        Buffer.BlockCopy(rec, 0, table, end - ntOff + 6, rec.Length);
        if (table.Length <= ntLen) { Array.Clear(d, ntOff, ntLen); Buffer.BlockCopy(table, 0, d, ntOff, table.Length); }
        else
        {
            int off2 = (d.Length + unit - 1) / unit * unit, len2 = (table.Length + unit - 1) / unit * unit;
            var nd2 = new byte[off2 + len2];
            Buffer.BlockCopy(d, 0, nd2, 0, d.Length); Buffer.BlockCopy(table, 0, nd2, off2, table.Length);
            BitConverter.GetBytes((ushort)(off2 >> shift)).CopyTo(nd2, ntEntry);
            BitConverter.GetBytes((ushort)(len2 >> shift)).CopyTo(nd2, ntEntry + 2);
            d = nd2;
        }
        File.WriteAllBytes(path, d);
    }
}

"""List or extract resources of an Oddballz NE file (game, DLLs, .odd/.odx breeds), using the name table.

    python -I resdump.py <file>                    list
    python -I resdump.py <file> TYPE NAME [out]    print (text) or save one resource
"""
import struct, sys, collections


def load(path):
    d = open(path, 'rb').read()
    o = struct.unpack_from('<I', d, 0x3c)[0]
    rt = o + struct.unpack_from('<H', d, o + 0x24)[0]
    shift = struct.unpack_from('<H', d, rt)[0]
    p = rt + 2
    raw = {}
    while True:
        t = struct.unpack_from('<H', d, p)[0]
        if not t: break
        n = struct.unpack_from('<H', d, p + 2)[0]; p += 8
        for i in range(n):
            off, ln, fl, rid = struct.unpack_from('<HHHH', d, p + 12 * i)
            raw[(t & 0x7fff, rid & 0x7fff)] = (off << shift, ln << shift)
        p += 12 * n
    names = {}
    for (t, i), (off, ln) in raw.items():
        if t != 15: continue
        q = off
        while True:
            cb, ty, rid = struct.unpack_from('<HHH', d, q)
            if cb == 0: break
            a = d[q + 6:q + cb].split(b'\0')
            names[(ty & 0x7fff, rid & 0x7fff)] = (a[0].decode('latin1').upper(), a[1].decode('latin1').upper())
            q += cb
    res = {}
    for k, v in raw.items():
        res[names.get(k, (str(k[0]), str(k[1])))] = v
    return d, res


if __name__ == '__main__':
    d, res = load(sys.argv[1])
    if len(sys.argv) < 4:
        by = collections.defaultdict(list)
        for (t, n), (off, ln) in sorted(res.items()): by[t].append('%s(%d)' % (n, ln))
        for t, l in by.items(): print(t, len(l), ' '.join(l[:40]))
    else:
        off, ln = res[(sys.argv[2].upper(), sys.argv[3].upper())]
        b = d[off:off + ln]
        if len(sys.argv) > 4: open(sys.argv[4], 'wb').write(b)
        else: sys.stdout.buffer.write(b.rstrip(b'\0'))

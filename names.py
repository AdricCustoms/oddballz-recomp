"""Print 'MODULE_ordinal name' for every import of an NE file, using the export tables of the
Windows 3.1 system files that sit next to the game.   python -I names.py <ne file> <dir with system files>..."""
import sys, os, struct
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from ne import NE


def exports(path):
    d = open(path, 'rb').read()
    o = struct.unpack_from('<I', d, 0x3c)[0]
    if d[o:o+2] != b'NE': return None, {}
    out = {}
    def table(p):
        first = True; modname = None
        while p < len(d) and d[p]:
            n = d[p]; name = d[p+1:p+1+n].decode('latin1'); ordn = struct.unpack_from('<H', d, p+1+n)[0]
            if first: modname = name; first = False
            else: out[ordn] = name
            p += n + 3
        return modname
    mod = table(o + struct.unpack_from('<H', d, o+0x26)[0])
    table(struct.unpack_from('<I', d, o+0x2c)[0])
    return mod, out


def main():
    ne = NE(sys.argv[1])
    tables = {}
    for root in sys.argv[2:]:
        for dp, dn, fn in os.walk(root):
            for f in fn:
                if f.upper().endswith(('.EXE', '.DLL', '.DRV')):
                    try: mod, ex = exports(os.path.join(dp, f))
                    except Exception: continue
                    if mod and ex and mod.upper() not in tables: tables[mod.upper()] = ex
    for mod, what in sorted(ne.imports, key=lambda x: (x[0], x[1] if isinstance(x[1], int) else 0)):
        print('%s_%s %s' % (mod, what, tables.get(mod, {}).get(what, '?')))


if __name__ == '__main__':
    main()

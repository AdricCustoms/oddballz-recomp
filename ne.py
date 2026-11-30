"""NE (16-bit Windows) executable loader: segments, relocations, entry table.

Selectors are fixed at build time: segment i (1-based) gets selector (BASE_IDX+i)<<3|7 and lives at
linear ((sel>>3)<<16), so far pointers in the patched images are plain constants.
"""
import struct

BASE_IDX = 0x20            # first selector index used for the module's own segments
IMP_SEL = (0x10 << 3) | 7  # far pointers to imported functions are IMP_SEL:import_id


def sel_of(seg):  # seg is 1-based
    return ((BASE_IDX + seg) << 3) | 7


class Seg:
    pass


class NE:
    def __init__(self, path):
        d = self.d = open(path, 'rb').read()
        H = lambda x: struct.unpack_from('<H', d, x)[0]
        o = self.o = struct.unpack_from('<I', d, 0x3c)[0]
        assert d[o:o+2] == b'NE'
        self.flags = H(o+0x0c)
        self.autodata = H(o+0x0e); self.heap = H(o+0x10); self.stack = H(o+0x12)
        self.ip = H(o+0x14); self.cs = H(o+0x16)
        self.sp = H(o+0x18); self.ss = H(o+0x1a)
        nseg = H(o+0x1c); nmod = H(o+0x1e)
        segtab = o+H(o+0x22)
        modtab = o+H(o+0x28); imptab = o+H(o+0x2a)
        enttab = o+H(o+0x04)
        shift = H(o+0x32)
        self.mods = []
        for i in range(nmod):
            off = H(modtab+2*i); n = d[imptab+off]
            self.mods.append(d[imptab+off+1:imptab+off+1+n].decode())
        # entry table
        self.entries = {}  # ordinal -> (seg, off)
        p = enttab; ordn = 1
        while True:
            n = d[p]
            if n == 0: break
            ind = d[p+1]
            p += 2
            for k in range(n):
                if ind == 0:
                    pass
                elif ind == 0xFF:
                    fl, int3f, seg, off = struct.unpack_from('<BHBH', d, p); p += 6
                    self.entries[ordn] = (seg, off)
                else:
                    fl, off = struct.unpack_from('<BH', d, p); p += 3
                    self.entries[ordn] = (ind, off)
                ordn += 1
        # segments
        self.segs = [None]
        self.imports = []      # list of (module, ordinal_or_name)
        self.imp_index = {}
        for i in range(nseg):
            so, sl, fl, ma = struct.unpack_from('<HHHH', d, segtab+8*i)
            s = Seg(); s.idx = i+1; s.flags = fl; s.is_data = bool(fl & 1)
            s.filelen = (sl or 65536) if so else 0
            s.minalloc = ma or 65536
            s.size = max(s.filelen, s.minalloc)
            s.fileoff = so << shift
            s.data = bytearray(d[s.fileoff:s.fileoff+s.filelen]) + bytearray(s.size - s.filelen)
            s.relocs = []
            self.segs.append(s)
        for s in self.segs[1:]:
            if not (s.flags & 0x100): continue
            p = s.fileoff + s.filelen; n = H(p); p += 2
            for k in range(n):
                st, rt, off, a, b = struct.unpack_from('<BBHHH', d, p+8*k)
                s.relocs.append((st, rt, off, a, b))
        self.imptab = imptab
        self._apply()

    def imp_id(self, mod, what):
        key = (mod, what)
        if key not in self.imp_index:
            self.imp_index[key] = len(self.imports)
            self.imports.append(key)
        return self.imp_index[key]

    def _apply(self):
        d = self.d
        self.far_targets = set()   # (seg, off) internal targets of far-pointer relocations
        for s in self.segs[1:]:
            s.reloc_at = {}
            for st, rt, off, a, b in s.relocs:
                t = rt & 3; additive = rt & 4
                if t == 3:      # OS fixup (floating point emulator); bytes are already real x87
                    continue
                if t == 0:      # internal
                    if (a & 0xFF) == 0xFF: seg, o = self.entries[b]
                    else: seg, o = a & 0xFF, b
                    tsel, toff = sel_of(seg), o
                    if st in (3, 5): self.far_targets.add((seg, o))     # far pointers, and offset-only halves of them
                elif t == 1 and self.mods[a-1] == 'KERNEL' and b in (113, 114):
                    tsel, toff = 0, (3 if b == 113 else 8)      # __AHSHIFT / __AHINCR are constants
                elif t == 1:
                    tsel, toff = IMP_SEL, self.imp_id(self.mods[a-1], b)
                else:
                    n = d[self.imptab+b]
                    tsel, toff = IMP_SEL, self.imp_id(self.mods[a-1], d[self.imptab+b+1:self.imptab+b+1+n].decode())
                while True:
                    nxt = struct.unpack_from('<H', s.data, off)[0]
                    s.reloc_at[off] = st
                    if st == 2:   struct.pack_into('<H', s.data, off, tsel)
                    elif st == 3: struct.pack_into('<HH', s.data, off, (toff + (nxt if additive else 0)) & 0xFFFF, tsel)
                    elif st == 5: struct.pack_into('<H', s.data, off, (toff + (nxt if additive else 0)) & 0xFFFF)
                    elif st == 0: s.data[off] = toff & 0xFF
                    else: raise Exception('reloc src type %d' % st)
                    if additive or nxt == 0xFFFF: break
                    off = nxt

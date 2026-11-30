"""Static recompiler: 16-bit Windows NE executable -> C# source.

    python -I recomp.py <ne file> <out dir> [seeds file]

Every reachable function becomes a C# method F<seg>_<off> that runs against the virtual CPU in
runtime/Cpu.cs. Calls to imported Windows functions become calls to Imp.<MODULE>_<ordinal>.
"""
import sys, os, re, struct, collections
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from ne import NE, sel_of, IMP_SEL, BASE_IDX
from x86 import decode, DecodeError

COND = {
    'o': 'of', 'no': '!of', 'b': 'cf', 'ae': '!cf', 'z': 'zf', 'nz': '!zf', 'be': '(cf || zf)', 'a': '!(cf || zf)',
    's': 'sf', 'ns': '!sf', 'p': 'pf', 'np': '!pf', 'l': '(sf != of)', 'ge': '(sf == of)',
    'le': '(zf || sf != of)', 'g': '(!zf && sf == of)',
}
TERMINAL = {'ret', 'retf', 'iret', 'jmp', 'jmpi', 'jmpf', 'jmpfi', 'hlt'}
PROLOG = bytes([0x55, 0x8B, 0xEC])      # push bp / mov bp, sp


class Func:
    pass


class Recompiler:
    def __init__(self, path, seeds=(), label_seeds=()):
        self.ne = NE(path); self.path = path
        self.code = {s.idx: bytes(s.data) for s in self.ne.segs[1:]}
        self.funcs = {}           # (seg, off) -> Func
        self.queue = collections.deque()
        self.unimpl = collections.Counter()
        self.called = set()       # functions reached by a direct call (trusted function boundaries)
        self.label_seeds = list(label_seeds)
        self.seed(self.ne.cs, self.ne.ip, called=True)
        for seg, off in self.ne.entries.values(): self.seed(seg, off, called=True)
        for seg, off in seeds: self.seed(seg, off, called=True)
        self.seed_startup_tables()
        # far pointers stored in code/data that point into code segments are almost always functions
        for seg, off in sorted(self.ne.far_targets):
            if not self.ne.segs[seg].is_data: self.seed(seg, off, soft=True)

    def seed_startup_tables(self):
        """Borland start-up/exit tables: 6-byte records {kind, priority, offset, segment} in the data
        segment, located by 'mov si, start / mov di, end' pairs in the entry code. kind 0 records are
        near functions in the entry segment and have no relocation to find them by."""
        code = self.code[self.ne.cs]; data = self.ne.segs[self.ne.autodata].data
        ip = self.ne.ip; prev = None
        for k in range(200):
            try: I = decode(code, ip)
            except DecodeError: break
            if I.op == 'mov' and I.ops[0].kind == 'reg' and I.ops[1].kind == 'imm':
                if prev and prev[0] == 'si' and I.ops[0].name == 'di' and prev[1] < I.ops[1].val <= len(data):
                    for r in range(prev[1], I.ops[1].val - 5, 6):
                        if data[r] == 0: self.seed(self.ne.cs, data[r+2] | data[r+3] << 8, called=True)
                prev = (I.ops[0].name, I.ops[1].val)
            else:
                prev = None
            ip = I.ops[0].val if (I.op == 'jmp' and k == 0) else I.next

    def seed(self, seg, off, soft=False, called=False):
        if called: self.called.add((seg, off))
        if (seg, off) not in self.funcs:
            self.funcs[(seg, off)] = None
            self.queue.append((seg, off, soft))

    def drain(self):
        while self.queue:
            seg, off, soft = self.queue.popleft()
            f = self.analyze(seg, off, soft)
            if f is None: del self.funcs[(seg, off)]
            else: self.funcs[(seg, off)] = f

    def covered(self):
        c = set()
        for f in self.funcs.values():
            if f is None: continue
            for ip, I in f.insns.items():
                for a in range(ip, ip + I.size_bytes): c.add((f.seg, a))
        return c

    def seed_split_pointers(self):
        """Function pointers built from two instructions, e.g. 'mov [p+2], SEG f / mov [p], offset f' or
        'push SEG f / push offset f'. Only the segment half has a relocation; the offset is a plain
        immediate in a neighbouring instruction."""
        found = 0
        nsegs = len(self.ne.segs)
        for f in list(self.funcs.values()):
            if f is None: continue
            s = self.ne.segs[f.seg]; code = self.code[f.seg]
            order = sorted(f.insns)
            for k, ip in enumerate(order):
                I = f.insns[ip]
                hit = [a for a in range(ip, ip + I.size_bytes - 1) if s.reloc_at.get(a) == 2]
                if not hit: continue
                tseg = ((code[hit[0]] | code[hit[0]+1] << 8) >> 3) - BASE_IDX
                if not (1 <= tseg < nsegs) or self.ne.segs[tseg].is_data: continue
                for j in (k-2, k-1, k+1, k+2):
                    if not (0 <= j < len(order)): continue
                    J = f.insns[order[j]]
                    if J.op not in ('push', 'mov') or not J.ops or J.ops[-1].kind != 'imm' or J.ops[-1].size != 16: continue
                    if any(s.reloc_at.get(a) for a in range(order[j], order[j] + J.size_bytes)): continue
                    v = J.ops[-1].val
                    if 0 < v < len(self.code[tseg]) and (tseg, v) not in self.funcs:
                        self.seed(tseg, v, soft=True); found += 1
        return found

    def run(self):
        self.drain()
        for rounds in range(4):
            if not self.seed_split_pointers(): break
            self.drain()
        # Functions reached only through near pointers leave no relocation behind. Find them by their
        # entry sequence (push bp / mov bp,sp, optionally after inc bp) in bytes nothing else claimed.
        for rounds in range(4):
            covered = self.covered(); found = 0
            for s in self.ne.segs[1:]:
                if s.is_data: continue
                code = self.code[s.idx]; i = 0
                while True:
                    i = code.find(PROLOG, i)
                    if i < 0: break
                    start = i - 1 if i > 0 and code[i-1] == 0x45 else i
                    if (s.idx, i) not in covered and (s.idx, start) not in covered and (s.idx, start) not in self.funcs:
                        self.seed(s.idx, start, soft=True); found += 1
                    i += 3
            self.drain()
            if not found: break
        self.attach_labels()

    # ---------- analysis ----------
    def jump_table(self, seg, I, insns):
        """Targets of 'jmp word ptr cs:[reg+table]'."""
        m = I.ops[0]
        if m.kind != 'mem' or m.seg != 'cs' or m.asz != 16 or len(m.base) != 1: return None
        code = self.code[seg]; tbl = m.disp
        prev = sorted(a for a in insns if a < I.ip)[-10:]
        # Borland sparse switch: 'mov cx, N / mov bx, values / (search loop) / jmp cs:[bx + k*N*2]':
        # N case values (k words each) are followed by N target addresses.
        n = vals = None; step = 2
        for a in prev:
            P = insns[a]
            if P.op == 'mov' and P.ops[0].kind == 'reg' and P.ops[1].kind == 'imm':
                if P.ops[0].name == 'cx': n = P.ops[1].val
                if P.ops[0].name == 'bx': vals = P.ops[1].val
            if P.op == 'add' and P.ops[0].kind == 'reg' and P.ops[0].name == 'bx' and P.ops[1].kind == 'imm': step = P.ops[1].val
        if n and vals is not None and m.base == ['bx'] and step == 4 and vals + 6*n <= len(code):
            # 32-bit case values: N dwords, then N target words
            t0 = vals + 4*n
            return [code[t0+2*i] | code[t0+2*i+1] << 8 for i in range(n)]
        if n and vals is not None and m.base == ['bx'] and m.disp in (2*n, 4*n, 6*n) and vals + m.disp + 2*n <= len(code):
            t0 = vals + m.disp
            return [code[t0+2*i] | code[t0+2*i+1] << 8 for i in range(n)]
        bound = None        # from a preceding 'cmp reg, imm' if we can see one
        prev = prev[-8:]
        for a in reversed(prev):
            P = insns[a]
            if P.op == 'cmp' and P.ops[1].kind == 'imm' and P.ops[0].kind == 'reg':
                bound = P.ops[1].val + 1; break
        targets = []; lowest = len(code)
        i = 0
        while tbl + 2*i + 1 < len(code) and tbl + 2*i < lowest:
            if bound is not None and i >= bound: break
            t = code[tbl+2*i] | code[tbl+2*i+1] << 8
            if t >= len(code): break
            targets.append(t)
            if t > tbl: lowest = min(lowest, t)
            i += 1
            if i > 1024: break
        return targets

    def analyze(self, seg, entry, soft):
        code = self.code[seg]
        insns = {}; labels = {entry}; bad = set(); tables = {}
        work = [entry]
        calls = []
        while work:
            ip = work.pop()
            while ip not in insns and ip not in bad:
                try:
                    I = decode(code, ip)
                except DecodeError:
                    if soft: return None
                    bad.add(ip); break
                insns[ip] = I
                op = I.op
                if op[0] == 'j' and op not in ('jmp', 'jmpi', 'jmpf', 'jmpfi') or op in ('loop', 'loope', 'loopne'):
                    labels.add(I.ops[0].val); work.append(I.ops[0].val)
                elif op == 'jmp':
                    labels.add(I.ops[0].val); work.append(I.ops[0].val); break
                elif op == 'jmpi':
                    t = self.jump_table(seg, I, insns)
                    if t:
                        tables[ip] = t
                        for x in t: labels.add(x); work.append(x)
                    break
                elif op == 'call':
                    calls.append((seg, I.ops[0].val))
                elif op == 'callf':
                    f = I.ops[0]
                    if f.seg != IMP_SEL: calls.append(((f.seg >> 3) - BASE_IDX, f.off))
                elif op == 'jmpf':
                    f = I.ops[0]
                    if f.seg != IMP_SEL: calls.append(((f.seg >> 3) - BASE_IDX, f.off))
                    break
                elif op in TERMINAL:
                    break
                elif soft and op in ('ins', 'outs', 'in', 'out', 'hlt'):
                    return None         # real code never does port I/O here: this is data
                ip = I.next
            if ip in insns: labels.add(ip)
        if soft and bad: return None
        if soft and len(insns) < 2 and insns[entry].op not in ('ret', 'retf'): return None     # empty methods are a lone ret
        for c in calls:
            if 1 <= c[0] < len(self.ne.segs) and not self.ne.segs[c[0]].is_data: self.seed(*c, called=not soft)
        f = Func()
        f.seg = seg; f.entry = entry; f.insns = insns; f.labels = labels; f.bad = bad; f.tables = tables
        f.extra = set(); f.nogap = set()
        return f

    def is_boundary(self, seg, off):
        if (seg, off) in self.called: return True
        c = self.code[seg]
        return c[off:off+3] == PROLOG or c[off:off+4] == b'E' + PROLOG

    def attach_labels(self):
        """Code that is only entered by a non-local jump (C++ catch blocks, reached when the exception
        runtime returns straight into the middle of a function) has to be a label inside the function
        that owns the stack frame. Candidates: far-pointer targets and label seeds that land inside a
        function, and undecoded code that follows an unconditional jump or return inside it."""
        bounds = collections.defaultdict(list)
        for (seg, off), f in self.funcs.items():
            if f is not None and self.is_boundary(seg, off): bounds[seg].append(off)
        cands = collections.defaultdict(list)       # tentative: far-pointer targets (may be data)
        sure = collections.defaultdict(list)        # label seeds reported by the runtime
        for seg, off in self.ne.far_targets:
            if 1 <= seg < len(self.ne.segs) and not self.ne.segs[seg].is_data: cands[seg].append(off)
        for seg, off in self.label_seeds:
            if 1 <= seg < len(self.ne.segs) and not self.ne.segs[seg].is_data: sure[seg].append(off)
        for seg, offs in bounds.items():
            offs.sort(); code = self.code[seg]
            for i, entry in enumerate(offs):
                limit = offs[i+1] if i+1 < len(offs) else len(code)
                f = self.funcs[(seg, entry)]
                extra = set(x for x in sure[seg] if entry < x < limit)
                for x in sorted(extra - set(f.insns)):
                    self.extend(f, x, limit, hard=True)
                for x in sorted(set(c for c in cands[seg] if entry < c < limit)):
                    if x in f.insns or self.extend(f, x, limit, hard=False): extra.add(x)
                for rounds in range(6):
                    new = set()
                    for ip in sorted(f.insns):
                        I = f.insns[ip]
                        if I.op in ('jmp', 'ret', 'retf') and ip < limit:
                            a = I.next
                            while a < limit and code[a] in (0x00, 0x90): a += 1     # padding
                            if a < limit and a not in f.insns and a not in f.bad and a not in f.nogap:
                                if self.extend(f, a, limit, hard=False): new.add(a)
                                else: f.nogap.add(a)
                    extra |= new
                    if not new: break
                f.extra = set(x for x in extra if x in f.insns)
                f.labels |= f.extra
        self.drain()

    def extend(self, f, start, limit, hard):
        """Decode more code into function f starting at start. Tentative (not hard) regions are dropped
        whole if they do not look like code."""
        code = self.code[f.seg]
        insns = {}; labels = {start}; tables = {}; calls = []
        work = [start]
        while work:
            ip = work.pop()
            while ip not in insns and ip not in f.insns:
                try: I = decode(code, ip)
                except DecodeError:
                    if not hard: return False
                    f.bad.add(ip); break
                if not hard and (I.op in ('ins', 'outs', 'in', 'out', 'hlt', 'int', 'iret', 'aaa', 'aas', 'daa', 'das', 'aam', 'aad', 'into', 'xlat')
                                 or I.lock or ip >= limit): return False
                insns[ip] = I
                op = I.op
                if op[0] == 'j' and op not in ('jmp', 'jmpi', 'jmpf', 'jmpfi') or op in ('loop', 'loope', 'loopne'):
                    labels.add(I.ops[0].val); work.append(I.ops[0].val)
                elif op == 'jmp':
                    labels.add(I.ops[0].val); work.append(I.ops[0].val); break
                elif op == 'jmpi':
                    merged = dict(f.insns); merged.update(insns)
                    t = self.jump_table(f.seg, I, merged)
                    if t:
                        tables[ip] = t
                        for x in t: labels.add(x); work.append(x)
                    break
                elif op == 'call': calls.append((f.seg, I.ops[0].val))
                elif op in ('callf', 'jmpf'):
                    fo = I.ops[0]
                    if fo.seg != IMP_SEL: calls.append(((fo.seg >> 3) - BASE_IDX, fo.off))
                    if op == 'jmpf': break
                elif op in TERMINAL: break
                ip = I.next
            if ip in insns or ip in f.insns: labels.add(ip)
        if not hard:
            # a tentative region must be self-consistent: jumps stay in the segment, calls go to known functions
            for l in labels:
                if l >= len(code): return False
            for c in calls:
                if not (1 <= c[0] < len(self.ne.segs)) or self.ne.segs[c[0]].is_data: return False
                if self.funcs.get(c) is None: return False
            if len(insns) < 3: return False
        f.insns.update(insns); f.labels |= labels; f.tables.update(tables)
        for c in calls:
            if 1 <= c[0] < len(self.ne.segs) and not self.ne.segs[c[0]].is_data: self.seed(*c, called=hard)
        return True

    # ---------- code generation ----------
    def fname(self, seg, off): return 'F%d_%04X' % (seg, off)

    def impname(self, idx):
        mod, what = self.ne.imports[idx]
        return 'Imp.%s_%s' % (mod, what)

    def seg(self, name, cs):
        return ('0x%Xu' % cs) if name == 'cs' else name

    def ea(self, m):
        parts = list(m.base)
        if m.disp or not parts: parts.append('0x%Xu' % m.disp)
        return ' + '.join(parts)

    def rd(self, o, cs):
        if o.kind == 'reg': return self.seg(o.name, cs)
        if o.kind == 'imm': return '0x%Xu' % o.val
        if o.kind == 'mem': return 'r%d(%s, %s)' % (o.size, self.seg(o.seg, cs), self.ea(o))
        raise Exception('rd ' + o.kind)

    def wr(self, o, e, cs):
        if o.kind == 'reg':
            if o.name == 'cs': raise Exception('write cs')
            return '%s = %s;' % (o.name, e)
        if o.kind == 'mem': return 'w%d(%s, %s, %s);' % (o.size, self.seg(o.seg, cs), self.ea(o), e)
        raise Exception('wr ' + o.kind)

    def emit_insn(self, f, I, cs):
        """Returns C# statements for one instruction (control-flow fallthrough is handled by the caller)."""
        op = I.op; ops = I.ops
        rd = lambda o: self.rd(o, cs)
        wr = lambda o, e: self.wr(o, e, cs)
        L = lambda t: 'L_%04X' % t
        ret = '0x%Xu' % I.next
        CS = '0x%Xu' % cs
        ovr = self.seg(I.segov or 'ds', cs)
        # after a call: if the callee did not return to this call site, it is a non-local jump (see attach_labels)
        chk = 'if (ra != 0x%Xu) goto L_nl;' % ((cs << 16) | I.next)
        if op == 'mov': return wr(ops[0], rd(ops[1]))
        if op in ('add', 'or', 'adc', 'sbb', 'and', 'sub', 'xor'):
            return wr(ops[0], '%s%d(%s, %s)' % (op, ops[0].size, rd(ops[0]), rd(ops[1])))
        if op == 'cmp': return 'sub%d(%s, %s);' % (ops[0].size, rd(ops[0]), rd(ops[1]))
        if op == 'test': return 'and%d(%s, %s);' % (ops[0].size, rd(ops[0]), rd(ops[1]))
        if op in ('inc', 'dec', 'neg'): return wr(ops[0], '%s%d(%s)' % (op, ops[0].size, rd(ops[0])))
        if op == 'not': return wr(ops[0], '~%s & 0x%Xu' % (rd(ops[0]), (1 << ops[0].size) - 1))
        if op in ('mul', 'imul', 'div', 'idiv'): return '%s%d(%s);' % (op, ops[0].size, rd(ops[0]))
        if op == 'imul3': return wr(ops[0], 'imul%d_2(%s, %s)' % (ops[0].size, rd(ops[1]), rd(ops[2])))
        if op == 'imul2': return wr(ops[0], 'imul%d_2(%s, %s)' % (ops[0].size, rd(ops[0]), rd(ops[1])))
        if op in ('rol', 'ror', 'rcl', 'rcr', 'shl', 'shr', 'sar'):
            return wr(ops[0], '%s%d(%s, %s)' % (op, ops[0].size, rd(ops[0]), rd(ops[1])))
        if op in ('shld', 'shrd'):
            return wr(ops[0], '%s%d(%s, %s, %s)' % (op, ops[0].size, rd(ops[0]), rd(ops[1]), rd(ops[2])))
        if op == 'push': return 'push%d(%s);' % (ops[0].size, rd(ops[0]))
        if op == 'pop':
            if ops[0].kind == 'reg': return wr(ops[0], 'pop%d()' % ops[0].size)
            return '{ uint t = pop%d(); %s }' % (ops[0].size, wr(ops[0], 't'))
        if op == 'xchg':
            if ops[0].kind == 'reg' and ops[1].kind == 'reg' and ops[0].name == ops[1].name: return ';'
            return '{ uint t = %s; %s %s }' % (rd(ops[0]), wr(ops[0], rd(ops[1])), wr(ops[1], 't'))
        if op == 'lea': return wr(ops[0], self.ea(ops[1]))
        if op in ('les', 'lds', 'lss', 'lfs', 'lgs'):
            m = ops[1]; sg = self.seg(m.seg, cs); e = self.ea(m); n = ops[0].size // 8
            return '{ uint o = r%d(%s, %s), s = r16(%s, %s + %du); %s = o; %s = s; }' % (
                ops[0].size, sg, e, sg, e, n, ops[0].name, op[1:])
        if op == 'cbw': return 'ax = sx8(al);'
        if op == 'cwde': return 'eax = sx16(ax);'
        if op == 'cwd': return 'dx = (ax & 0x8000u) != 0 ? 0xFFFFu : 0u;'
        if op == 'cdq': return 'edx = (eax & 0x80000000u) != 0 ? 0xFFFFFFFFu : 0u;'
        if op == 'movzx': return wr(ops[0], rd(ops[1]))
        if op == 'movsx': return wr(ops[0], 'sx%d(%s)' % (ops[1].size, rd(ops[1])))
        if op in ('nop', 'fwait', 'cli', 'sti'): return ';'
        if op in ('lahf', 'sahf', 'pusha', 'popa', 'daa', 'das', 'aaa', 'aas'): return op + '();'
        if op in ('aam', 'aad'): return '%s(%s);' % (op, rd(ops[0]))
        if op == 'pushf': return 'push16(getflags());'
        if op == 'popf': return 'setflags(pop16());'
        if op == 'clc': return 'cf = false;'
        if op == 'stc': return 'cf = true;'
        if op == 'cmc': return 'cf = !cf;'
        if op == 'cld': return 'df = false;'
        if op == 'std': return 'df = true;'
        if op == 'xlat': return 'al = r8(%s, bx + al);' % ovr
        if op == 'enter':
            if ops[1].val != 0: raise Exception('enter level')
            return 'push16(bp); bp = sp; sp = sp - 0x%Xu;' % ops[0].val
        if op == 'leave': return 'sp = bp; bp = pop16();'
        if op.startswith('set'): return wr(ops[0], '%s ? 1u : 0u' % COND[op[3:]])
        if op == 'bt' and ops[0].kind == 'reg': return 'bt(%s, %s, %d);' % (rd(ops[0]), rd(ops[1]), ops[0].size)
        if op in ('movs', 'stos', 'lods', 'scas', 'cmps'):
            if I.asz != 16: raise Exception('32-bit string op')
            call = '%s%d(%s)' % (op, I.size, ovr if op in ('movs', 'lods', 'cmps') else '')
            if not I.rep: return call + ';'
            if op in ('scas', 'cmps'):
                want = 'true' if I.rep == 'rep' else 'false'
                return 'while (cx != 0) { %s; cx = cx - 1; if (zf != %s) break; }' % (call, want)
            return 'while (cx != 0) { %s; cx = cx - 1; }' % call
        if op in ('verr', 'verw'): return 'zf = SelValid(%s);' % rd(ops[0])
        if op == 'lar': return 'if (zf = SelValid(%s)) %s' % (rd(ops[1]), wr(ops[0], 'SelRights(%s)' % rd(ops[1])))
        if op == 'lsl': return 'if (zf = SelValid(%s)) %s' % (rd(ops[1]), wr(ops[0], '0xFFFFu'))
        if op == 'int': return 'Int(%s);' % rd(ops[0])
        if op == 'fpu':
            if ops: return 'Fpu.Mem(0x%X, 0x%X, lin(%s, %s));' % (I.fop, I.modrm, self.seg(ops[0].seg, cs), self.ea(ops[0]))
            return 'Fpu.Reg(0x%X, 0x%X);' % (I.fop, I.modrm)
        # ---- control flow ----
        if op[0] == 'j' and op[1:] in COND: return 'if (%s) goto %s;' % (COND[op[1:]], L(ops[0].val))
        if op == 'jcxz': return 'if (cx == 0) goto %s;' % L(ops[0].val)
        if op == 'loop': return 'cx = cx - 1; if (cx != 0) goto %s;' % L(ops[0].val)
        if op == 'loope': return 'cx = cx - 1; if (cx != 0 && zf) goto %s;' % L(ops[0].val)
        if op == 'loopne': return 'cx = cx - 1; if (cx != 0 && !zf) goto %s;' % L(ops[0].val)
        if op == 'jmp': return 'goto %s;' % L(ops[0].val)
        if op == 'call':
            t = (f.seg, ops[0].val)
            if self.funcs.get(t) is None: return 'push16(%s); CallNear(%s, 0x%Xu); %s' % (ret, CS, ops[0].val, chk)
            return 'push16(%s); %s(); %s' % (ret, self.fname(*t), chk)
        if op in ('callf', 'jmpf'):
            fo = ops[0]
            pre = 'push16(%s); push16(%s); ' % (CS, ret) if op == 'callf' else ''
            post = ' return;' if op == 'jmpf' else ''
            if fo.seg == IMP_SEL:
                if op == 'callf': return pre + 'ra = 0x%Xu; CallImp(%d); ' % ((cs << 16) | I.next, fo.off) + chk + ' // ' + self.impname(fo.off)
                return pre + 'ra = r32(ss, sp); CallImp(%d);' % fo.off + post + ' // ' + self.impname(fo.off)
            if op == 'callf': post = ' ' + chk
            t = ((fo.seg >> 3) - BASE_IDX, fo.off)
            if self.funcs.get(t) is None: return pre + 'CallFar(0x%Xu, 0x%Xu);' % (fo.seg, fo.off) + post
            return pre + self.fname(*t) + '();' + post
        if op == 'calli': return '{ uint t = %s; push16(%s); CallNear(%s, t); } %s' % (rd(ops[0]), ret, CS, chk)
        if op in ('callfi', 'jmpfi'):
            m = ops[0]; sg = self.seg(m.seg, cs); e = self.ea(m)
            pre = 'push16(%s); push16(%s); ' % (CS, ret) if op == 'callfi' else ''
            post = ' return;' if op == 'jmpfi' else ' ' + chk
            return '{ uint o = r16(%s, %s), s = r16(%s, %s + 2u); %sCallFar(s, o); }%s' % (sg, e, sg, e, pre, post)
        if op == 'jmpi':
            t = f.tables.get(I.ip)
            if t:
                cases = ' '.join('case 0x%Xu: goto %s;' % (x, L(x)) for x in sorted(set(t)))
                return 'switch (%s) { %s default: BadJump(%s, 0x%Xu, %s); return; }' % (rd(ops[0]), cases, CS, I.ip, rd(ops[0]))
            return '{ uint t = %s; CallNear(%s, t); return; }' % (rd(ops[0]), CS)   # tail call through a pointer
        n = ops[0].val if ops else 0
        if op == 'ret': return 'ra = (%s << 16) | pop16(); %sreturn;' % (CS, ('sp = sp + 0x%Xu; ' % n) if n else '')
        if op == 'retf': return 'ra = pop32(); %sreturn;' % (('sp = sp + 0x%Xu; ' % n) if n else '')
        if op == 'iret': return 'ra = pop32(); sp = sp + 2u; return;'
        raise Exception('unimplemented ' + op)

    def emit_func(self, f, out):
        cs = sel_of(f.seg)
        out.append('    public static void %s()' % self.fname(f.seg, f.entry))
        out.append('    {')
        order = sorted(f.insns)
        if not order:
            out.append('        Bad(0x%Xu, 0x%Xu, "not code"); }' % (cs, f.entry)); out.append(''); return
        if order[0] != f.entry: out.append('        goto L_%04X;' % f.entry)
        for k, ip in enumerate(order):      # overlapping decodes fall through to a non-adjacent instruction
            I = f.insns[ip]
            if I.op not in TERMINAL and I.next in f.insns and (k+1 >= len(order) or order[k+1] != I.next):
                f.labels.add(I.next)
        for k, ip in enumerate(order):
            I = f.insns[ip]
            try:
                s = self.emit_insn(f, I, cs)
            except Exception as e:
                self.unimpl[str(e)] += 1
                s = 'Bad(0x%Xu, 0x%Xu, "%s");' % (cs, ip, str(e).replace('"', "'"))
            lab = ('L_%04X: ' % ip) if ip in f.labels else ''
            out.append('        %s%s // %s' % (lab, s, repr(I)[6:]))
            if I.op not in TERMINAL:
                nxt = order[k+1] if k+1 < len(order) else None
                if I.next != nxt:
                    if I.next in f.insns: out.append('        goto L_%04X;' % I.next)
                    else: out.append('        Bad(0x%Xu, 0x%Xu, "fell into undecodable bytes"); return;' % (cs, I.next))
        for t in sorted(f.labels - set(f.insns)):
            out.append('        L_%04X: Bad(0x%Xu, 0x%Xu, "jump into undecodable bytes"); return;' % (t, cs, t))
        if f.extra:
            cases = ' '.join('case 0x%Xu: goto L_%04X;' % ((cs << 16) | x, x) for x in sorted(f.extra))
            out.append('        L_nl: switch (ra) { %s } return;' % cases)
        else:
            out.append('        L_nl: return;')
        out.append('    }')
        out.append('')

    def generate(self, outdir, implemented):
        os.makedirs(outdir, exist_ok=True)
        for old in os.listdir(outdir):
            if old.startswith('Seg') and old.endswith('.cs'): os.remove(os.path.join(outdir, old))
        byseg = collections.defaultdict(list)
        for (seg, off), f in sorted(self.funcs.items()):
            if f is not None: byseg[seg].append(f)
        head = ['// Generated by recomp.py. Do not edit.', '#pragma warning disable CS0162, CS0164, CS1717, CS0219',
                'using static Recomp.Cpu;', 'namespace Recomp;', '']
        ninsn = 0
        for seg, fs in byseg.items():
            out = head + ['public static unsafe partial class Prog', '{']
            for f in fs:
                self.emit_func(f, out); ninsn += len(f.insns)
            out.append('}')
            open(os.path.join(outdir, 'Seg%02d.cs' % seg), 'w').write('\n'.join(out))
        # image + tables
        out = head + ['public static unsafe partial class Prog', '{']
        n = self.ne
        out.append('    public const string ModuleFile = "%s";' % os.path.basename(self.path).upper())
        out.append('    public const uint EntrySel = 0x%Xu, EntryIp = 0x%Xu, DataSel = 0x%Xu, StackSel = 0x%Xu;' % (
            sel_of(n.cs), n.ip, sel_of(n.autodata), sel_of(n.ss)))
        out.append('    public const uint InitSp = 0x%Xu, HeapSize = 0x%Xu, StackSize = 0x%Xu;' % (n.sp, n.heap, n.stack))
        out.append('    public static readonly (uint sel, int size, bool data)[] Segments = {')
        for s in n.segs[1:]: out.append('        (0x%Xu, 0x%X, %s),' % (sel_of(s.idx), s.size, 'true' if s.is_data else 'false'))
        out.append('    };')
        out.append('    public static void Register()')
        out.append('    {')
        for (seg, off), f in sorted(self.funcs.items()):
            if f is not None: out.append('        Funcs[0x%Xu] = %s;' % (sel_of(seg) << 16 | off, self.fname(seg, off)))
        out.append('        ImportNames = new[] { %s };' % ', '.join('"%s_%s"' % (mod, what) for mod, what in n.imports))
        out.append('        Imports = new System.Action[] {')
        missing = []
        for i, (mod, what) in enumerate(n.imports):
            name = '%s_%s' % (mod, what)
            if name in implemented: out.append('            Imp.%s,' % name)
            else:
                missing.append(name)
                out.append('            () => Imp.Missing("%s"),' % name)
        out.append('        };')
        out.append('    }')
        out.append('}')
        if missing:
            out.append('public static unsafe partial class Imp')
            out.append('{')
            for name in missing: out.append('    public static void %s() => Missing("%s");' % (name, name))
            out.append('}')
        open(os.path.join(outdir, 'SegTables.cs'), 'w').write('\n'.join(out))
        # segment images
        with open(os.path.join(outdir, 'image.bin'), 'wb') as fh:
            for s in n.segs[1:]:
                fh.write(struct.pack('<II', sel_of(s.idx), len(s.data))); fh.write(s.data)
        return ninsn, missing


def main():
    path, outdir = sys.argv[1], sys.argv[2]
    seeds = []; label_seeds = []
    if len(sys.argv) > 3 and os.path.exists(sys.argv[3]):
        for line in open(sys.argv[3]):
            line = line.split('#')[0].split()
            if len(line) == 2: seeds.append((int(line[0]), int(line[1], 16)))
            if len(line) == 3 and line[0] == 'L': label_seeds.append((int(line[1]), int(line[2], 16)))
    implemented = set()
    rt = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'runtime')
    for fn in os.listdir(rt):
        if fn.endswith('.cs'):
            implemented |= set(re.findall(r'public static void ([A-Z0-9]+_\w+)\(\)', open(os.path.join(rt, fn)).read()))
    r = Recompiler(path, seeds, label_seeds)
    r.run()
    ninsn, missing = r.generate(outdir, implemented)
    nf = sum(1 for f in r.funcs.values() if f is not None)
    codebytes = sum(len(s.data) for s in r.ne.segs[1:] if not s.is_data)
    ncov = len(r.covered())
    print('functions: %d   instructions emitted: %d   code bytes covered: %d of %d (%.1f%%)' % (
        nf, ninsn, ncov, codebytes, 100.0 * ncov / codebytes))
    print('imports: %d   not yet implemented: %d' % (len(r.ne.imports), len(missing)))
    if missing: print('  missing:', ' '.join(missing))
    if r.unimpl:
        print('untranslated instructions:')
        for k, v in r.unimpl.most_common(): print('  %5d  %s' % (v, k))
    bad = sum(len(f.bad) for f in r.funcs.values() if f is not None)
    if bad: print('undecodable spots reached:', bad)


if __name__ == '__main__':
    main()

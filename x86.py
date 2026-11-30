"""16-bit x86 (8086..386, 16-bit code segments) instruction decoder."""

R16 = ['ax', 'cx', 'dx', 'bx', 'sp', 'bp', 'si', 'di']
R8 = ['al', 'cl', 'dl', 'bl', 'ah', 'ch', 'dh', 'bh']
R32 = ['e' + r for r in R16]
SEG = ['es', 'cs', 'ss', 'ds', 'fs', 'gs']
ALU = ['add', 'or', 'adc', 'sbb', 'and', 'sub', 'xor', 'cmp']
SHF = ['rol', 'ror', 'rcl', 'rcr', 'shl', 'shr', 'shl', 'sar']
CC = ['o', 'no', 'b', 'ae', 'z', 'nz', 'be', 'a', 's', 'ns', 'p', 'np', 'l', 'ge', 'le', 'g']
SIZENAME = {8: 'byte', 16: 'word', 32: 'dword', 48: 'fword', 0: '', 64: 'qword', 80: 'tbyte'}


class Operand:
    def __init__(s, kind, **kw):
        s.kind = kind
        s.__dict__.update(kw)

    def __repr__(s):
        if s.kind == 'reg': return s.name
        if s.kind == 'imm': return '0x%X' % s.val
        if s.kind == 'rel': return '0x%04X' % s.val
        if s.kind == 'far': return '%04X:%04X' % (s.seg, s.off)
        parts = list(s.base)
        if s.disp or not parts: parts.append('0x%X' % s.disp)
        return '%s ptr %s:[%s]' % (SIZENAME[s.size], s.seg, '+'.join(parts))


def reg(n, size):
    return Operand('reg', name={8: R8, 16: R16, 32: R32}[size][n], size=size, sreg=False)


def sreg(n):
    if n > 5: raise DecodeError('bad sreg')
    return Operand('reg', name=SEG[n], size=16, sreg=True)


def imm(v, size):
    return Operand('imm', val=v & ((1 << size) - 1), size=size)


class DecodeError(Exception):
    pass


class Insn:
    def __repr__(s):
        return '%04X: %s%s %s' % (s.ip, (s.rep + ' ') if s.rep else '', s.op, ', '.join(map(repr, s.ops)))


def decode(code, ip):
    I = Insn(); I.ip = ip; I.rep = None; I.segov = None; I.ops = []; I.lock = False
    p = ip; osz = 16; asz = 16

    def u8():
        nonlocal p
        if p >= len(code): raise DecodeError('eof')
        v = code[p]; p += 1
        return v

    def u16():
        nonlocal p
        if p + 2 > len(code): raise DecodeError('eof')
        v = code[p] | code[p+1] << 8; p += 2
        return v

    def u32():
        lo = u16()
        return lo | u16() << 16

    def s8():
        v = u8()
        return v - 256 if v & 0x80 else v

    def uv():
        return u16() if osz == 16 else u32()

    while True:
        b = u8()
        if b == 0x26: I.segov = 'es'
        elif b == 0x2E: I.segov = 'cs'
        elif b == 0x36: I.segov = 'ss'
        elif b == 0x3E: I.segov = 'ds'
        elif b == 0x64: I.segov = 'fs'
        elif b == 0x65: I.segov = 'gs'
        elif b == 0x66: osz = 32
        elif b == 0x67: asz = 32
        elif b == 0xF0: I.lock = True
        elif b == 0xF2: I.rep = 'repne'
        elif b == 0xF3: I.rep = 'rep'
        else: break
        if p - ip > 8: raise DecodeError('prefixes')
    I.osz = osz; I.asz = asz
    modrm = None

    def getmodrm():
        nonlocal modrm
        if modrm is None: modrm = u8()
        return modrm

    def rm(size):
        m = getmodrm(); mod = m >> 6; r = m & 7
        if mod == 3:
            return reg(r, size if size in (8, 16, 32) else 16)
        if asz == 16:
            base = [['bx', 'si'], ['bx', 'di'], ['bp', 'si'], ['bp', 'di'], ['si'], ['di'], ['bp'], ['bx']][r]
            disp = 0
            if mod == 0 and r == 6: base = []; disp = u16()
            elif mod == 1: disp = s8() & 0xFFFF
            elif mod == 2: disp = u16()
            dseg = 'ss' if 'bp' in base else 'ds'
            return Operand('mem', size=size, seg=I.segov or dseg, base=base, disp=disp, asz=16)
        base = []; dseg = 'ds'; disp = 0
        if r == 4:
            sib = u8(); sc = sib >> 6; ix = (sib >> 3) & 7; bs = sib & 7
            if bs == 5 and mod == 0:
                disp = None
            else:
                base.append(R32[bs])
                if bs in (4, 5): dseg = 'ss'
            if ix != 4: base.append(R32[ix] + ('*%d' % (1 << sc) if sc else ''))
            if disp is None: disp = u32()
        elif r == 5 and mod == 0:
            disp = u32()
        else:
            base.append(R32[r])
            if r == 5: dseg = 'ss'
        if mod == 1: disp = s8() & 0xFFFFFFFF
        elif mod == 2: disp = u32()
        return Operand('mem', size=size, seg=I.segov or dseg, base=base, disp=disp, asz=32)

    def regf(size):
        return reg((getmodrm() >> 3) & 7, size)

    def sub():
        return (getmodrm() >> 3) & 7

    def set(op, *ops):
        I.op = op; I.ops = list(ops)

    def rel(d):
        return Operand('rel', val=(p + d) & 0xFFFF)

    if b < 0x40 and (b & 7) < 6:
        op = ALU[b >> 3]; f = b & 7
        if f == 0: e = rm(8); set(op, e, regf(8))
        elif f == 1: e = rm(osz); set(op, e, regf(osz))
        elif f == 2: e = rm(8); set(op, regf(8), e)
        elif f == 3: e = rm(osz); set(op, regf(osz), e)
        elif f == 4: set(op, reg(0, 8), imm(u8(), 8))
        else: set(op, reg(0, osz), imm(uv(), osz))
    elif b in (0x06, 0x0E, 0x16, 0x1E): set('push', sreg(b >> 3))
    elif b in (0x07, 0x17, 0x1F): set('pop', sreg(b >> 3))
    elif b == 0x27: set('daa')
    elif b == 0x2F: set('das')
    elif b == 0x37: set('aaa')
    elif b == 0x3F: set('aas')
    elif 0x40 <= b < 0x48: set('inc', reg(b & 7, osz))
    elif 0x48 <= b < 0x50: set('dec', reg(b & 7, osz))
    elif 0x50 <= b < 0x58: set('push', reg(b & 7, osz))
    elif 0x58 <= b < 0x60: set('pop', reg(b & 7, osz))
    elif b == 0x60: set('pusha')
    elif b == 0x61: set('popa')
    elif b == 0x68: set('push', imm(uv(), osz))
    elif b == 0x69: e = rm(osz); r = regf(osz); set('imul3', r, e, imm(uv(), osz))
    elif b == 0x6A: set('push', imm(s8(), osz))
    elif b == 0x6B: e = rm(osz); r = regf(osz); set('imul3', r, e, imm(s8(), osz))
    elif 0x70 <= b < 0x80: d = s8(); set('j' + CC[b & 15], rel(d))
    elif b in (0x80, 0x82): e = rm(8); set(ALU[sub()], e, imm(u8(), 8))
    elif b == 0x81: e = rm(osz); set(ALU[sub()], e, imm(uv(), osz))
    elif b == 0x83: e = rm(osz); set(ALU[sub()], e, imm(s8(), osz))
    elif b == 0x84: e = rm(8); set('test', e, regf(8))
    elif b == 0x85: e = rm(osz); set('test', e, regf(osz))
    elif b == 0x86: e = rm(8); set('xchg', e, regf(8))
    elif b == 0x87: e = rm(osz); set('xchg', e, regf(osz))
    elif b == 0x88: e = rm(8); set('mov', e, regf(8))
    elif b == 0x89: e = rm(osz); set('mov', e, regf(osz))
    elif b == 0x8A: e = rm(8); set('mov', regf(8), e)
    elif b == 0x8B: e = rm(osz); set('mov', regf(osz), e)
    elif b == 0x8C: e = rm(16); set('mov', e, sreg(sub()))
    elif b == 0x8D:
        e = rm(osz)
        if e.kind != 'mem': raise DecodeError('lea reg')
        set('lea', regf(osz), e)
    elif b == 0x8E: e = rm(16); set('mov', sreg(sub()), e)
    elif b == 0x8F: e = rm(osz); set('pop', e)
    elif b == 0x90: set('nop')
    elif 0x91 <= b < 0x98: set('xchg', reg(0, osz), reg(b & 7, osz))
    elif b == 0x98: set('cbw' if osz == 16 else 'cwde')
    elif b == 0x99: set('cwd' if osz == 16 else 'cdq')
    elif b == 0x9A: o = uv(); s = u16(); set('callf', Operand('far', seg=s, off=o))
    elif b == 0x9B: set('fwait')
    elif b == 0x9C: set('pushf')
    elif b == 0x9D: set('popf')
    elif b == 0x9E: set('sahf')
    elif b == 0x9F: set('lahf')
    elif 0xA0 <= b <= 0xA3:
        size = 8 if not b & 1 else osz
        d = u16() if asz == 16 else u32()
        m = Operand('mem', size=size, seg=I.segov or 'ds', base=[], disp=d, asz=asz)
        a = reg(0, size)
        if b < 0xA2: set('mov', a, m)
        else: set('mov', m, a)
    elif b in (0xA4, 0xA5, 0xA6, 0xA7, 0xAA, 0xAB, 0xAC, 0xAD, 0xAE, 0xAF, 0x6C, 0x6D, 0x6E, 0x6F):
        nm = {0xA4: 'movs', 0xA6: 'cmps', 0xAA: 'stos', 0xAC: 'lods', 0xAE: 'scas', 0x6C: 'ins', 0x6E: 'outs'}[b & 0xFE]
        set(nm); I.size = osz if b & 1 else 8
    elif b == 0xA8: set('test', reg(0, 8), imm(u8(), 8))
    elif b == 0xA9: set('test', reg(0, osz), imm(uv(), osz))
    elif 0xB0 <= b < 0xB8: set('mov', reg(b & 7, 8), imm(u8(), 8))
    elif 0xB8 <= b < 0xC0: set('mov', reg(b & 7, osz), imm(uv(), osz))
    elif b == 0xC0: e = rm(8); set(SHF[sub()], e, imm(u8(), 8))
    elif b == 0xC1: e = rm(osz); set(SHF[sub()], e, imm(u8(), 8))
    elif b == 0xC2: set('ret', imm(u16(), 16))
    elif b == 0xC3: set('ret')
    elif b in (0xC4, 0xC5):
        e = rm(osz)
        if e.kind != 'mem': raise DecodeError('les reg')
        set('les' if b == 0xC4 else 'lds', regf(osz), e)
    elif b == 0xC6: e = rm(8); set('mov', e, imm(u8(), 8))
    elif b == 0xC7: e = rm(osz); set('mov', e, imm(uv(), osz))
    elif b == 0xC8: a = u16(); l = u8(); set('enter', imm(a, 16), imm(l, 8))
    elif b == 0xC9: set('leave')
    elif b == 0xCA: set('retf', imm(u16(), 16))
    elif b == 0xCB: set('retf')
    elif b == 0xCC: set('int', imm(3, 8))
    elif b == 0xCD: set('int', imm(u8(), 8))
    elif b == 0xCE: set('into')
    elif b == 0xCF: set('iret')
    elif b == 0xD0: e = rm(8); set(SHF[sub()], e, imm(1, 8))
    elif b == 0xD1: e = rm(osz); set(SHF[sub()], e, imm(1, 8))
    elif b == 0xD2: e = rm(8); set(SHF[sub()], e, reg(1, 8))
    elif b == 0xD3: e = rm(osz); set(SHF[sub()], e, reg(1, 8))
    elif b == 0xD4: set('aam', imm(u8(), 8))
    elif b == 0xD5: set('aad', imm(u8(), 8))
    elif b == 0xD7: set('xlat')
    elif 0xD8 <= b <= 0xDF:
        e = rm(0); set('fpu'); I.fop = b; I.modrm = modrm
        if e.kind == 'mem': I.ops = [e]
    elif b in (0xE0, 0xE1, 0xE2, 0xE3):
        d = s8(); set(['loopne', 'loope', 'loop', 'jcxz'][b - 0xE0], rel(d))
    elif b in (0xE4, 0xE5): set('in', reg(0, 8 if b == 0xE4 else osz), imm(u8(), 8))
    elif b in (0xE6, 0xE7): set('out', imm(u8(), 8), reg(0, 8 if b == 0xE6 else osz))
    elif b == 0xE8: d = u16(); set('call', rel(d))
    elif b == 0xE9: d = u16(); set('jmp', rel(d))
    elif b == 0xEA: o = uv(); s = u16(); set('jmpf', Operand('far', seg=s, off=o))
    elif b == 0xEB: d = s8(); set('jmp', rel(d))
    elif b in (0xEC, 0xED): set('in', reg(0, 8 if b == 0xEC else osz), reg(2, 16))
    elif b in (0xEE, 0xEF): set('out', reg(2, 16), reg(0, 8 if b == 0xEE else osz))
    elif b == 0xF4: set('hlt')
    elif b == 0xF5: set('cmc')
    elif b in (0xF6, 0xF7):
        size = 8 if b == 0xF6 else osz
        e = rm(size); k = sub()
        if k < 2: set('test', e, imm(u8() if size == 8 else uv(), size))
        else: set(['', '', 'not', 'neg', 'mul', 'imul', 'div', 'idiv'][k], e)
    elif b == 0xF8: set('clc')
    elif b == 0xF9: set('stc')
    elif b == 0xFA: set('cli')
    elif b == 0xFB: set('sti')
    elif b == 0xFC: set('cld')
    elif b == 0xFD: set('std')
    elif b == 0xFE:
        e = rm(8); k = sub()
        if k > 1: raise DecodeError('FE /%d' % k)
        set(['inc', 'dec'][k], e)
    elif b == 0xFF:
        k = sub()
        if k == 7: raise DecodeError('FF /7')
        if k in (3, 5):
            e = rm(32 if osz == 16 else 48)
            if e.kind != 'mem': raise DecodeError('far indirect reg')
        else:
            e = rm(osz)
        set(['inc', 'dec', 'calli', 'callfi', 'jmpi', 'jmpfi', 'push'][k], e)
    elif b == 0x0F:
        c = u8()
        if c == 0x00:
            e = rm(16); k = sub()
            if k not in (4, 5): raise DecodeError('0F00 /%d' % k)
            set('verr' if k == 4 else 'verw', e)
        elif c in (0x02, 0x03): e = rm(16); set('lar' if c == 2 else 'lsl', regf(osz), e)
        elif 0x80 <= c < 0x90: d = uv(); set('j' + CC[c & 15], rel(d))
        elif 0x90 <= c < 0xA0: e = rm(8); set('set' + CC[c & 15], e)
        elif c == 0xA0: set('push', sreg(4))
        elif c == 0xA1: set('pop', sreg(4))
        elif c == 0xA8: set('push', sreg(5))
        elif c == 0xA9: set('pop', sreg(5))
        elif c in (0xA4, 0xAC): e = rm(osz); r = regf(osz); set('shld' if c == 0xA4 else 'shrd', e, r, imm(u8(), 8))
        elif c in (0xA5, 0xAD): e = rm(osz); set('shld' if c == 0xA5 else 'shrd', e, regf(osz), reg(1, 8))
        elif c == 0xAF: e = rm(osz); set('imul2', regf(osz), e)
        elif c in (0xB6, 0xBE): e = rm(8); set('movzx' if c == 0xB6 else 'movsx', regf(osz), e)
        elif c in (0xB7, 0xBF): e = rm(16); set('movzx' if c == 0xB7 else 'movsx', regf(osz), e)
        elif c in (0xA3, 0xAB, 0xB3, 0xBB):
            e = rm(osz); set({0xA3: 'bt', 0xAB: 'bts', 0xB3: 'btr', 0xBB: 'btc'}[c], e, regf(osz))
        elif c == 0xBA:
            e = rm(osz); k = sub()
            if k < 4: raise DecodeError('0FBA')
            set(['bt', 'bts', 'btr', 'btc'][k - 4], e, imm(u8(), 8))
        elif c in (0xBC, 0xBD): e = rm(osz); set('bsf' if c == 0xBC else 'bsr', regf(osz), e)
        elif c in (0xB2, 0xB4, 0xB5):
            e = rm(osz); set({0xB2: 'lss', 0xB4: 'lfs', 0xB5: 'lgs'}[c], regf(osz), e)
        else: raise DecodeError('0F %02X' % c)
    else:
        raise DecodeError('opcode %02X' % b)
    I.size_bytes = p - ip; I.next = p & 0xFFFF
    return I

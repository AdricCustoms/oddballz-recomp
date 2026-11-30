"""Reads a breed behaviour script (SCP): header, 1043 action records, and the bytecode of each action's scripts."""
import struct, sys
def load(path):
    return load_bytes(open(path, 'rb').read())

def load_bytes(d):
    i = d.index(b'\0') + 1
    a, b, c, n = struct.unpack_from('<4H', d, i)
    recs = []
    for k in range(n):
        cnt, frm, to, typ, x, flag, off, hi = struct.unpack_from('<8H', d, i + 8 + 16 * k)
        recs.append(dict(i=k, cnt=cnt, frm=frm, to=to, typ=chr(typ) if 32 <= typ < 127 else typ, x=x, flag=flag, off=off | hi << 16))
    code0 = i + 8 + 16 * n
    code = struct.unpack_from('<%dH' % ((len(d) - code0 - 4) // 2), d, code0 + 4)
    for r in recs:
        p = r['off']; scripts = []
        for s in range(r['cnt']):
            ln = code[p]; scripts.append(code[p + 1:p + ln]); p += ln
        r['scripts'] = scripts; r['len'] = p - r['off']
    return (a, b, c, n), recs, code
if __name__ == '__main__':
    hdr, recs, code = load(sys.argv[1])
    print('header', hdr, 'code words', len(code), 'ends at', recs[-1]['off'] + recs[-1]['len'])
    for r in recs[int(sys.argv[2]):int(sys.argv[3])]:
        print(r['i'], r['cnt'], r['frm'], '->', r['to'], r['typ'], r['x'], r['flag'], 'off', r['off'], 'words', r['len'], 'first', r['scripts'][0][:10] if r['scripts'] else None)

"""Quick disassembly: python -I dis.py <ne file> [seg off count]"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from ne import NE
from x86 import decode, DecodeError

n = NE(sys.argv[1])
if len(sys.argv) < 3:
    print('entry', n.cs, hex(n.ip), 'ss:sp', n.ss, hex(n.sp), 'autodata', n.autodata, 'heap', n.heap, 'stack', n.stack)
    for s in n.segs[1:]:
        print(' seg', s.idx, 'data' if s.is_data else 'code', hex(s.filelen), hex(s.size), 'relocs', len(s.relocs))
    for i, im in enumerate(n.imports): print(' imp', i, im)
    print(' entries', n.entries)
    seg, ip, cnt = n.cs, n.ip, 80
else:
    seg, ip, cnt = int(sys.argv[2]), int(sys.argv[3], 16), int(sys.argv[4])
c = bytes(n.segs[seg].data)
for k in range(cnt):
    try:
        i = decode(c, ip)
    except DecodeError as e:
        print('%04X: ?? %s' % (ip, e)); break
    print(i, '  ; reloc' if any(a in n.segs[seg].reloc_at for a in range(ip, i.next)) else '')
    ip = i.next

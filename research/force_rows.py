"""Research helper: make a breed's decision table send some events to one reaction, every time.
    python -I force_rows.py <breed folder> <reaction> <event,event,...> <work folder>
Writes a manifest for ODDLAUNCHER_APPLY (both the .ODD SDB and the .ODX RDB copies)."""
import sys, os, re
sys.path.append(os.path.dirname(os.path.abspath(__file__)))
sys.path.append(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))    # the project folder (resdump.py)
import transplant as T
from resdump import load

folder, reaction, events, work = sys.argv[1], int(sys.argv[2]), (list(range(0, 198)) if sys.argv[3] == 'all' else [int(x) for x in sys.argv[3].split(',')]), sys.argv[4]
os.makedirs(work, exist_ok=True)
odd, odx = T.files(folder)
code = [n for (t, n) in load(odd)[1] if t == 'TAG'][0]
man = []
for p, typ in ((odd, 'SDB'), (odx, 'RDB')):
    if not p or (typ, code) not in load(p)[1]: continue
    lines = T.text_of(T.res_bytes(p, typ, code)).split('\n'); seen = set()
    for i, l in enumerate(lines):
        parts = l.split()
        if len(parts) == 11 and re.match(r'^-?\d+$', parts[0]) and int(parts[0]) in events:
            ev = int(parts[0]); seen.add(ev)
            lines[i] = '\t' + '  '.join(f'{x:4d}' for x in [ev, 100, reaction, 100, 100, -1, 0, 100, -1, 0, 100])
    for ev in events:
        if ev not in seen:
            lines.insert(3, '\t' + '  '.join(f'{x:4d}' for x in [ev, 100, reaction, 100, 100, -1, 0, 100, -1, 0, 100]))
    f = os.path.join(work, f'{os.path.basename(p)}.{typ}.bin')
    open(f, 'wb').write('\r\n'.join(lines).encode('latin1') + b'\0')
    man.append('\t'.join(['replace', p, typ, code, f]))
open(os.path.join(work, 'manifest.txt'), 'w').write('\n'.join(man) + '\n')
print('forced events', events, '->', reaction, 'in', [os.path.basename(m.split('\t')[1]) for m in man])

"""Research only: logs entry arguments of the action-playing functions in segment 14.
   python -I probe14.py on | off"""
import re, sys, shutil, os
P = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'out_game', 'Seg14.cs')
FUNCS = ['F14_6D3C', 'F14_6A63', 'F14_7034', 'F14_3C18', 'F14_4F79']
if sys.argv[1] == 'off':
    shutil.copy(P + '.orig', P); os.remove(P + '.orig'); print('restored'); sys.exit()
if not os.path.exists(P + '.orig'): shutil.copy(P, P + '.orig')
s = open(P + '.orig', encoding='utf-8').read()
n = 0
for f in FUNCS:
    pat = 'public static void ' + f + '()\n    {\n'
    pat_crlf = pat.replace('\n', '\r\n')
    line = '        Host.Log($"ACT ' + f + ' from {r16(ss, sp + 2):X4}:{r16(ss, sp):X4} obj {r16(ss, sp + 6):X4}:{r16(ss, sp + 4):X4} args {(short)r16(ss, sp + 8)} {(short)r16(ss, sp + 10)} {(short)r16(ss, sp + 12)} {(short)r16(ss, sp + 14)} {(short)r16(ss, sp + 16)}");\n'
    if pat_crlf in s: s = s.replace(pat_crlf, pat_crlf + line.replace('\n', '\r\n'), 1); n += 1
    elif pat in s: s = s.replace(pat, pat + line, 1); n += 1
open(P, 'w', encoding='utf-8', newline='').write(s)
print('instrumented', n, 'of', len(FUNCS))

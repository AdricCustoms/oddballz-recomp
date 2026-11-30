"""Research only: adds call/return logging to every function of segment 37 (the pet's decision tables).
   python -I probe37.py on    (keeps Seg37.cs.orig)     python -I probe37.py off   (restores it)"""
import re, sys, shutil, os
P = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'out_game', 'Seg37.cs')
if sys.argv[1] == 'off':
    shutil.copy(P + '.orig', P); os.remove(P + '.orig'); print('restored'); sys.exit()
if not os.path.exists(P + '.orig'): shutil.copy(P, P + '.orig')
s = open(P + '.orig', encoding='utf-8').read()
s = re.sub(r'(public static void (F37_[0-9A-F]+)\(\)\r?\n\s*\{\r?\n)',
           lambda m: m.group(1) + '        Host.Log($"S37 >' + m.group(2) + ' from {r16(ss, sp + 2):X4}:{r16(ss, sp):X4} args {r16(ss, sp + 4):X4} {r16(ss, sp + 6):X4} {r16(ss, sp + 8):X4} {r16(ss, sp + 10):X4} {r16(ss, sp + 12):X4} {r16(ss, sp + 14):X4} {r16(ss, sp + 16):X4}");\n',
           s)
n = s.count('ra = pop32(); return; // retf')
s = s.replace('ra = pop32(); return; // retf', '{ Host.Log($"S37 <ret ax {ax:X4} dx {dx:X4}"); ra = pop32(); return; } // retf')
open(P, 'w', encoding='utf-8').write(s)
print('instrumented', s.count('S37 >'), 'functions,', n, 'returns')

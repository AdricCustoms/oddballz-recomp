"""Research prototype: give one breed another breed's special tricks.

    python -I transplant.py <target folder> <donor folder> <new breed name> <work folder>

Writes changed resource blobs and a manifest into <work folder>; the launcher applies them
(ODDLAUNCHER_APPLY=<work folder>\\manifest.txt). What moves from donor to target:
  * script actions 962-1003 (the breed-specific block), plus any other action they call that differs
    between the two breeds; sound numbers are re-pointed by file name (missing sounds are appended to the
    target's sound list and their WAVs copied in)
  * the costume props (Add Ball groups 15+) with their bands and textures, replacing the target's own
    (prop dial n = 40 + group, so group numbers are kept)
  * decision-table rows that lead to breed-specific reactions (250, 282-301)
"""
import sys, os, re, struct
sys.path.append(os.path.dirname(os.path.abspath(__file__)))
sys.path.append(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))    # the project folder (resdump.py)
import scp, scpcode
from resdump import load

FIRST_ADDED = 67                      # first added ball index (same skeleton for every breed)
REGION = list(range(962, 983)) + list(range(984, 1004))
# skeleton parent chain for body balls a breed may leave out (ears -> head, tail -> butt, soles -> ankles...)
FALLBACK = {9: 8, 8: 24, 11: 10, 10: 24, 48: 47, 47: 46, 46: 45, 45: 44, 44: 43, 43: 3,
            41: 0, 42: 1, 4: 6, 5: 6, 7: 24, 29: 24, 30: 24, 31: 24, 55: 24, 56: 55,
            63: 24, 64: 24, 65: 24, 66: 24}
SPECIAL_REACTIONS = {250} | set(range(282, 302))

def files(folder):
    stem = os.path.basename(os.path.normpath(folder))
    odd = [f for f in os.listdir(folder) if f.upper() == stem.upper() + '.ODD'][0]
    odx = [f for f in os.listdir(folder) if f.upper() == stem.upper() + '.ODX']
    return os.path.join(folder, odd), (os.path.join(folder, odx[0]) if odx else None)

def res_bytes(path, typ, name):
    d, res = load(path)
    o, l = res[(typ, name)]
    return d[o:o + l]

def text_of(b): return b.rstrip(b'\0').decode('latin1').replace('\r\n', '\n')

# ---------------------------------------------------------------- breed text (LNZ)
def sections(text):
    """[(name or None, [lines])] in order."""
    out = [(None, [])]
    for line in text.split('\n'):
        m = re.match(r'^\[(.+)\]\s*$', line)
        if m: out.append((m.group(1), [line]))
        else: out[-1][1].append(line)
    return out

def nums(line):
    body = line.split(';')[0].split('//')[0]
    return [int(x) for x in re.findall(r'-?\d+', body)]

def is_row(line): return re.match(r'^\s*-?\d', line) is not None

def add_ball_rows(secs):
    for name, lines in secs:
        if name and name.lower() == 'add ball':
            return [l for l in lines[1:] if is_row(l)]
    return []

def texture_list(secs):
    for name, lines in secs:
        if name and name.lower() == 'texture list':
            return [l.split()[0:2] for l in lines[1:] if l.strip() and not l.strip().startswith(';')]
    return []

def transplant_lnz(tt, dt):
    ts, ds = sections(tt), sections(dt)
    trows, drows = add_ball_rows(ts), add_ball_rows(ds)
    tv = [nums(r) for r in trows]; dv = [nums(r) for r in drows]
    # target: drop costume props (group >= 15) and anything hanging off them
    keep = [i for i, v in enumerate(tv) if v[12] < 15]
    changed = True
    while changed:
        changed = False
        ks = set(keep)
        for i in list(keep):
            b = tv[i][0]
            if b >= FIRST_ADDED and (b - FIRST_ADDED) not in ks: keep.remove(i); changed = True
    tmap = {FIRST_ADDED + old: FIRST_ADDED + new for new, old in enumerate(keep)}
    # donor costume props, appended after the kept ones
    take = [j for j, v in enumerate(dv) if v[12] >= 15]
    dmap = {FIRST_ADDED + old: FIRST_ADDED + len(keep) + new for new, old in enumerate(take)}
    # textures: donor texture numbers -> target list (appending what is missing)
    ttex = texture_list(ts); dtex = texture_list(ds); newtex = []
    def tex(n):
        if n < 0 or n >= len(dtex): return n
        want = [dtex[n][0].lower(), dtex[n][1]]
        for k, t in enumerate(ttex + newtex):
            if [t[0].lower(), t[1]] == want: return k
        newtex.append(dtex[n]); return len(ttex) + len(newtex) - 1
    out_rows = []
    for i in keep:
        v = tv[i][:]; v[0] = tmap.get(v[0], v[0]); out_rows.append(v)
    omitted = {v[0] for n, ls in ts if n and n.lower() == 'omissions' for v in (nums(l) for l in ls[1:] if is_row(l)) if v}
    repinned = []
    for j in take:
        v = dv[j][:]
        if v[0] >= FIRST_ADDED:
            if v[0] not in dmap: continue          # hangs off a donor ball we did not take
            v[0] = dmap[v[0]]
        elif v[0] in omitted:
            # the target leaves this body ball out: pin the prop to the nearest body part it does have
            b = v[0]
            while b in omitted and b in FALLBACK: b = FALLBACK[b]
            if b in omitted: b = 24
            repinned.append((FIRST_ADDED + len(out_rows), v[0], b)); v[0] = b
        if len(v) > 13: v[13] = tex(v[13])
        out_rows.append(v)
    # bands
    def line_rows(secs):
        for name, lines in secs:
            if name and name.lower() == 'linez': return [nums(l) for l in lines[1:] if is_row(l)]
        return []
    tl, dl = line_rows(ts), line_rows(ds)
    out_lines = []
    removed = {FIRST_ADDED + i for i in range(len(tv)) if i not in keep}
    for v in tl:
        if v[0] in removed or v[1] in removed: continue
        v = v[:]; v[0] = tmap.get(v[0], v[0]); v[1] = tmap.get(v[1], v[1]); out_lines.append(v)
    for v in dl:
        a, b = v[0], v[1]
        if (a in dmap or b in dmap) and (a in dmap or a < FIRST_ADDED) and (b in dmap or b < FIRST_ADDED):
            v = v[:]; v[0] = dmap.get(a, a); v[1] = dmap.get(b, b); out_lines.append(v)
    # write back
    res = []
    for name, lines in ts:
        low = (name or '').lower()
        if low == 'add ball':
            res.append(lines[0]); res += [l for l in lines[1:] if not is_row(l) and l.strip().startswith(';')][:3]
            res += [',\t'.join(str(x) for x in v) for v in out_rows]; res.append('')     # the game reads comma-separated rows
        elif low == 'linez':
            res.append(lines[0]); res += [',\t'.join(str(x) for x in v) for v in out_lines]; res.append('')
        elif low == 'texture list':
            res += lines[:1] + [l for l in lines[1:] if l.strip()] + [f'{t[0]}        {t[1]}' for t in newtex] + ['']
        else:
            res += lines
    info = dict(kept=len(keep), removed=len(tv) - len(keep), props=len(take), groups=sorted({dv[j][12] for j in take}),
                bands=len(out_lines) - (len(tl) - sum(1 for v in tl if v[0] in removed or v[1] in removed)), textures=newtex,
                repinned=repinned)
    return '\n'.join(res), info

# ---------------------------------------------------------------- script (SCP)
def write_scp(path_bytes, recs):
    d = path_bytes; i = d.index(b'\0') + 1
    hdr = d[:i] + struct.pack('<4H', *struct.unpack_from('<4H', d, i))
    code = []; table = b''
    for r in recs:
        off = len(code)
        for s in r['scripts']: code.append(len(s) + 1); code += list(s)
        table += struct.pack('<6HI', r['cnt'], r['frm'], r['to'], ord(r['typ']) if isinstance(r['typ'], str) else r['typ'], r['x'], r['flag'], off)
    return hdr + table + struct.pack('<I', len(code)) + struct.pack('<%dH' % len(code), *code)

def main():
    target, donor, name, work = sys.argv[1:5]
    os.makedirs(work, exist_ok=True)
    t_odd, t_odx = files(target); d_odd, d_odx = files(donor)
    tcode = [n for (t, n) in load(t_odd)[1] if t == 'TAG'][0]
    dcode = [n for (t, n) in load(d_odd)[1] if t == 'TAG'][0]
    manifest = []; report = []
    def put(op, path, typ, rname, data):
        f = os.path.join(work, f'{os.path.basename(path)}.{typ}.{rname}.bin')
        open(f, 'wb').write(data); manifest.append('\t'.join([op, path, typ, rname, f]))

    # sound lists
    def sound_list(odd, odx, code):
        for p in (odd, odx):
            if p and (('TXT', code + '_SND') in load(p)[1]): return text_of(res_bytes(p, 'TXT', code + '_SND')).split('\n')
    tsnd = sound_list(t_odd, t_odx, tcode); dsnd = sound_list(d_odd, d_odx, dcode)
    head_t = 1; tnames = [s.strip().upper() for s in tsnd[head_t:]]
    while tnames and not tnames[-1]: tnames.pop(); tsnd.pop()
    dnames = [s.strip().upper() for s in dsnd[1:]]
    added_sounds = []
    def sound(n):
        want = dnames[n]
        if want in tnames: return tnames.index(want)
        tnames.append(want); tsnd.append(dsnd[1 + n].strip()); added_sounds.append(want); return len(tnames) - 1

    # script
    tb = res_bytes(t_odd, 'SCP', tcode); db = res_bytes(d_odd, 'SCP', dcode)
    th, trecs, _ = scp.load_bytes(tb); dh, drecs, _ = scp.load_bytes(db)
    def same(a): return (trecs[a]['scripts'], trecs[a]['frm'], trecs[a]['to']) == (drecs[a]['scripts'], drecs[a]['frm'], drecs[a]['to'])
    copy = set(REGION); todo = list(REGION); extra = []
    while todo:
        a = todo.pop()
        for s in drecs[a]['scripts']:
            for kind, v, pos in scpcode.parse(s):
                if kind == 'a' and 0 <= v < len(drecs) and v not in copy and not same(v):
                    copy.add(v); todo.append(v); extra.append(v)
    for a in sorted(copy):
        r = dict(drecs[a]); new_scripts = []
        for s in r['scripts']:
            s = list(s)
            for kind, v, pos in scpcode.parse(s):
                if kind == 'd': s[pos] = sound(v)
            new_scripts.append(tuple(s))
        r['scripts'] = new_scripts; trecs[a] = r
    put('replace', t_odd, 'SCP', tcode, write_scp(tb, trecs))
    report.append(f'script: copied {len(copy)} actions ({len(REGION)} from the breed block, plus {sorted(extra)})')

    # sound list + WAVs
    if added_sounds:
        txt = ('\r\n'.join(tsnd) + '\r\n').encode('latin1') + b'\0'
        for p in (t_odd, t_odx):
            if p and ('TXT', tcode + '_SND') in load(p)[1]: put('replace', p, 'TXT', tcode + '_SND', txt)
        for s in added_sounds:
            wav = os.path.splitext(os.path.basename(s.replace('\\', '/')))[0].upper()
            src = next((p for p in (d_odd, d_odx) if p and ('WAV', wav) in load(p)[1]), None)
            if src is None: report.append(f'  sound {wav}: not in the donor files (left to the shared sound files)'); continue
            put('add', t_odx or t_odd, 'WAV', wav, res_bytes(src, 'WAV', wav))
        report.append(f'sounds added: {", ".join(os.path.basename(s) for s in added_sounds)}')

    # breed text: props
    tl = text_of(res_bytes(t_odd, 'LNZ', tcode)); dl = text_of(res_bytes(d_odd, 'LNZ', dcode))
    newl, info = transplant_lnz(tl, dl)
    put('replace', t_odd, 'LNZ', tcode, (newl.replace('\n', '\r\n')).encode('latin1') + b'\0')
    report.append(f'props: removed {info["removed"]} target costume balls, added {info["props"]} donor balls in groups {info["groups"]}, {info["bands"]} bands, textures {info["textures"]}')
    if info['repinned']: report.append('props re-pinned (body ball the target leaves out -> nearest it has): ' + ', '.join(f'ball {n}: {a}->{b}' for n, a, b in info['repinned']))

    # decision table
    def table_rows(b):
        rows = {}
        for line in text_of(b).split('\n'):
            p = line.split()
            if len(p) == 11 and re.match(r'^-?\d+$', p[0]): rows[int(p[0])] = line
        return rows
    for p, typ in ((t_odd, 'SDB'), (t_odx, 'RDB')):
        if not p or (typ, tcode) not in load(p)[1]: continue
        tt = text_of(res_bytes(p, typ, tcode))
        dsrc = next(x for x, ty in ((d_odx, 'RDB'), (d_odd, 'SDB')) if x and (ty, dcode) in load(x)[1])
        drows = table_rows(res_bytes(dsrc, 'RDB' if dsrc == d_odx else 'SDB', dcode))
        changed = []
        out = []
        for line in tt.split('\n'):
            parts = line.split()
            if len(parts) == 11 and re.match(r'^-?\d+$', parts[0]):
                ev = int(parts[0]); reacts = {int(parts[2]), int(parts[5]), int(parts[8])}
                dline = drows.get(ev)
                dreacts = {int(x) for x in dline.split()[2::3][:3]} if dline else set()
                if (reacts | dreacts) & SPECIAL_REACTIONS:
                    if dline: line = dline
                    else:
                        v = [int(x) for x in parts]
                        for k in (2, 5, 8):
                            if v[k] in SPECIAL_REACTIONS: v[k] = -1; v[k + 1] = 0
                        line = '\t' + '  '.join(f'{x:4d}' for x in v)
                    changed.append(ev)
            out.append(line)
        # donor rows with specials for events the target table does not list
        have = {int(l.split()[0]) for l in out if len(l.split()) == 11 and re.match(r'^-?\d+$', l.split()[0])}
        for ev, dline in sorted(drows.items()):
            if ev not in have and {int(x) for x in dline.split()[2::3][:3]} & SPECIAL_REACTIONS:
                out.insert(len(out) - 1 if out and not out[-1].strip() else len(out), dline); changed.append(ev)
        put('replace', p, typ, tcode, ('\r\n'.join(out)).encode('latin1') + b'\0')
        report.append(f'decision table {typ}: events {sorted(set(changed))} now use the donor rows')

    # name
    tag = text_of(res_bytes(t_odd, 'TAG', tcode)).split('\n'); tag[0] = name
    put('replace', t_odd, 'TAG', tcode, '\r\n'.join(tag).encode('latin1') + b'\0')

    open(os.path.join(work, 'manifest.txt'), 'w').write('\n'.join(manifest) + '\n')
    open(os.path.join(work, 'report.txt'), 'w').write('\n'.join(report) + '\n')
    print('\n'.join(report))

if __name__ == '__main__':
    main()

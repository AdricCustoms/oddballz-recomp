"""Contact sheet of all frames of a breed's egg sprite (FLH/FLM), with names."""
import sys, struct, os
sys.path.append(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))    # the project folder (resdump.py)
from resdump import load
from PIL import Image, ImageDraw

odd, out = sys.argv[1], sys.argv[2]
d, res = load(odd)
code = [n for (t, n) in res if t == 'TAG'][0]
ho, hl = res[('FLH', code)]; mo, ml = res[('FLM', code)]
h = d[ho:ho + hl]; m = d[mo:mo + ml]
n = 1
while 4 + 40 * n + 40 <= len(h) and struct.unpack_from('<h', h, 4 + 40 * n + 12)[0] > 0: n += 1
n += 1
recs = [struct.unpack_from('<hhIhhhh', h, 4 + 40 * k) + (h[4 + 40 * k + 0x18:4 + 40 * k + 40].split(b'\0')[0].decode('latin1'),) for k in range(n)]
# palette from the game's skeleton palette file is not handy here; use the WAD's? just use a grey ramp + known colours via the breed's own? use a fixed 256 palette from a BMP texture
pal = Image.open(os.path.join(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'), 'game', 'ART', 'TEXTURES', 'COW2.BMP')).getpalette(); pal = pal + [255, 0, 255] * 256
cells = []
for k in range(n - 1):
    a, b, off, l, t, r, bt, name = recs[k]
    w, hh = r - l, bt - t
    nxt = recs[k + 1][2]
    stride = (w + 3) & ~3
    img = Image.new('RGB', (max(w, 1), max(hh, 1)), (60, 60, 60))
    if w > 0 and hh > 0:
        for y in range(hh):
            row = m[nxt + y * stride: nxt + y * stride + w]
            for x, c in enumerate(row):
                if c != 0xE1: img.putpixel((x, y), tuple(pal[c * 3:c * 3 + 3]))
    cells.append((k, name, a, b, l, t, w, hh, img))
    print(k, name, a, b, off, l, t, r, bt)
cw, ch = 130, 150
cols = 10
sheet = Image.new('RGB', (cw * cols, ch * ((len(cells) + cols - 1) // cols)), (30, 20, 50))
dr = ImageDraw.Draw(sheet)
for i, (k, name, a, b, l, t, w, hh, img) in enumerate(cells):
    x, y = (i % cols) * cw, (i // cols) * ch
    s = min(1.0, 110 / max(img.width, 1), 120 / max(img.height, 1))
    sheet.paste(img.resize((max(1, int(img.width * s)), max(1, int(img.height * s)))), (x + 5, y + 5))
    dr.text((x + 3, y + 132), f'{k} {name} {w}x{hh}', fill=(255, 255, 255))
sheet.save(out)

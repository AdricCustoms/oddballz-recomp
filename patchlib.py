"""Tiny helper for scripted source edits: patch(path, old, new) fails loudly BEFORE touching the file."""
import io
def patch(p, old, new, count=1):
    s = io.open(p, encoding='utf-8').read()
    if s.count(old) < 1: raise SystemExit('patch target not found in %s: %r' % (p, old[:60]))
    s = s.replace(old, new) if count == 0 else s.replace(old, new, count)
    data = s.encode('utf-8')
    with open(p, 'wb') as f: f.write(data)

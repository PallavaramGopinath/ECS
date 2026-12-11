#!/usr/bin/env python3
"""Convert img/src/shot-*.png (3x screenshots) to img/shot-*.jpg for the brochure.
JPEG quality 92 with no chroma subsampling (4:4:4) keeps small UI text crisp.
Run: python3 docs/brochure/tools/to-jpeg.py   (re-converts only changed files)"""
import os, sys
from PIL import Image
here = os.path.dirname(os.path.abspath(__file__))
src = os.path.join(here, '..', 'img', 'src')
dst = os.path.join(here, '..', 'img')
for name in sorted(os.listdir(src)):
    if not name.endswith('.png'):
        continue
    s = os.path.join(src, name)
    d = os.path.join(dst, name[:-4] + '.jpg')
    if os.path.exists(d) and os.path.getmtime(d) >= os.path.getmtime(s) and '--all' not in sys.argv:
        continue
    im = Image.open(s).convert('RGB')
    im.save(d, 'JPEG', quality=92, subsampling=0, optimize=True, dpi=(300, 300))
    print(f'{name} -> {os.path.basename(d)} {im.size[0]}x{im.size[1]}')

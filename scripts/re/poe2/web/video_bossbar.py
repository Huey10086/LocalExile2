"""Read a boss's life bar off gameplay footage: time, fill fraction, as CSV.

    python scripts/re/poe2/web/video_bossbar.py <video> <out.csv> <x0> <x1> <y0> <y1> [--fps 5] [--ffmpeg PATH]

Footage is REFERENCE, not authority (Agents/docs/poe2-boss-fights-web.md, "Footage"): it shows what GGG's server did on
the patch it was recorded on. The videos live under data/web/youtube/ (git-ignored, fetched by hand with yt-dlp).

The bar is given as its inner rectangle in full-frame pixels: x0..x1 the empty-to-full span, y0..y1 a few rows of the
bar ABOVE the boss's name (the name is drawn over the middle rows and breaks the red run). To find them, crop a frame's
top-centre with ffmpeg and look: at 1920x1080 with the default UI the span is 596..1325 and the rows 46..49.

A sample is the length of the red run that starts at the bar's left end, over the span. No red at the left end: 0 when
the span is the black of an empty bar, an empty value when there is no bar (cutscene, bar hidden).
"""
import argparse
import shutil
import subprocess

import numpy as np

ap = argparse.ArgumentParser()
ap.add_argument('video')
ap.add_argument('out')
ap.add_argument('rect', nargs=4, type=int, metavar=('x0', 'x1', 'y0', 'y1'))
ap.add_argument('--fps', type=float, default=5.0)
ap.add_argument('--ffmpeg', default=shutil.which('ffmpeg') or 'ffmpeg')
a = ap.parse_args()
x0, x1, y0, y1 = a.rect
w, h = x1 - x0, y1 - y0 + 1


def run_from_left(col):
    """The end of the run of True that starts within 3 % of the left end, allowing gaps of 3; 0 when there is none."""
    hits = np.nonzero(col)[0]
    if len(hits) < 3 or hits[0] > len(col) * 0.03:
        return 0
    end = hits[0]
    for i in hits[1:]:
        if i - end > 4:
            break
        end = i
    return end + 1


# RGB before the crop: on the video's 4:2:0 picture ffmpeg rounds an odd crop to even and the frame size is off.
cmd = [a.ffmpeg, '-v', 'error', '-i', a.video, '-vf', f'fps={a.fps},format=rgb24,crop={w}:{h}:{x0}:{y0}',
       '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-']
p = subprocess.Popen(cmd, stdout=subprocess.PIPE, stdin=subprocess.DEVNULL)
n = w * h * 3
with open(a.out, 'w') as o:
    o.write('t,fill\n')
    i = 0
    while True:
        b = p.stdout.read(n)
        if len(b) < n:
            break
        f = np.frombuffer(b, np.uint8).reshape(h, w, 3).astype(np.int16)
        r, g, bl = f[..., 0], f[..., 1], f[..., 2]
        red = (r > 70) & (r > 2.2 * g) & (r > 2.2 * bl)
        end = run_from_left(red.sum(axis=0) * 2 >= h)  # a column is filled when half of its rows are red
        if end:
            o.write(f'{i / a.fps:.2f},{end / w:.3f}\n')
        else:
            empty = (f.max(axis=2) < 40).mean() > 0.9
            o.write(f'{i / a.fps:.2f},{"0.000" if empty else ""}\n')
        i += 1

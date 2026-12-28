"""Find when each chat line (the green text of a boss's speech) appears in gameplay footage.

    python scripts/re/poe2/web/video_chat.py <video> <outprefix> <x> <y> <w> <h> [--fps 4] [--ffmpeg PATH]

Footage is REFERENCE, not authority (Agents/docs/poe2-boss-fights-web.md, "Footage"). The chat box is the rectangle
x y w h in full-frame pixels (at 1920x1080 with the default UI: 40 640 900 140; it must hold the newest line, which is
the lowest).

A change of the lowest green text line is an event. Writes <outprefix>_N.png, each the crops of that line for 24
events stacked top to bottom (22 px per event), and prints the events' times in the same order, so the n-th 22 px
band of a sheet is the line shown at the n-th time. The lines are read by eye. Expect repeats: a line is found again
when the picture behind it changes a lot, so only the first time of a run of the same line is its start.
"""
import argparse
import shutil
import subprocess

import numpy as np
from PIL import Image

LINE = 22
PER_SHEET = 24

ap = argparse.ArgumentParser()
ap.add_argument('video')
ap.add_argument('prefix')
ap.add_argument('rect', nargs=4, type=int, metavar=('x', 'y', 'w', 'h'))
ap.add_argument('--fps', type=float, default=4.0)
ap.add_argument('--ffmpeg', default=shutil.which('ffmpeg') or 'ffmpeg')
a = ap.parse_args()
x, y, w, h = a.rect

# RGB before the crop: on the video's 4:2:0 picture ffmpeg rounds an odd crop to even and the frame size is off.
cmd = [a.ffmpeg, '-v', 'error', '-i', a.video, '-vf', f'fps={a.fps},format=rgb24,crop={w}:{h}:{x}:{y}',
       '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-']
p = subprocess.Popen(cmd, stdout=subprocess.PIPE, stdin=subprocess.DEVNULL)
n = w * h * 3
prev = None
events = []  # [time, crop, green pixels]
current = None
i = 0
while True:
    b = p.stdout.read(n)
    if len(b) < n:
        break
    f = np.frombuffer(b, np.uint8).reshape(h, w, 3)
    r, g, bl = (f[..., c].astype(np.int16) for c in range(3))
    green = (g > 120) & (g > 1.6 * r) & (g > 1.6 * bl)
    rows = np.nonzero(green.sum(axis=1) > 3)[0]
    t = i / a.fps
    i += 1
    if len(rows) == 0:
        prev = None
        continue
    bottom = rows[-1]
    top = max(0, bottom - LINE + 1)
    pad = LINE - (bottom + 1 - top)
    sig = np.vstack([np.zeros((pad, w), bool), green[top:bottom + 1]])
    if prev is None or (sig & prev).sum() < 0.7 * max(sig.sum(), prev.sum()):
        current = [t, None, 0]
        events.append(current)
    if sig.sum() > current[2]:  # the line fades in: keep its fullest crop
        current[1] = np.vstack([np.zeros((pad, w, 3), np.uint8), f[top:bottom + 1]])
        current[2] = int(sig.sum())
    prev = sig

events = [e for e in events if e[2] > 60]
for k in range(0, len(events), PER_SHEET):
    part = events[k:k + PER_SHEET]
    name = f'{a.prefix}_{k // PER_SHEET}.png'
    Image.fromarray(np.vstack([e[1] for e in part])).save(name)
    print(f'{name}:', ' '.join(f'{e[0]:.2f}' for e in part))

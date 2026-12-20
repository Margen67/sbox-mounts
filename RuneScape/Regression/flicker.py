"""Report candidate depth conflicts after compensating for the two yaw offsets."""
import argparse
import collections
import json
import math
import subprocess
from pathlib import Path

parser = argparse.ArgumentParser()
parser.add_argument("directory", type=Path)
parser.add_argument("--quiet", action="store_true")
parser.add_argument("--ignore", type=Path, help="JSON object mapping view numbers to [left,top,right,bottom] rectangles")
options = parser.parse_args()
ignore = json.loads(options.ignore.read_text()) if options.ignore else {}
views = json.loads(Path(__file__).with_name("views.json").read_text())
width, height, focal = 768, 576, 512


def frame(index, offset):
    data = subprocess.check_output(["ffmpeg", "-loglevel", "error", "-i",
                                    str(options.directory / f"sample{index}_{offset}.png"),
                                    "-pix_fmt", "gray", "-f", "rawvideo", "-"])
    if len(data) != width*height:
        raise ValueError("Unexpected capture dimensions")
    return data


def scan(index, pitch):
    # A fixed eye and pure yaw permit reprojection without a depth buffer.
    center = frame(index, 0)
    lo, hi = frame(index, -1), frame(index, 1)
    c, s = math.cos(pitch), math.sin(pitch)
    angle = math.pi / 1024
    counts = collections.Counter()
    for y in range(6,height-6,2):
        v = (y-height/2)/focal
        for x in range(6,width-6,2):
            u = (x-width/2)/focal
            # First derivative of the perspective divide for a world-up turn.
            dx = round((c-v*s+c*u*u)*angle*focal)
            dy = round((s+v*c)*u*angle*focal)
            i = y*width+x
            shift = dy*width+dx
            if abs(center[i]-lo[i-shift])<28 or abs(center[i]-hi[i+shift])<28:
                continue
            if any(l<=x<r and t<=y<b for l,t,r,b in ignore.get(str(index),[])):
                continue
            counts[x//32,y//32] += 1
    return counts.most_common(1)


failed = False
for index, row in enumerate(views):
    score = scan(index, round(row[3]*2048/360)*math.pi/1024)
    if not score:
        continue
    (x,y), count = score[0]
    if count >= 32:
        failed = True
    elif options.quiet:
        continue
    print(f"View {index}, block ({32*x},{32*y}): {count}/256 inconsistent samples")
raise SystemExit(int(failed))

# make_icon.py - draws the app icon as a multi-size .ico (and a PNG preview):
#   python3 scripts/make_icon.py <out folder>   -> DicomTiltCorrector.ico, DicomTiltCorrector.png
# then copy the .ico to src/DicomTiltCorrector.App/app.ico. Needs Pillow.
# The picture: a stack of tilted CT slices (faint) and the same stack made level (white).
import sys, math
from PIL import Image, ImageDraw

OUT = sys.argv[1] if len(sys.argv) > 1 else "."
SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]

def draw(S):
    small = S <= 24
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    grad = Image.new("RGBA", (S, S))
    gd = ImageDraw.Draw(grad)
    top, bottom = (32, 160, 170), (14, 100, 120)
    for y in range(S):
        t = y / (S - 1)
        gd.line([(0, y), (S, y)], fill=tuple(int(top[i] + (bottom[i] - top[i]) * t) for i in range(3)) + (255,))
    mask = Image.new("L", (S, S), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, S - 1, S - 1], int(S * 0.22), fill=255)
    img.paste(grad, (0, 0), mask)
    faint = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    fd = ImageDraw.Draw(faint)

    n = 2 if small else 3
    w = max(1, int(S * (0.10 if small else 0.065)))
    cx, cy, half = S * 0.5, S * 0.5, S * 0.30
    gap = S * (0.22 if small else 0.17)
    tilt = math.radians(-22)
    for k in range(n):
        off = (k - (n - 1) / 2) * gap
        # tilted slice (faint)
        dx, dy = half * math.cos(tilt), half * math.sin(tilt)
        fd.line([(cx - dx, cy + off - dy), (cx + dx, cy + off + dy)], fill=(255, 255, 255, 80), width=w)
    img = Image.alpha_composite(img, faint)
    d = ImageDraw.Draw(img)
    for k in range(n):
        off = (k - (n - 1) / 2) * gap
        # level slice (white)
        d.line([(cx - half, cy + off), (cx + half, cy + off)], fill=(255, 255, 255, 255), width=w)
    return img

imgs = [draw(s) for s in SIZES]
imgs[-1].save(f"{OUT}/DicomTiltCorrector.png")
imgs[-1].save(f"{OUT}/DicomTiltCorrector.ico", sizes=[(s, s) for s in SIZES], append_images=imgs[:-1])
print("written", OUT)

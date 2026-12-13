"""Draws the MagicMouseWin icon (assets/MagicMouseWin.ico + a 256 px PNG).

Original artwork: a white mouse with scroll arrows on a blue tile. Each size is
drawn separately (8x supersampled) so small sizes stay crisp: below 32 px the
details are simplified. Run: python3 tools/make-icon.py
"""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]
TOP, BOTTOM = (86, 150, 255), (64, 60, 220)     # tile gradient
ACCENT = (70, 98, 238)                           # arrows on the mouse
OUT = Path(__file__).resolve().parent.parent / "assets"


def tile(n: int) -> Image.Image:
    """Rounded square with a diagonal gradient."""
    grad = Image.new("RGBA", (n, n))
    px = grad.load()
    for y in range(n):
        for x in range(n):
            t = (x + y) / (2 * (n - 1))
            px[x, y] = tuple(round(a + (b - a) * t) for a, b in zip(TOP, BOTTOM)) + (255,)
    mask = Image.new("L", (n, n), 0)
    m = n * 0.04
    ImageDraw.Draw(mask).rounded_rectangle([m, m, n - 1 - m, n - 1 - m], radius=n * 0.22, fill=255)
    out = Image.new("RGBA", (n, n), (0, 0, 0, 0))
    out.paste(grad, (0, 0), mask)
    return out


def draw(size: int) -> Image.Image:
    ss = 8
    n = size * ss
    img = tile(n)

    # Mouse body: a tall rounded capsule, slightly above centre.
    w, h = n * (0.42 if size < 32 else 0.38), n * (0.66 if size < 32 else 0.62)
    cx, cy = n / 2, n * 0.5
    box = [cx - w / 2, cy - h / 2, cx + w / 2, cy + h / 2]

    if size >= 32:  # soft shadow
        shadow = Image.new("RGBA", (n, n), (0, 0, 0, 0))
        off = n * 0.025
        ImageDraw.Draw(shadow).rounded_rectangle(
            [box[0], box[1] + off, box[2], box[3] + off], radius=w / 2, fill=(20, 20, 90, 110))
        img.alpha_composite(shadow.filter(ImageFilter.GaussianBlur(n * 0.03)))

    d = ImageDraw.Draw(img)
    d.rounded_rectangle(box, radius=w / 2, fill=(255, 255, 255, 255))

    if size <= 20:  # too small for arrows: a short scroll-wheel bar instead
        bw, bh = max(w * 0.16, ss * 2), h * 0.26
        top = cy - h * 0.34
        d.rounded_rectangle([cx - bw / 2, top, cx + bw / 2, top + bh], radius=bw / 2, fill=ACCENT)
        return img.resize((size, size), Image.LANCZOS)

    # Scroll arrows (up and down chevrons) in the upper half of the mouse.
    stroke = max(n * (0.055 if size < 32 else 0.04), ss * 1.6)
    aw = w * (0.30 if size < 32 else 0.26)       # half width of a chevron
    ah = aw * 0.62                               # chevron height
    ay = cy - h * 0.12                           # centre between the two chevrons
    gap = h * (0.10 if size < 32 else 0.085)
    up = [(cx - aw, ay - gap), (cx, ay - gap - ah), (cx + aw, ay - gap)]
    down = [(cx - aw, ay + gap), (cx, ay + gap + ah), (cx + aw, ay + gap)]
    for pts in (up, down):
        d.line(pts, fill=ACCENT, width=round(stroke), joint="curve")
        r = stroke / 2
        for x, y in (pts[0], pts[2]):
            d.ellipse([x - r, y - r, x + r, y + r], fill=ACCENT)

    return img.resize((size, size), Image.LANCZOS)


def main():
    OUT.mkdir(exist_ok=True)
    images = [draw(s) for s in SIZES]
    big = images[-1]
    big.save(OUT / "MagicMouseWin-256.png")
    big.save(OUT / "MagicMouseWin.ico", sizes=[(s, s) for s in SIZES], append_images=images[:-1])
    # Preview sheet (not shipped).
    sheet = Image.new("RGBA", (sum(SIZES) + 10 * len(SIZES), 256), (240, 240, 240, 255))
    x = 0
    for im in images:
        sheet.alpha_composite(im, (x, 0))
        x += im.width + 10
    preview_dir = OUT.parent / "out"
    preview_dir.mkdir(exist_ok=True)
    sheet.save(preview_dir / "icon-sheet.png")


if __name__ == "__main__":
    main()

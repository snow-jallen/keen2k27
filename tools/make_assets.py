"""Build the game's textures and sky straight from the downloaded concept images.

usage: py -3.13 -I make_assets.py <dir with the source jpegs> <project assets dir>
"""
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageEnhance, ImageFilter

src = Path(sys.argv[1])
out = Path(sys.argv[2])
(out / "textures").mkdir(parents=True, exist_ok=True)

K = 1.0559  # the 16:9 sources were measured on a 2576-wide preview


def load(name):
    return Image.open(src / f"{name}.jpeg").convert("RGB")


def crop(img, box, scale=K):
    return img.crop(tuple(int(round(v * scale)) for v in box))


def flatten(img, sigma):
    """Remove large-scale lighting so the texture repeats without obvious bands."""
    a = np.asarray(img).astype(np.float32)
    low = np.asarray(img.filter(ImageFilter.GaussianBlur(sigma))).astype(np.float32)
    a = a - low + low.reshape(-1, 3).mean(axis=0)
    return Image.fromarray(np.clip(a, 0, 255).astype(np.uint8))


def tileable(img, edge=0.3):
    """Cross-fade with a half-offset copy so the edges wrap seamlessly."""
    a = np.asarray(img).astype(np.float32)
    h, w = a.shape[:2]
    rolled = np.roll(a, (h // 2, w // 2), axis=(0, 1))
    ex = np.minimum(np.arange(w), np.arange(w)[::-1]) / (w * edge)
    ey = np.minimum(np.arange(h), np.arange(h)[::-1]) / (h * edge)
    m = np.clip(np.minimum.outer(ey, ex), 0, 1)
    m = (m * m * (3 - 2 * m))[..., None]
    return Image.fromarray(np.clip(a * m + rolled * (1 - m), 0, 255).astype(np.uint8))


def texture(img, size, sigma_frac=0.12, sat=1.1, contrast=1.05):
    img = img.resize(size, Image.LANCZOS)
    img = flatten(img, max(size) * sigma_frac)
    img = ImageEnhance.Color(img).enhance(sat)
    img = ImageEnhance.Contrast(img).enhance(contrast)
    return tileable(img)


gameplay = load("gameplay")
scene = load("rocket_scene")

# --- surfaces ----------------------------------------------------------------------------
texture(crop(gameplay, (1905, 1010, 2185, 1300)), (1024, 1024)).save(out / "textures/rock.png")
texture(crop(scene, (0, 320, 270, 600)), (1024, 1024)).save(out / "textures/cliff.png")
texture(crop(scene, (2330, 240, 2576, 560)), (1024, 1024)).save(out / "textures/mesa.png")
# The ground patch is seen at a grazing angle, so stretch it back out vertically.
texture(crop(gameplay, (0, 1010, 420, 1160)), (1024, 640), sigma_frac=0.2, sat=1.15).save(out / "textures/ground.png")
texture(crop(gameplay, (745, 1030, 870, 1200)), (512, 512), sigma_frac=0.25, sat=1.2).save(out / "textures/acid.png")
texture(crop(scene, (1432, 784, 1528, 850)), (512, 512), sigma_frac=0.3).save(out / "textures/rust.png")

# The metal deck: straighten the top of the platform in the gameplay shot into a square.
quad = (1245, 1050, 1585, 1150, 1722, 1010, 1450, 945)  # UL, LL, LR, UR in source pixels
deck = gameplay.transform((512, 512), Image.QUAD, quad, Image.BICUBIC)
ImageEnhance.Contrast(deck).enhance(1.05).save(out / "textures/deck.png")

# --- sky panorama ------------------------------------------------------------------------
W, H = 4096, 2048
hz = H // 2

# Vertical colour ramp sampled from the scene's own sky, extended down to a warm horizon glow.
ramp_src = np.asarray(crop(scene, (1120, 0, 1450, 330))).astype(np.float32).mean(axis=1)
horizon = np.array([214, 150, 128], np.float32)
below = np.array([96, 54, 44], np.float32)
sky = np.zeros((H, W, 3), np.float32)
for y in range(H):
    elev = (hz - y) / hz * 90.0
    if elev >= 14:
        t = (90 - elev) / (90 - 14)
        c = ramp_src[min(int(t * (len(ramp_src) - 1)), len(ramp_src) - 1)]
    elif elev >= 0:
        t = 1 - elev / 14
        c = ramp_src[-1] * (1 - t) + horizon * t
    else:
        t = min(-elev / 8, 1)
        c = horizon * (1 - t) + below * t
    sky[y] = c

# Stars and nebula: high-pass the scene's top band and tile it over the upper sky.
band = crop(scene, (0, 0, 2576, 128))
b = np.asarray(band).astype(np.float32)
bl = np.asarray(band.filter(ImageFilter.GaussianBlur(5))).astype(np.float32)
stars = Image.fromarray(np.clip(b - bl, 0, 255).astype(np.uint8))
sh = stars.height * W // stars.width
stars = np.asarray(stars.resize((W, sh), Image.LANCZOS)).astype(np.float32)
neb = np.asarray(band.filter(ImageFilter.GaussianBlur(18)).resize((W, sh), Image.LANCZOS)).astype(np.float32)
neb = neb - neb.reshape(-1, 3).mean(axis=0)
y, flip = 0, False
while y < hz:
    s = stars[::-1] if flip else stars
    n = neb[::-1] if flip else neb
    rows = min(sh, hz - y)
    fade = np.clip((hz - (y + np.arange(rows))) / (hz * 0.75), 0, 1)[:, None, None]
    sky[y:y + rows] += (s[:rows] * 1.6 + n[:rows] * 0.8) * fade
    y += sh
    flip = not flip


def find_disc(img, box):
    """Locate a bright grey moon in a region (source pixels): returns centre and radius."""
    a = np.asarray(img.crop(box)).astype(np.float32)
    lum = a.mean(axis=2)
    sat = a.max(axis=2) - a.min(axis=2)
    ys, xs = np.nonzero((lum > 120) & (sat < 45))
    left, right = np.percentile(xs, 0.5), np.percentile(xs, 99.5)
    r = (right - left) / 2
    cy = np.percentile(ys, 0.5) + r
    return int(box[0] + (left + right) / 2), int(box[1] + cy), int(r * 0.98)


def moon_from(img, cx, cy, r, mirror_fill=False):
    """Cut a moon disc out; optionally rebuild a lower part hidden behind warm rock."""
    a = np.asarray(img.crop((cx - r, cy - r, cx + r, cy + r))).astype(np.float32)
    yy, xx = np.mgrid[0:2 * r, 0:2 * r]
    if mirror_fill:
        # In the scene a mesa covers the right side from just above the centre and the
        # bottom from a little below it. Replace that part with the disc rotated 180 degrees.
        # The upper half of the disc is clean apart from a strip just above the centre on
        # the right: fill that from the rows above it, then mirror the upper half downwards.
        n = 2 * r - 1
        strip = (yy >= r - 30) & (yy < r) & (xx > r)
        w = np.clip((xx - r) / 30.0, 0, 1)[..., None]
        a = np.where(strip[..., None], a * (1 - w) + a[(2 * (r - 30) - yy).clip(0, n), xx] * w, a)
        a = np.where((yy >= r)[..., None], a[n - yy, xx], a)
    d = np.sqrt((xx - r + 0.5) ** 2 + (yy - r + 0.5) ** 2) / r
    return a, np.clip((1.0 - d) / 0.04, 0, 1)


def paste_moon(a, alpha, u, elev, scale):
    size = int(a.shape[0] * scale)
    a2 = np.asarray(Image.fromarray(a.clip(0, 255).astype(np.uint8)).resize((size, size), Image.LANCZOS)).astype(np.float32)
    al_img = Image.fromarray((alpha * 255).astype(np.uint8)).resize((size, size), Image.LANCZOS)
    al = (np.asarray(al_img).astype(np.float32) / 255.0)[..., None]
    pad = size // 2
    cx, cy = int(u * W), int(hz - elev / 90 * hz)
    y0, x0 = cy - size // 2, cx - size // 2
    region = sky[y0:y0 + size, x0:x0 + size]
    region[:] = region * (1 - al) + a2 * al
    glow_img = Image.new("L", (size + 2 * pad, size + 2 * pad))
    glow_img.paste(al_img, (pad, pad))
    glow = (np.asarray(glow_img.filter(ImageFilter.GaussianBlur(size * 0.12))).astype(np.float32) / 255.0)[..., None]
    gr = sky[y0 - pad:y0 + size + pad, x0 - pad:x0 + size + pad]
    inner = np.zeros_like(glow)
    inner[pad:pad + size, pad:pad + size] = al
    gr[:] += glow * (1 - inner) * np.array([70, 62, 80], np.float32)


big = (1966, 374, 146)  # measured by eye: the lower right is behind a mesa
small = find_disc(scene, (1680, 160, 1820, 270))
print("big moon", big, "small moon", small)
ma, mal = moon_from(scene, *big, mirror_fill=True)
sa, sal = moon_from(scene, *small)
paste_moon(ma, mal, 0.535, 24, 1.35)
paste_moon(sa, sal, 0.47, 34, 1.4)
paste_moon(sa, sal, 0.02, 30, 1.1)

Image.fromarray(sky.clip(0, 255).astype(np.uint8)).save(out / "textures/sky.png")
print("done")

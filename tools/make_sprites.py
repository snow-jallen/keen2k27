"""Cut the 2D sprites and parallax backgrounds out of the concept images.

Usage:  py -I tools/make_sprites.py <dir with gameplay.jpeg, rocket_scene.jpeg> <assets dir>

Writes assets/sprites/*.png, assets/bg/*.png and assets/textures/rock2d.png. Needs Pillow, numpy and scipy.
Only props, pickups and scenery are cut out; the characters are drawn in code.
"""
import os
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter
from scipy import ndimage as ndi

K = 2720 / 2576  # display coords (as measured) -> original pixels


def crop(im, box):
    return im.crop(tuple(int(v * K) for v in box))


def cutout(im, box, thresh, seed=(0.5, 0.5), grow=1, feather=1.2, poly=None):
    """Separate an object from the painted background around it.

    The background palette is k-means of the crop's border; anything far enough
    from it, connected to the seed point, is the object. `poly` (normalised
    coordinates) replaces the colour test with a hand-drawn outline."""
    cr = np.asarray(crop(im, box)).astype(np.float32)
    h, w, _ = cr.shape
    if poly is not None:
        m = Image.new('L', (w, h), 0)
        ImageDraw.Draw(m).polygon([(x * w, y * h) for x, y in poly], fill=255)
        keep = np.asarray(m) > 0
    else:
        border = np.concatenate([cr[0], cr[-1], cr[:, 0], cr[:, -1]])
        rng = np.random.default_rng(1)
        cent = border[rng.choice(len(border), 6, replace=False)]
        for _ in range(12):
            lab = ((border[:, None] - cent[None]) ** 2).sum(-1).argmin(1)
            for i in range(len(cent)):
                if (lab == i).any():
                    cent[i] = border[lab == i].mean(0)
        dist = np.sqrt(((cr[:, :, None] - cent[None, None]) ** 2).sum(-1)).min(-1)
        fg = ndi.binary_opening(dist > thresh, iterations=1)
        lab, n = ndi.label(fg)
        sid = lab[int(seed[1] * h), int(seed[0] * w)]
        if sid == 0:
            sizes = ndi.sum(fg, lab, range(1, n + 1))
            sid = 1 + int(np.argmax(sizes))
        keep = ndi.binary_fill_holes(ndi.binary_closing(lab == sid, iterations=3))
    if grow > 0:
        keep = ndi.binary_dilation(keep, iterations=grow)
    alpha = Image.fromarray((keep * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(feather))
    out = Image.fromarray(cr.astype(np.uint8)).convert('RGBA')
    out.putalpha(alpha)
    return out.crop(out.getbbox())


def hue_shift(img, degrees, sat=1.0):
    a = img.getchannel('A')
    hsv = np.asarray(img.convert('RGB').convert('HSV')).astype(np.int32)
    hsv[..., 0] = (hsv[..., 0] + int(degrees / 360 * 256)) % 256
    hsv[..., 1] = np.clip(hsv[..., 1] * sat, 0, 255)
    out = Image.fromarray(hsv.astype(np.uint8), 'HSV').convert('RGBA')
    out.putalpha(a)
    return out


def lollipop(candy):
    """The painted lollipop's stick is lost in the background; give it a new one."""
    w, h = candy.size
    out = Image.new('RGBA', (w, int(h * 1.7)), (0, 0, 0, 0))
    d = ImageDraw.Draw(out)
    cx = w // 2
    d.rounded_rectangle((cx - 4, h // 2, cx + 4, out.height - 2), 4, fill=(120, 100, 90, 255))
    d.rounded_rectangle((cx - 3, h // 2, cx + 2, out.height - 3), 3, fill=(250, 244, 230, 255))
    out.alpha_composite(candy, (0, 0))
    return out


def mirror_tile(img):
    out = Image.new(img.mode, (img.width * 2, img.height))
    out.paste(img, (0, 0))
    out.paste(img.transpose(Image.FLIP_LEFT_RIGHT), (img.width, 0))
    return out


def mirror_tile2(img):
    """2x2 mirrored tile: always seamless in both directions."""
    top = mirror_tile(img)
    out = Image.new(img.mode, (top.width, top.height * 2))
    out.paste(top, (0, 0))
    out.paste(top.transpose(Image.FLIP_TOP_BOTTOM), (0, top.height))
    return out


def heal_tile(img, patch=120, step=30, seed=7):
    """Make a texture tile without mirroring: roll it by half so the edges wrap, then
    hide the cross-shaped seam under soft patches copied from elsewhere in the image."""
    w, h = img.size
    a = np.asarray(img.convert('RGB'))
    rolled = np.roll(np.roll(a, w // 2, axis=1), h // 2, axis=0)
    out = Image.fromarray(rolled)
    rng = np.random.default_rng(seed)
    yy, xx = np.mgrid[0:patch, 0:patch]
    r = np.sqrt((xx - patch / 2) ** 2 + (yy - patch / 2) ** 2) / (patch / 2)
    mask = Image.fromarray((np.clip(1.25 - r, 0, 1) ** 1.5 * 255 / 1.25 ** 1.5).astype(np.uint8))
    points = [(w // 2 + rng.integers(-6, 7), y) for y in range(0, h + step, step)]
    points += [(x, h // 2 + rng.integers(-6, 7)) for x in range(0, w + step, step)]
    rng.shuffle(points)
    for cx, cy in points:
        sx = int(rng.integers(patch // 2, w - patch // 2))
        sy = int(rng.integers(patch // 2, h - patch // 2))
        src = img.crop((sx - patch // 2, sy - patch // 2, sx + patch // 2, sy + patch // 2))
        # Paste with wrap-around so the tile stays seamless.
        for ox in (-w, 0, w):
            for oy in (-h, 0, h):
                out.paste(src, (cx - patch // 2 + ox, cy - patch // 2 + oy), mask)
    return out


def fade_top(img, frac):
    """Alpha ramp so the layer melts into the sky behind it."""
    img = img.convert('RGBA')
    a = np.asarray(img.getchannel('A')).astype(np.float32)
    n = int(img.height * frac)
    ramp = np.clip(np.linspace(0, 1, n) ** 1.6, 0, 1)
    a[:n] *= ramp[:, None]
    img.putalpha(Image.fromarray(a.astype(np.uint8)))
    return img


def main(src, assets):
    game = Image.open(os.path.join(src, 'gameplay.jpeg')).convert('RGB')
    scene = Image.open(os.path.join(src, 'rocket_scene.jpeg')).convert('RGB')
    sp = os.path.join(assets, 'sprites')
    bg = os.path.join(assets, 'bg')
    os.makedirs(sp, exist_ok=True)
    os.makedirs(bg, exist_ok=True)

    def save(img, folder, name):
        img.save(os.path.join(folder, name + '.png'))
        print('wrote', name, img.size)

    save(cutout(game, (2200, 390, 2490, 700), 55, seed=(0.4, 0.4)), sp, 'crystal_purple')
    save(cutout(game, (1680, 35, 1800, 195), 55), sp, 'crystal_blue')
    save(cutout(game, (1090, 250, 1175, 375), 55), sp, 'crystal_pink')
    card = cutout(game, (1940, 545, 2050, 660), 70)
    save(card, sp, 'key_green')
    save(hue_shift(card, -115, 1.1), sp, 'key_red')
    save(hue_shift(card, -60, 1.15), sp, 'key_yellow')
    save(cutout(game, (1425, 285, 1495, 365), 30), sp, 'candy_soda')
    save(lollipop(cutout(game, (1580, 285, 1655, 355), 30)), sp, 'candy_lolly')
    save(cutout(game, (1810, 390, 1910, 505), 0, grow=3, feather=1.5, poly=[
        (.39, .16), (.93, .24), (.89, .38), (.77, .68), (.56, .94), (.10, .83), (.25, .49), (.27, .40)]), sp, 'candy_choc')
    save(cutout(game, (1355, 385, 1590, 450), 0, grow=0, feather=0.8, poly=[
        (.068, .30), (.12, .245), (.42, .245), (.42, .22), (.58, .22), (.60, .245), (.92, .245), (.935, .30),
        (.93, .73), (.88, .76), (.58, .78), (.42, .78), (.12, .76), (.07, .73)]), sp, 'platform')

    # Blocky sandstone from the canyon wall at the top of the gameplay image.
    save(heal_tile(crop(game, (585, 0, 1000, 255))), os.path.join(assets, 'textures'), 'rock2d')

    # Sky: the starry upper band of the panorama made from the rocket scene.
    sky = Image.open(os.path.join(assets, 'textures', 'sky.png')).convert('RGB')
    save(sky.crop((0, 0, sky.width, int(sky.height * 0.6))).resize((2048, 614)), bg, 'sky')
    # Distant canyon with the alien spires, mirrored so it tiles sideways.
    canyon = crop(scene, (0, 200, 720, 735))
    save(fade_top(mirror_tile(canyon), 0.42), bg, 'canyon')


if __name__ == '__main__':
    main(sys.argv[1], sys.argv[2])

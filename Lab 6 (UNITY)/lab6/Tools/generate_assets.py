#!/usr/bin/env python3
"""Asset generator for X-Wing Runner (UI graphics, icons, sky, textures, sounds).

Run from the project directory:
    python3 Tools/generate_assets.py              # everything
    python3 Tools/generate_assets.py crosshair    # only Crosshair / CrosshairSmall
    python3 Tools/generate_assets.py sky          # only Nebula1..3 sky panoramas
    python3 Tools/generate_assets.py torpedo      # only Icons/Torpedo.png + Audio/Torpedo.wav
    python3 Tools/generate_assets.py brackets     # only UI/Brackets.png
Requires: numpy, Pillow.
"""
import math
import os
import wave

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Assets")
UI = os.path.join(ROOT, "Art", "UI")
ICONS = os.path.join(ROOT, "Art", "Icons")
SPACE = os.path.join(ROOT, "Art", "Space")
AUDIO = os.path.join(ROOT, "Audio")
for d in (UI, ICONS, SPACE, AUDIO):
    os.makedirs(d, exist_ok=True)

SS = 4  # supersampling
rng = np.random.default_rng(7)


def ss_canvas(w, h):
    im = Image.new("RGBA", (w * SS, h * SS), (0, 0, 0, 0))
    return im, ImageDraw.Draw(im)


def finish(im, w, h):
    return im.resize((w, h), Image.LANCZOS)


def S(v):
    return int(round(v * SS))


def chamfer_poly(x0, y0, x1, y1, c, corners=("tl", "br")):
    pts = []
    pts += [(x0 + c, y0)] if "tl" in corners else [(x0, y0)]
    if "tr" in corners:
        pts += [(x1 - c, y0), (x1, y0 + c)]
    else:
        pts += [(x1, y0)]
    if "br" in corners:
        pts += [(x1, y1 - c), (x1 - c, y1)]
    else:
        pts += [(x1, y1)]
    if "bl" in corners:
        pts += [(x0 + c, y1), (x0, y1 - c)]
    else:
        pts += [(x0, y1)]
    if "tl" in corners:
        pts += [(x0, y0 + c)]
    return [(x * SS, y * SS) for x, y in pts]


def glow(im, radius, strength):
    """Adds a glow (blurred copy underneath)."""
    a = im.split()[3].filter(ImageFilter.GaussianBlur(S(radius)))
    a = a.point(lambda v: min(255, int(v * strength)))
    g = Image.new("RGBA", im.size, (255, 255, 255, 0))
    g.putalpha(a)
    return Image.alpha_composite(g, im)


# ----------------------------------------------------------------- buttons / panels

def button():
    W, H, P, C = 256, 104, 14, 22
    # gradient fill
    fill = Image.new("RGBA", (S(W), S(H)), (0, 0, 0, 0))
    mask = Image.new("L", (S(W), S(H)), 0)
    ImageDraw.Draw(mask).polygon(chamfer_poly(P, P, W - P, H - P, C), fill=255)
    grad = np.linspace(0.34, 0.10, S(H))[:, None] * np.ones((1, S(W)))
    alpha = (np.array(mask) / 255.0 * grad * 255).astype(np.uint8)
    fill = Image.new("RGBA", (S(W), S(H)), (255, 255, 255, 0))
    fill.putalpha(Image.fromarray(alpha))

    line, d = ss_canvas(W, H)
    d.line(chamfer_poly(P, P, W - P, H - P, C) + [chamfer_poly(P, P, W - P, H - P, C)[0]], fill=(255, 255, 255, 255), width=S(2.5), joint="curve")
    # accents on the chamfered corners
    d.line([(S(P - 1), S(P + C + 4)), (S(P + C + 4), S(P - 1))], fill=(255, 255, 255, 255), width=S(6))
    d.line([(S(W - P + 1), S(H - P - C - 4)), (S(W - P - C - 4), S(H - P + 1))], fill=(255, 255, 255, 255), width=S(6))
    # tick marks in the bottom-left and top-right corners
    for i in range(3):
        x = P + 8 + i * 9
        d.rectangle([S(x), S(H - P - 10), S(x + 5), S(H - P - 6)], fill=(255, 255, 255, 230))
        x = W - P - 14 - i * 9
        d.rectangle([S(x), S(P + 6), S(x + 5), S(P + 10)], fill=(255, 255, 255, 230))
    line = glow(line, 5, 0.9)
    im = Image.alpha_composite(fill, line)
    finish(im, W, H).save(os.path.join(UI, "Button.png"))


def panel():
    W = H = 256
    P, C = 10, 34
    im, d = ss_canvas(W, H)
    poly = chamfer_poly(P, P, W - P, H - P, C)
    d.polygon(poly, fill=(8, 14, 30, 215))
    d.line(poly + [poly[0]], fill=(150, 200, 255, 150), width=S(1.5))
    # brighter corner brackets
    br = (200, 235, 255, 255)
    d.line([(S(P), S(P + C + 30)), (S(P), S(P + C)), (S(P + C), S(P)), (S(P + C + 30), S(P))], fill=br, width=S(4))
    d.line([(S(W - P), S(H - P - C - 30)), (S(W - P), S(H - P - C)), (S(W - P - C), S(H - P)), (S(W - P - C - 30), S(H - P))], fill=br, width=S(4))
    d.line([(S(W - P - 40), S(P)), (S(W - P), S(P)), (S(W - P), S(P + 40))], fill=br, width=S(3))
    d.line([(S(P), S(H - P - 40)), (S(P), S(H - P)), (S(P + 40), S(H - P))], fill=br, width=S(3))
    im = glow(im, 4, 0.5)
    finish(im, W, H).save(os.path.join(UI, "Panel.png"))


def slider():
    # slider background
    W, H = 64, 24
    im, d = ss_canvas(W, H)
    poly = chamfer_poly(2, 6, W - 2, H - 6, 6, corners=("tl", "br"))
    d.polygon(poly, fill=(255, 255, 255, 50))
    d.line(poly + [poly[0]], fill=(255, 255, 255, 140), width=S(1.5))
    finish(im, W, H).save(os.path.join(UI, "SliderBg.png"))
    # fill
    im, d = ss_canvas(W, H)
    d.polygon(chamfer_poly(2, 7, W - 2, H - 7, 5, corners=("tl", "br")), fill=(255, 255, 255, 255))
    im = glow(im, 2, 0.8)
    finish(im, W, H).save(os.path.join(UI, "SliderFill.png"))
    # handle - diamond
    W = H = 64
    im, d = ss_canvas(W, H)
    pts = [(S(32), S(8)), (S(56), S(32)), (S(32), S(56)), (S(8), S(32))]
    d.polygon(pts, fill=(255, 255, 255, 255))
    d.polygon([(S(32), S(20)), (S(44), S(32)), (S(32), S(44)), (S(20), S(32))], fill=(10, 20, 40, 255))
    im = glow(im, 4, 0.9)
    finish(im, W, H).save(os.path.join(UI, "SliderHandle.png"))
    # checkbox
    im, d = ss_canvas(W, H)
    poly = chamfer_poly(8, 8, 56, 56, 10)
    d.polygon(poly, fill=(255, 255, 255, 40))
    d.line(poly + [poly[0]], fill=(255, 255, 255, 255), width=S(3))
    im = glow(im, 3, 0.6)
    finish(im, W, H).save(os.path.join(UI, "Checkbox.png"))
    im, d = ss_canvas(W, H)
    d.line([(S(18), S(33)), (S(28), S(44)), (S(47), S(20))], fill=(255, 255, 255, 255), width=S(7), joint="curve")
    im = glow(im, 3, 0.9)
    finish(im, W, H).save(os.path.join(UI, "Checkmark.png"))


def crosshair():
    # large crosshair (far): four arcs with gaps + tick marks
    W = H = 160
    im, d = ss_canvas(W, H)
    c = 80
    for k in range(4):
        st = k * 90 + 12
        d.arc([S(c - 52), S(c - 52), S(c + 52), S(c + 52)], start=st, end=st + 66, fill=(255, 255, 255, 235), width=S(3))
    for k in range(4):
        a = k * math.pi / 2
        x0, y0 = c + math.cos(a) * 58, c + math.sin(a) * 58
        x1, y1 = c + math.cos(a) * 74, c + math.sin(a) * 74
        d.line([(S(x0), S(y0)), (S(x1), S(y1))], fill=(255, 255, 255, 255), width=S(4))
    for k in range(4):
        a = k * math.pi / 2 + math.pi / 4
        x0, y0 = c + math.cos(a) * 40, c + math.sin(a) * 40
        x1, y1 = c + math.cos(a) * 46, c + math.sin(a) * 46
        d.line([(S(x0), S(y0)), (S(x1), S(y1))], fill=(255, 255, 255, 200), width=S(2))
    im = glow(im, 3, 0.8)
    finish(im, W, H).save(os.path.join(UI, "Crosshair.png"))
    # small crosshair (near): diamond with a dot
    W = H = 96
    im, d = ss_canvas(W, H)
    c = 48
    for k in range(4):
        a = k * math.pi / 2
        p0 = (c + math.cos(a) * 26, c + math.sin(a) * 26)
        p1 = (c + math.cos(a + 0.5) * 18, c + math.sin(a + 0.5) * 18)
        p2 = (c + math.cos(a - 0.5) * 18, c + math.sin(a - 0.5) * 18)
        d.line(P(p1, p0, p2), fill=(255, 255, 255, 255), width=S(3), joint="curve")
    d.ellipse([S(c - 3), S(c - 3), S(c + 3), S(c + 3)], fill=(255, 255, 255, 255))
    im = glow(im, 2.5, 0.8)
    finish(im, W, H).save(os.path.join(UI, "CrosshairSmall.png"))


def spark():
    n = 128
    y, x = np.mgrid[0:n, 0:n]
    r = np.hypot(x - n / 2 + 0.5, y - n / 2 + 0.5) / (n / 2)
    a = np.clip(np.exp(-r * r * 5.0) * 1.0 + np.exp(-r * 14) * 0.6, 0, 1) * np.clip(1 - r, 0, 1) ** 0.5
    img = np.zeros((n, n, 4), np.uint8)
    img[..., :3] = 255
    img[..., 3] = (a * 255).astype(np.uint8)
    Image.fromarray(img).save(os.path.join(UI, "Spark.png"))


def vignette():
    """Red vignette shown when the ship is hit."""
    W, H = 256, 144
    y, x = np.mgrid[0:H, 0:W]
    dx = (x - W / 2) / (W / 2)
    dy = (y - H / 2) / (H / 2)
    r = np.sqrt(dx ** 2 * 0.8 + dy ** 2)
    a = np.clip((r - 0.55) / 0.75, 0, 1) ** 1.6
    img = np.zeros((H, W, 4), np.uint8)
    img[..., :3] = 255
    img[..., 3] = (a * 255).astype(np.uint8)
    Image.fromarray(img).save(os.path.join(UI, "Vignette.png"))


def brackets():
    """Minimalist hover frame for 9-slice (border 24px): four thin L-shaped corner brackets."""
    W = H = 128
    O, L = 4, 18          # inset from the edge, arm length (O + L stays inside the 24px border)
    im, d = ss_canvas(W, H)
    for sx, sy in ((0, 0), (1, 0), (0, 1), (1, 1)):
        x = W - O if sx else O
        y = H - O if sy else O
        dx = -L if sx else L
        dy = -L if sy else L
        d.line([(S(x + dx), S(y)), (S(x), S(y)), (S(x), S(y + dy))], fill=WHITE, width=S(2.5), joint="curve")
    im = glow(im, 1.5, 0.7)
    finish(im, W, H).save(os.path.join(UI, "Brackets.png"))


# ----------------------------------------------------------------- icons (white, 128px)

def icon(name, draw_fn, post=None):
    W = H = 128
    im, d = ss_canvas(W, H)
    draw_fn(d)
    if post is not None:
        im = post(im)
    finish(im, W, H).save(os.path.join(ICONS, name + ".png"))


WHITE = (255, 255, 255, 255)
CLEAR = (0, 0, 0, 0)


def P(*pts):
    return [(x * SS, y * SS) for x, y in pts]


def icon_play(d):
    d.polygon(P((38, 24), (104, 64), (38, 104)), fill=WHITE)


def icon_levels(d):
    for i in range(2):
        for j in range(2):
            x, y = 22 + i * 46, 22 + j * 46
            d.polygon(chamfer_poly(x, y, x + 38, y + 38, 9), fill=WHITE)


def icon_settings(d):
    c, R, r = 64, 50, 36
    pts = []
    for i in range(16):
        a = i / 16 * 2 * math.pi
        rad = R if (i % 2 == 0) else r
        for da in (-0.17, 0.17):
            pts.append((c + math.cos(a + da) * rad, c + math.sin(a + da) * rad))
    d.polygon(P(*pts), fill=WHITE)
    d.ellipse([S(c - 30), S(c - 30), S(c + 30), S(c + 30)], fill=WHITE)
    d.ellipse([S(c - 15), S(c - 15), S(c + 15), S(c + 15)], fill=CLEAR)


def icon_instructions(d):
    d.polygon(P((16, 30), (60, 24), (60, 104), (16, 108)), fill=WHITE)
    d.polygon(P((68, 24), (112, 30), (112, 108), (68, 104)), fill=WHITE)
    for k in range(4):
        y = 44 + k * 14
        d.line(P((24, y), (52, y - 3)), fill=CLEAR, width=S(4))
        d.line(P((76, y - 3), (104, y)), fill=CLEAR, width=S(4))


def icon_exit(d):
    d.arc([S(20), S(22), S(108), S(110)], start=-60, end=240, fill=WHITE, width=S(12))
    d.line(P((64, 12), (64, 62)), fill=WHITE, width=S(12))


def icon_back(d):
    d.polygon(P((16, 64), (56, 26), (56, 50), (112, 50), (112, 78), (56, 78), (56, 102)), fill=WHITE)


def icon_next(d):
    d.polygon(P((112, 64), (72, 26), (72, 50), (16, 50), (16, 78), (72, 78), (72, 102)), fill=WHITE)


def icon_pause(d):
    d.rectangle([S(32), S(24), S(56), S(104)], fill=WHITE)
    d.rectangle([S(72), S(24), S(96), S(104)], fill=WHITE)


def icon_lock(d):
    d.arc([S(36), S(14), S(92), S(76)], start=180, end=360, fill=WHITE, width=S(11))
    d.line(P((41, 45), (41, 60)), fill=WHITE, width=S(11))
    d.line(P((87, 45), (87, 60)), fill=WHITE, width=S(11))
    d.polygon(chamfer_poly(24, 56, 104, 114, 10), fill=WHITE)
    d.ellipse([S(57), S(72), S(71), S(86)], fill=CLEAR)
    d.rectangle([S(61), S(80), S(67), S(98)], fill=CLEAR)


def icon_shield(d):
    d.polygon(P((64, 10), (110, 26), (104, 74), (64, 118), (24, 74), (18, 26)), fill=WHITE)
    d.polygon(P((64, 26), (94, 36), (90, 70), (64, 99)), fill=(255, 255, 255, 110))


def icon_restart(d):
    d.arc([S(18), S(18), S(110), S(110)], start=40, end=330, fill=WHITE, width=S(12))
    d.polygon(P((94, 14), (112, 50), (74, 46)), fill=WHITE)


def icon_star(d):
    pts = []
    for i in range(10):
        a = -math.pi / 2 + i * math.pi / 5
        r = 54 if i % 2 == 0 else 22
        pts.append((64 + math.cos(a) * r, 66 + math.sin(a) * r))
    d.polygon(P(*pts), fill=WHITE)


def icon_mouse(d):
    d.rounded_rectangle([S(34), S(12), S(94), S(116)], radius=S(30), outline=WHITE, width=S(8))
    d.line(P((64, 14), (64, 52)), fill=WHITE, width=S(6))
    d.line(P((36, 52), (92, 52)), fill=WHITE, width=S(6))
    d.polygon(P((36, 50), (36, 30), (50, 16), (62, 14), (62, 50)), fill=WHITE)


def icon_asteroid(d):
    pts = [(64 + math.cos(a) * r, 64 + math.sin(a) * r) for a, r in
           zip(np.linspace(0, 2 * math.pi, 11)[:-1], [50, 42, 52, 40, 48, 54, 38, 50, 44, 52])]
    d.polygon(P(*pts), fill=WHITE)
    for cx, cy, r in ((50, 50, 10), (78, 72, 13), (52, 84, 6)):
        d.ellipse([S(cx - r), S(cy - r), S(cx + r), S(cy + r)], fill=(255, 255, 255, 90))


def icon_enemy(d):
    # enemy fighter: sphere + two hexagonal panels
    for sx in (-1, 1):
        x = 64 + sx * 44
        hexa = [(x + math.cos(a) * 14 * (1 if True else 1) * 0.6, 64 + math.sin(a) * 48)
                for a in np.linspace(0, 2 * math.pi, 7)[:-1] + math.pi / 2]
        d.polygon(P(*[(x + (px - x) * 1.2, py) for px, py in hexa]), fill=WHITE)
    d.line(P((24, 64), (104, 64)), fill=WHITE, width=S(10))
    d.ellipse([S(44), S(44), S(84), S(84)], fill=WHITE)
    d.ellipse([S(55), S(55), S(73), S(73)], fill=CLEAR)


# Torpedo axis: from the tail (bottom-left) to the nose (top-right), 45 degrees.
_TORP_C = (62.0, 66.0)                                   # centre of the body
_TORP_U = (math.sqrt(0.5), -math.sqrt(0.5))              # along the axis (towards the nose)
_TORP_V = (math.sqrt(0.5), math.sqrt(0.5))               # across the axis


def _torp(a, b):
    """Torpedo-local (along, across) -> icon coordinates."""
    return (_TORP_C[0] + a * _TORP_U[0] + b * _TORP_V[0],
            _TORP_C[1] + a * _TORP_U[1] + b * _TORP_V[1])


def icon_torpedo(d):
    # glow ring at the tail (drawn first, the body overlaps it)
    tx, ty = _torp(-40, 0)
    d.ellipse([S(tx - 15), S(ty - 15), S(tx + 15), S(ty + 15)], outline=(255, 255, 255, 150), width=S(4))
    d.ellipse([S(tx - 6), S(ty - 6), S(tx + 6), S(ty + 6)], fill=(255, 255, 255, 200))
    # body: ogive nose, straight hull, slightly narrower tail section
    body = [(48, 0)]
    for k in range(1, 7):                                 # ogive from the tip back to the hull
        t = k / 6
        body.append((48 - 18 * t, 9 * math.sin(t * math.pi / 2)))
    body += [(-26, 9), (-34, 7), (-34, -7), (-26, -9)]
    for k in range(6, 0, -1):
        t = k / 6
        body.append((48 - 18 * t, -9 * math.sin(t * math.pi / 2)))
    d.polygon(P(*[_torp(a, b) for a, b in body]), fill=WHITE)
    # swept tail fins
    for s in (-1, 1):
        fin = [(-14, 8 * s), (-36, 22 * s), (-40, 22 * s), (-34, 7 * s)]
        d.polygon(P(*[_torp(a, b) for a, b in fin]), fill=WHITE)
    # small canards behind the nose
    for s in (-1, 1):
        fin = [(20, 8 * s), (10, 15 * s), (6, 15 * s), (8, 8 * s)]
        d.polygon(P(*[_torp(a, b) for a, b in fin]), fill=WHITE)
    # cut-out band and warhead seam
    for a0 in (-18, 26):
        d.line(P(_torp(a0, -10), _torp(a0, 10)), fill=CLEAR, width=S(3))


def icons():
    for n, f in (("Play", icon_play), ("Levels", icon_levels), ("Settings", icon_settings),
                 ("Instructions", icon_instructions), ("Exit", icon_exit), ("Back", icon_back),
                 ("Next", icon_next), ("Pause", icon_pause), ("Lock", icon_lock), ("Shield", icon_shield),
                 ("Restart", icon_restart), ("Star", icon_star), ("Mouse", icon_mouse),
                 ("Asteroid", icon_asteroid), ("Enemy", icon_enemy)):
        icon(n, f)
    torpedo_icon()


def torpedo_icon():
    icon("Torpedo", icon_torpedo, post=lambda im: glow(im, 2.5, 0.6))


# ----------------------------------------------------------------- noise

def _hash3(ix, iy, iz, seed):
    h = (ix * 374761393 + iy * 668265263 + iz * 2147483647 + seed * 974711) & 0xFFFFFFFF
    h = ((h ^ (h >> 13)) * 1274126177) & 0xFFFFFFFF
    return ((h ^ (h >> 16)) & 0xFFFF) / 65535.0


def noise3(x, y, z, seed=0):
    ix, iy, iz = np.floor(x).astype(np.int64), np.floor(y).astype(np.int64), np.floor(z).astype(np.int64)
    fx, fy, fz = x - ix, y - iy, z - iz
    fx, fy, fz = [f * f * f * (f * (f * 6 - 15) + 10) for f in (fx, fy, fz)]
    res = 0
    for dx in (0, 1):
        for dy in (0, 1):
            for dz in (0, 1):
                w = (fx if dx else 1 - fx) * (fy if dy else 1 - fy) * (fz if dz else 1 - fz)
                res = res + w * _hash3(ix + dx, iy + dy, iz + dz, seed)
    return res


def fbm3(x, y, z, octaves=6, seed=0, lac=2.0, gain=0.5):
    s, a, f, norm = 0, 1.0, 1.0, 0
    for o in range(octaves):
        s = s + a * noise3(x * f, y * f, z * f, seed + o * 17)
        norm += a
        a *= gain
        f *= lac
    return s / norm


def noise2_tile(n, periods, seed):
    """Tileable 2D value noise of size n x n."""
    out = np.zeros((n, n))
    norm = 0
    a = 1.0
    for o, p in enumerate(periods):
        g = rng.random((p, p))
        x = np.arange(n) * p / n
        i0 = np.floor(x).astype(int)
        f = x - i0
        f = f * f * (3 - 2 * f)
        i1 = (i0 + 1) % p
        top = g[i0][:, i0] * (1 - f)[None, :] + g[i0][:, i1] * f[None, :]
        bot = g[i1][:, i0] * (1 - f)[None, :] + g[i1][:, i1] * f[None, :]
        v = top * (1 - f)[:, None] + bot * f[:, None]
        out += a * v
        norm += a
        a *= 0.55
    return out / norm


# ----------------------------------------------------------------- sky (equirect panorama, no stars - the shader draws them)

def nebula(name, colors, seed, band_tilt):
    W, H = 2048, 1024
    lon = (np.arange(W) + 0.5) / W * 2 * np.pi - np.pi
    lat = np.pi / 2 - (np.arange(H) + 0.5) / H * np.pi
    lon, lat = np.meshgrid(lon, lat)
    x = np.cos(lat) * np.sin(lon)
    y = np.sin(lat)
    z = np.cos(lat) * np.cos(lon)

    # galactic band around a great circle
    nrm = np.array([math.sin(band_tilt), math.cos(band_tilt), 0.3])
    nrm /= np.linalg.norm(nrm)
    dist = x * nrm[0] + y * nrm[1] + z * nrm[2]

    sc = 1.6
    n1 = fbm3(x * sc + 10, y * sc, z * sc, 7, seed)
    n2 = fbm3(x * sc * 1.7 + 3, y * sc * 1.7 + 5, z * sc * 1.7, 6, seed + 100)
    n3 = fbm3(x * 5 + 1, y * 5, z * 5 + 2, 5, seed + 200)

    band = np.exp(-(dist / 0.28) ** 2)
    mg1 = np.clip((n1 - 0.42) * 2.6, 0, 1) ** 1.8
    mg2 = np.clip((n2 - 0.48) * 3.0, 0, 1) ** 2.0
    dust = np.clip((n3 - 0.5) * 3.5, 0, 1)

    c1, c2, c3 = [np.array(c, float) / 255 for c in colors]
    img = np.zeros((H, W, 3))
    img += c1[None, None, :] * (mg1 * (0.25 + 0.9 * band))[..., None]
    img += c2[None, None, :] * (mg2 * (0.15 + 0.7 * band))[..., None]
    img += c3[None, None, :] * (band ** 2 * 0.12 * (0.2 + n2 * mg1))[..., None]
    img *= (1 - 0.7 * dust * band)[..., None]                   # dark dust lanes
    img += np.array([0.006, 0.008, 0.018])[None, None, :]        # very dark background
    img = 1 - np.exp(-img * 1.6)
    Image.fromarray((np.clip(img, 0, 1) ** (1 / 1.1) * 255).astype(np.uint8)).save(
        os.path.join(SPACE, name + ".png"))


def sky():
    nebula("Nebula1", [(40, 90, 200), (150, 60, 190), (255, 230, 200)], 1, 0.5)
    nebula("Nebula2", [(30, 160, 150), (40, 80, 190), (220, 255, 230)], 2, -0.3)
    nebula("Nebula3", [(200, 50, 40), (230, 120, 40), (255, 220, 180)], 3, 1.1)


# ----------------------------------------------------------------- textures

def rock():
    n = 512
    h = noise2_tile(n, [4, 8, 16, 32, 64, 128], 1)
    k = noise2_tile(n, [6, 12, 24], 2)
    # craters
    yy, xx = np.mgrid[0:n, 0:n]
    for _ in range(40):
        cx, cy, r = rng.random() * n, rng.random() * n, rng.uniform(6, 34)
        dx = (xx - cx + n / 2) % n - n / 2
        dy = (yy - cy + n / 2) % n - n / 2
        d = np.hypot(dx, dy) / r
        h += np.where(d < 1, -(1 - d ** 2) * 0.25, np.exp(-((d - 1.05) / 0.12) ** 2) * 0.08)
    h = (h - h.min()) / (h.max() - h.min())
    base = np.array([0.42, 0.38, 0.34])
    dark = np.array([0.20, 0.18, 0.17])
    rust = np.array([0.50, 0.34, 0.22])
    col = dark + (base - dark) * h[..., None]
    col = col * (1 - 0.35 * k[..., None]) + rust * 0.35 * k[..., None] * h[..., None]
    Image.fromarray((np.clip(col, 0, 1) * 255).astype(np.uint8)).save(os.path.join(SPACE, "Rock.png"))
    # normal map
    gx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * 6
    gy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * 6
    nz = np.ones_like(h)
    l = np.sqrt(gx ** 2 + gy ** 2 + nz ** 2)
    nm = np.stack([-gx / l, gy / l, nz / l], -1) * 0.5 + 0.5
    Image.fromarray((nm * 255).astype(np.uint8)).save(os.path.join(SPACE, "RockNormal.png"))


def planet():
    W, H = 1024, 512
    lat = (np.arange(H) + 0.5) / H * np.pi
    lon = (np.arange(W) + 0.5) / W * 2 * np.pi
    lon, lat = np.meshgrid(lon, lat)
    x, y, z = np.sin(lat) * np.cos(lon), np.cos(lat), np.sin(lat) * np.sin(lon)
    turb = fbm3(x * 3, y * 3, z * 3, 5, 300)
    bands = np.sin(y * 18 + turb * 5) * 0.5 + 0.5
    bands2 = np.sin(y * 45 + turb * 9) * 0.5 + 0.5
    a = np.array([0.85, 0.62, 0.42])
    b = np.array([0.55, 0.30, 0.22])
    c = np.array([0.95, 0.88, 0.75])
    col = a + (b - a) * bands[..., None]
    col = col + (c - col) * (bands2 ** 3 * 0.5)[..., None]
    storm = np.exp(-(((lon - 2.2) / 0.18) ** 2 + ((lat - 1.95) / 0.08) ** 2))
    col = col * (1 - storm[..., None]) + np.array([0.75, 0.25, 0.15]) * storm[..., None]
    Image.fromarray((np.clip(col, 0, 1) * 255).astype(np.uint8)).save(os.path.join(SPACE, "Planet.png"))


def _skip_removed_texture():
    """The old enemy-panel texture was removed; consume the same random draws it used
    so every asset generated after it (sounds, music) stays bit-identical."""
    rng.random((8, 8))
    rng.random((32, 32))


# ----------------------------------------------------------------- sounds

SR = 44100


def save(name, sig, volume=0.9):
    sig = np.asarray(sig, float)
    m = np.max(np.abs(sig)) or 1
    sig = sig / m * volume
    with wave.open(os.path.join(AUDIO, name + ".wav"), "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes((sig * 32767).astype(np.int16).tobytes())


def t_(sec):
    return np.arange(int(SR * sec)) / SR


def lowpass(x, alpha):
    y = np.zeros_like(x)
    acc = 0.0
    for i in range(len(x)):
        acc += alpha * (x[i] - acc)
        y[i] = acc
    return y


def lp_fast(x, window):
    k = np.ones(window) / window
    return np.convolve(x, k, mode="same")


def sounds():
    # laser
    t = t_(0.28)
    f = 1900 * np.exp(-t * 11) + 260
    ph = np.cumsum(f) / SR * 2 * np.pi
    s = (np.sign(np.sin(ph)) * 0.5 + np.sin(ph * 0.5) * 0.5) * np.exp(-t * 13)
    save("Laser", s, 0.6)

    # explosion
    t = t_(1.6)
    nz = rng.standard_normal(len(t))
    s = lp_fast(nz, 18) * np.exp(-t * 3.0) * 1.4 + lp_fast(nz, 90) * np.exp(-t * 1.6) * 3
    s += np.sin(2 * np.pi * (60 * np.exp(-t * 2)) * t) * np.exp(-t * 4) * 0.8
    save("Explosion", s, 0.95)

    # ship hit (metallic impact)
    t = t_(0.7)
    s = sum(np.sin(2 * np.pi * fr * t) * np.exp(-t * dk) for fr, dk in ((180, 6), (431, 9), (757, 12), (1210, 15)))
    s += lp_fast(rng.standard_normal(len(t)), 6) * np.exp(-t * 20) * 2
    save("Hit", s, 0.9)

    # click and hover
    t = t_(0.09)
    s = np.sin(2 * np.pi * (1400 - 6000 * t) * t) * np.exp(-t * 50)
    save("Click", s, 0.7)
    t = t_(0.06)
    s = np.sin(2 * np.pi * 2600 * t) * np.exp(-t * 90)
    save("Hover", s, 0.35)

    # pickup - rising arpeggio
    t = t_(0.45)
    s = np.zeros_like(t)
    for i, fr in enumerate((880, 1109, 1319, 1760)):
        st = i * 0.07
        tt = np.clip(t - st, 0, None)
        s += (t >= st) * np.sin(2 * np.pi * fr * tt) * np.exp(-tt * 9)
    save("Pickup", s, 0.6)

    # level complete - fanfare
    t = t_(2.0)
    s = np.zeros_like(t)
    for st, fr, dl in ((0, 523, 0.18), (0.18, 659, 0.18), (0.36, 784, 0.18), (0.54, 1047, 1.4)):
        tt = t - st
        env = (tt >= 0) * np.clip(tt / 0.01, 0, 1) * np.exp(-np.clip(tt, 0, None) * (1.2 / dl))
        s += env * (np.sin(2 * np.pi * fr * tt) + 0.4 * np.sin(2 * np.pi * fr * 2 * tt) + 0.2 * np.sin(2 * np.pi * fr * 3 * tt))
    save("LevelComplete", s, 0.7)

    # countdown
    t = t_(0.18)
    save("Countdown", np.sin(2 * np.pi * 880 * t) * np.exp(-t * 18), 0.5)
    t = t_(0.5)
    save("Go", np.sin(2 * np.pi * 1320 * t) * np.exp(-t * 6), 0.55)

    # engine - 2 s loop (no clicks at the seam: periodic signals)
    dl = 2.0
    t = t_(dl)
    n = len(t)
    nz = np.fft.irfft(np.fft.rfft(rng.standard_normal(n)) * (np.arange(n // 2 + 1) < 600 * dl), n)
    s = nz * 3 + 0.25 * np.sin(2 * np.pi * 55 * t) + 0.15 * np.sin(2 * np.pi * 110.5 * t) * (0.6 + 0.4 * np.sin(2 * np.pi * 0.5 * t))
    save("Engine", s, 0.5)

    # enemy fighter - high-pitched fly-by howl
    t = t_(1.4)
    f = 700 - 380 * t / 1.4
    ph = np.cumsum(f) / SR * 2 * np.pi
    env = np.sin(np.pi * t / 1.4) ** 2
    s = (np.sin(ph) + 0.5 * np.sin(ph * 1.5) + 0.3 * lp_fast(rng.standard_normal(len(t)), 4)) * env
    save("Flyby", s, 0.5)

    music()
    torpedo_sound()


def torpedo_sound():
    """Proton-torpedo launch: deep 'whoomp' + rising filtered-noise whoosh + tonal shimmer (~0.9 s).
    Uses its own RNG so it can be generated alone without affecting the other assets."""
    r = np.random.default_rng(1977)
    dur = 0.9
    t = t_(dur)
    n = len(t)

    # whoomp: sine sweeping down 140 -> 45 Hz, soft saturation, fast attack
    f = 45 + 95 * np.exp(-t * 9)
    ph = np.cumsum(f) / SR * 2 * np.pi
    whoomp = np.tanh(1.8 * np.sin(ph)) * np.clip(t / 0.006, 0, 1) * np.exp(-t * 7)

    # whoosh: noise through a resonant band-pass whose centre rises 300 -> 3500 Hz
    nz = r.standard_normal(n)
    fc = 300 * (3500 / 300) ** np.clip(t / 0.7, 0, 1)
    q = 2.2
    whoosh = np.zeros(n)
    lp = bp = 0.0
    for i in range(n):                                   # state-variable filter
        g = 2 * math.sin(math.pi * fc[i] / SR)
        hp = nz[i] - lp - bp / q
        bp += g * hp
        lp += g * bp
        whoosh[i] = bp
    whoosh /= np.max(np.abs(whoosh)) or 1
    whoosh_env = np.clip(t / 0.12, 0, 1) ** 1.5 * np.exp(-np.clip(t - 0.35, 0, None) * 6)

    # shimmer: slightly detuned rising tones with tremolo
    shimmer = np.zeros(n)
    for base, det in ((880, 0.0), (1320, 3.0), (1760, -4.0)):
        fs = (base + det) * (1 + 0.6 * t / dur)
        shimmer += np.sin(np.cumsum(fs) / SR * 2 * np.pi)
    shimmer *= (0.6 + 0.4 * np.sin(2 * np.pi * 23 * t)) * np.clip(t / 0.05, 0, 1) * np.exp(-t * 4.5) / 3

    s = whoomp * 1.0 + whoosh * whoosh_env * 0.55 + shimmer * 0.18
    s *= np.clip((dur - t) / 0.08, 0, 1)                 # click-free end
    save("Torpedo", s, 0.85)


def music():
    """Ambient 32 s loop: pad on the chords Am - F - C - G + bass + arpeggio."""
    bpm = 90
    bar = 4 * 60 / bpm           # 2.667 s
    chords = [(57, 60, 64), (53, 57, 60), (48, 52, 55), (55, 59, 62)] * 3   # MIDI
    dl = bar * len(chords)
    t = t_(dl)
    n = len(t)
    s = np.zeros(n)

    def hz(m):
        return 440 * 2 ** ((m - 69) / 12)

    for i, ch in enumerate(chords):
        st = i * bar
        tt = t - st
        window = (tt >= -0.6) & (tt < bar + 0.6)
        env = np.clip((tt + 0.6) / 1.0, 0, 1) * np.clip((bar + 0.6 - tt) / 1.0, 0, 1) * window
        for m in ch:
            for det in (-0.12, 0.0, 0.12):
                fr = hz(m + det)
                s += env * 0.08 * (np.sin(2 * np.pi * fr * t) + 0.3 * np.sin(2 * np.pi * fr * 2 * t))
        # bass - eighth notes
        fb = hz(ch[0] - 24)
        for k in range(8):
            st8 = st + k * bar / 8
            t8 = t - st8
            e8 = (t8 >= 0) * np.exp(-np.clip(t8, 0, None) * 9) * (t8 < bar / 8 + 0.2)
            s += e8 * 0.35 * np.tanh(2 * np.sin(2 * np.pi * fb * t))
        # arpeggio (sixteenth notes) from bar 4
        if i >= 4:
            notes = [ch[0] + 12, ch[1] + 12, ch[2] + 12, ch[1] + 24]
            for k in range(16):
                st16 = st + k * bar / 16
                t16 = t - st16
                e16 = (t16 >= 0) * np.exp(-np.clip(t16, 0, None) * 14) * (t16 < 0.4)
                fr = hz(notes[k % 4])
                s += e16 * 0.07 * np.sign(np.sin(2 * np.pi * fr * t)) * 0.6
    # hi-hat from bar 8
    hh = np.diff(rng.standard_normal(n + 1))
    for k in range(int(dl / (bar / 8))):
        st = k * bar / 8
        if st < 8 * bar:
            continue
        tt = t - st
        s += (tt >= 0) * (tt < 0.08) * np.exp(-np.clip(tt, 0, None) * 60) * hh * 0.05
    # loop: wrap the tail of the first chord
    s = lp_fast(s, 3)
    save("Music", s, 0.8)


if __name__ == "__main__":
    import sys
    if "crosshair" in sys.argv:
        crosshair(); sys.exit()
    if "sky" in sys.argv:
        sky(); sys.exit()
    if "brackets" in sys.argv:
        brackets()
        print("brackets ok")
        if "torpedo" not in sys.argv:
            sys.exit()
    if "torpedo" in sys.argv:
        torpedo_icon(); torpedo_sound()
        print("torpedo ok")
        sys.exit()
    button(); panel(); slider(); crosshair(); spark(); vignette(); brackets()
    icons()
    print("UI ok")
    rock(); planet(); _skip_removed_texture()
    print("textures ok")
    sky()
    print("sky ok")
    sounds()
    print("sounds ok")

#!/usr/bin/env python3
"""Procedural planet texture generator for Space Runner.

Produces equirectangular 2048x1024 maps (seamless in longitude, no pole
pinching: every value is sampled from 3D noise on the unit sphere).

Run from the project directory:
    python3 Tools/generate_planets.py                 # all planets
    python3 Tools/generate_planets.py desert lava     # selected planets
Planets: desert ice lava forest city gas
Environment: PLANETS_OUT=<dir> overrides the output directory.

Output: Assets/Art/Space/Planets/
    Desert_Albedo / Desert_Normal
    Ice_Albedo / Ice_Normal
    Lava_Albedo / Lava_Normal / Lava_Emission
    Forest_Albedo / Forest_Normal / Forest_Clouds (RGBA, alpha = density)
    City_Albedo / City_Emission
    GasGiant_Albedo / GasRing (1024x64 RGBA radial strip, x = inner->outer)

Normal maps are tangent space, OpenGL convention (+Y = north/up = green),
U pointing east and V pointing north.
Requires: numpy, Pillow.
"""
import math
import os
import sys
import time
from concurrent.futures import ThreadPoolExecutor

import numpy as np
from PIL import Image

OUT = os.environ.get("PLANETS_OUT") or os.path.join(
    os.path.dirname(os.path.abspath(__file__)), "..", "Assets", "Art", "Space", "Planets")
W, H = 2048, 1024
F32 = np.float32

# ---------------------------------------------------------------------------
# Sphere grid
# ---------------------------------------------------------------------------


class Grid:
    """Unit-sphere positions for every pixel of an equirectangular map."""

    def __init__(self, w=W, h=H):
        lon = ((np.arange(w) + 0.5) / w * 2.0 * np.pi - np.pi).astype(F32)
        lat = (np.pi / 2 - (np.arange(h) + 0.5) / h * np.pi).astype(F32)
        self.lon, self.lat = np.meshgrid(lon, lat)
        self.lat1d = lat
        cl = np.cos(self.lat)
        # East (increasing lon / U) is to the right when seen from outside.
        self.P = (cl * np.cos(self.lon), np.sin(self.lat), -cl * np.sin(self.lon))
        self.w, self.h = w, h


def to_sphere(lon, lat):
    cl = np.cos(lat)
    return (cl * np.cos(lon), np.sin(lat), -cl * np.sin(lon))


# ---------------------------------------------------------------------------
# 3D gradient noise (improved Perlin), vectorised
# ---------------------------------------------------------------------------

_rng0 = np.random.default_rng(1977)
_p = _rng0.permutation(256).astype(np.int32)
PERM = np.concatenate([_p, _p, _p[:2]])
GRAD = np.array([[1, 1, 0], [-1, 1, 0], [1, -1, 0], [-1, -1, 0],
                 [1, 0, 1], [-1, 0, 1], [1, 0, -1], [-1, 0, -1],
                 [0, 1, 1], [0, -1, 1], [0, 1, -1], [0, -1, -1],
                 [1, 1, 0], [0, -1, 1], [-1, 1, 0], [0, -1, -1]], dtype=F32)
GX, GY, GZ = GRAD[:, 0].copy(), GRAD[:, 1].copy(), GRAD[:, 2].copy()


def _grad(h, x, y, z):
    h = h & 15
    return GX[h] * x + GY[h] * y + GZ[h] * z


def perlin(x, y, z):
    xi = np.floor(x)
    yi = np.floor(y)
    zi = np.floor(z)
    xf = (x - xi).astype(F32)
    yf = (y - yi).astype(F32)
    zf = (z - zi).astype(F32)
    xi = xi.astype(np.int32) & 255
    yi = yi.astype(np.int32) & 255
    zi = zi.astype(np.int32) & 255
    u = xf * xf * xf * (xf * (xf * 6 - 15) + 10)
    v = yf * yf * yf * (yf * (yf * 6 - 15) + 10)
    w = zf * zf * zf * (zf * (zf * 6 - 15) + 10)
    A = PERM[xi] + yi
    B = PERM[xi + 1] + yi
    AA = PERM[A] + zi
    AB = PERM[A + 1] + zi
    BA = PERM[B] + zi
    BB = PERM[B + 1] + zi
    x1, y1, z1 = xf - 1, yf - 1, zf - 1
    l1 = _grad(PERM[AA], xf, yf, zf)
    l2 = _grad(PERM[BA], x1, yf, zf)
    a = l1 + u * (l2 - l1)
    l1 = _grad(PERM[AB], xf, y1, zf)
    l2 = _grad(PERM[BB], x1, y1, zf)
    b = l1 + u * (l2 - l1)
    c0 = a + v * (b - a)
    l1 = _grad(PERM[AA + 1], xf, yf, z1)
    l2 = _grad(PERM[BA + 1], x1, yf, z1)
    a = l1 + u * (l2 - l1)
    l1 = _grad(PERM[AB + 1], xf, y1, z1)
    l2 = _grad(PERM[BB + 1], x1, y1, z1)
    b = l1 + u * (l2 - l1)
    c1 = a + v * (b - a)
    return c0 + w * (c1 - c0)


_POOL = None


def perlin_mt(x, y, z):
    """perlin() evaluated in cache-sized row chunks on a thread pool."""
    global _POOL
    if x.size < 131072:
        return perlin(x, y, z)
    if _POOL is None:
        _POOL = ThreadPoolExecutor(max(1, min(8, os.cpu_count() or 1)))
    out = np.empty(x.shape, F32)
    step = max(1, 65536 // x.shape[1])

    def job(i):
        sl = slice(i, i + step)
        out[sl] = perlin(x[sl], y[sl], z[sl])

    list(_POOL.map(job, range(0, x.shape[0], step)))
    return out


def upsample(a, k, shape):
    """Linear upsampling of a strided ([::k, ::k]) sample back to shape,
    wrapping horizontally."""
    if k == 1:
        return a
    h, w = a.shape
    Ht, Wt = shape
    xi = np.arange(Wt, dtype=F32) / k
    x0 = np.floor(xi).astype(np.int32)
    fx = (xi - x0).astype(F32)
    x0 %= w
    x1 = (x0 + 1) % w
    a = a[:, x0] * (1 - fx) + a[:, x1] * fx
    yi = np.arange(Ht, dtype=F32) / k
    y0 = np.floor(yi).astype(np.int32)
    fy = (yi - y0).astype(F32)[:, None]
    y0 = np.minimum(y0, h - 1)
    y1 = np.minimum(y0 + 1, h - 1)
    return (a[y0] * (1 - fy) + a[y1] * fy).astype(F32)


def _octave(P, f, R, off, stretch):
    """One noise octave; low frequencies are evaluated at reduced resolution."""
    shape = P[0].shape
    fe = f * max(stretch)
    k = 1
    while k < 16 and shape[1] / (2 * k) >= 48 * fe and shape[0] % (2 * k) == 0:
        k *= 2
    Ps = P if k == 1 else tuple(a[::k, ::k] for a in P)
    return upsample(perlin_mt(*_octave_points(Ps, f, R, off, stretch)), k, shape)


def _rot(rng):
    q = rng.normal(size=4)
    q /= np.linalg.norm(q)
    a, b, c, d = q
    return np.array([[a*a+b*b-c*c-d*d, 2*(b*c-a*d), 2*(b*d+a*c)],
                     [2*(b*c+a*d), a*a-b*b+c*c-d*d, 2*(c*d-a*b)],
                     [2*(b*d-a*c), 2*(c*d+a*b), a*a-b*b-c*c+d*d]], dtype=F32)


def _octave_points(P, f, R, off, stretch):
    x, y, z = P
    sx, sy, sz = stretch
    if stretch == (1, 1, 1):
        xs = (R[0, 0] * x + R[0, 1] * y + R[0, 2] * z)
        ys = (R[1, 0] * x + R[1, 1] * y + R[1, 2] * z)
        zs = (R[2, 0] * x + R[2, 1] * y + R[2, 2] * z)
    else:
        # anisotropy is applied in the planet frame before rotation
        xs = (R[0, 0] * x * sx + R[0, 1] * y * sy + R[0, 2] * z * sz)
        ys = (R[1, 0] * x * sx + R[1, 1] * y * sy + R[1, 2] * z * sz)
        zs = (R[2, 0] * x * sx + R[2, 1] * y * sy + R[2, 2] * z * sz)
    return xs * f + off[0], ys * f + off[1], zs * f + off[2]


def fbm(P, freq, octaves, seed, gain=0.5, lac=2.03, stretch=(1, 1, 1)):
    """Fractal Brownian motion, roughly in [-1, 1] (std ~0.25)."""
    rng = np.random.default_rng(seed)
    total = np.zeros_like(P[0])
    amp, f, norm = 1.0, freq, 0.0
    for _ in range(octaves):
        R = _rot(rng)
        off = rng.uniform(-60, 60, 3).astype(F32)
        total += F32(amp) * _octave(P, f, R, off, stretch)
        norm += amp
        amp *= gain
        f *= lac
    return total * F32(1.6 / norm)


def ridged(P, freq, octaves, seed, gain=0.5, lac=2.03, stretch=(1, 1, 1)):
    """Musgrave-style ridged multifractal, roughly in [0, 1]."""
    rng = np.random.default_rng(seed)
    total = np.zeros_like(P[0])
    weight = np.ones_like(P[0])
    amp, f, norm = 1.0, freq, 0.0
    for _ in range(octaves):
        R = _rot(rng)
        off = rng.uniform(-60, 60, 3).astype(F32)
        n = _octave(P, f, R, off, stretch)
        s = F32(1.0) - np.abs(n) * F32(1.6)
        s = s * s * weight
        weight = np.clip(s * 2.0, 0, 1)
        total += s * F32(amp)
        norm += amp
        amp *= gain
        f *= lac
    return total / F32(norm)


def warp(P, amount, freq, octaves, seed, stretch=(1, 1, 1)):
    """Domain warp: displace sphere points by a vector fBm field."""
    x, y, z = P
    a = F32(amount)
    return (x + a * fbm(P, freq, octaves, seed, stretch=stretch),
            y + a * fbm(P, freq, octaves, seed + 1, stretch=stretch),
            z + a * fbm(P, freq, octaves, seed + 2, stretch=stretch))


def swirl(P, centers):
    """Rotate points around axes (cx,cy,cz) by an angle falling off with
    angular distance: produces cyclone-like spirals in sampled noise."""
    x, y, z = P
    for (c, radius, strength) in centers:
        c = np.asarray(c, dtype=F32)
        c /= np.linalg.norm(c)
        d = x * c[0] + y * c[1] + z * c[2]
        th2 = 2.0 * np.maximum(1.0 - d, 0.0)
        ang = F32(strength) * np.exp(-th2 / F32(radius * radius))
        ca, sa = np.cos(ang), np.sin(ang)
        cx = c[1] * z - c[2] * y
        cy = c[2] * x - c[0] * z
        cz = c[0] * y - c[1] * x
        k = d * (1 - ca)
        x, y, z = (x * ca + cx * sa + c[0] * k,
                   y * ca + cy * sa + c[1] * k,
                   z * ca + cz * sa + c[2] * k)
    return (x, y, z)


# ---------------------------------------------------------------------------
# Helpers
# ---------------------------------------------------------------------------


def nrm(a, lo=0.5, hi=99.5):
    """Rescale to ~[0,1] using robust percentiles."""
    pl, ph = np.percentile(a[::4, ::4], [lo, hi])
    return np.clip((a - pl) / (ph - pl + 1e-9), 0, 1).astype(F32)


def ss(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0, 1)
    return (t * t * (3 - 2 * t)).astype(F32)


def lerp(a, b, t):
    if np.ndim(t) == 2 and (np.ndim(a) in (1, 3) or np.ndim(b) in (1, 3)):
        t = t[..., None]
    return a + (b - a) * t


def col(r, g, b):
    return np.array([r, g, b], dtype=F32)


def ramp(t, stops):
    """Colour ramp: stops = [(pos, (r,g,b)), ...] with values in 0..1."""
    pos = np.array([s[0] for s in stops], dtype=F32)
    cols = np.array([s[1] for s in stops], dtype=F32)
    out = np.empty(t.shape + (3,), dtype=F32)
    for c in range(3):
        out[..., c] = np.interp(t, pos, cols[:, c])
    return out


def blend(base, color, mask):
    return lerp(base, np.broadcast_to(np.asarray(color, F32), base.shape), mask)


def box_x(a, r):
    pad = np.concatenate([a[:, -r - 1:], a, a[:, :r]], axis=1)
    c = np.cumsum(pad, axis=1, dtype=np.float64)
    return ((c[:, 2 * r + 1:] - c[:, :-2 * r - 1]) / (2 * r + 1)).astype(F32)


def box_y(a, r):
    pad = np.concatenate([np.repeat(a[:1], r + 1, 0), a, np.repeat(a[-1:], r, 0)], axis=0)
    c = np.cumsum(pad, axis=0, dtype=np.float64)
    return ((c[2 * r + 1:] - c[:-2 * r - 1]) / (2 * r + 1)).astype(F32)


def blur(a, r):
    """Approximate gaussian blur (3 box passes), wrapping horizontally."""
    r = max(1, int(r))
    for _ in range(3):
        a = box_y(box_x(a, r), r)
    return a


def normal_map(h, strength, grid):
    """Tangent-space normal map (OpenGL, +Y = north) from height field."""
    dx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * 0.5
    dy = np.empty_like(h)
    dy[1:-1] = (h[2:] - h[:-2]) * 0.5          # below minus above = -dh/dv
    dy[0] = h[1] - h[0]
    dy[-1] = h[-1] - h[-2]
    coslat = np.maximum(np.cos(grid.lat1d), 0.08)[:, None]
    dx = dx / coslat                            # true surface distance per pixel
    nx = -dx * strength
    ny = dy * strength
    nz = np.ones_like(h)
    ln = np.sqrt(nx * nx + ny * ny + nz * nz)
    n = np.stack([nx / ln, ny / ln, nz / ln], -1)
    return n * 0.5 + 0.5


def large_scale_variation(rgb, grid, seed, amount=0.12, tint=(1.0, 0.95, 0.9)):
    """Subtle continental-scale brightness and hue variation."""
    v = fbm(grid.P, 0.7, 3, seed)
    t = fbm(grid.P, 1.1, 3, seed + 7)
    bright = 1.0 + amount * v * 2.0
    tinted = rgb * np.asarray(tint, F32)
    out = lerp(rgb, tinted, ss(-0.2, 0.4, t)) * bright[..., None]
    return out


def save_rgb(name, rgb):
    arr = (np.clip(rgb, 0, 1) * 255 + 0.5).astype(np.uint8)
    Image.fromarray(arr, "RGB").save(os.path.join(OUT, name), optimize=False)
    print("  wrote", name, arr.shape[1], "x", arr.shape[0], flush=True)


def save_rgba(name, rgba):
    arr = (np.clip(rgba, 0, 1) * 255 + 0.5).astype(np.uint8)
    Image.fromarray(arr, "RGBA").save(os.path.join(OUT, name), optimize=False)
    print("  wrote", name, arr.shape[1], "x", arr.shape[0], flush=True)


def terrace(h, steps, sharp=0.25):
    hh = h * steps
    fl = np.floor(hh)
    return ((fl + ss(1.0 - sharp, 1.0, hh - fl)) / steps).astype(F32)


def lines(n, width):
    """Thin network of lines along zero crossings of a noise field."""
    return (1.0 - ss(0.0, width, np.abs(n))).astype(F32)


# ---------------------------------------------------------------------------
# Desert world (twin-sun dune planet)
# ---------------------------------------------------------------------------


def gen_desert():
    g = Grid()
    P = g.P
    wp = warp(P, 0.35, 1.1, 4, 100)
    cont = nrm(fbm(wp, 1.3, 8, 101))
    det = fbm(warp(P, 0.12, 4.0, 3, 104), 7.0, 6, 107)
    fine = fbm(P, 60.0, 3, 108)

    # rock plateaus with terraced mesas
    plateau = ss(0.56, 0.66, cont + 0.10 * det)
    terr = terrace(cont, 9, 0.22)
    hrock = lerp(cont, terr, plateau)
    rough = nrm(ridged(warp(P, 0.2, 2.5, 3, 110), 3.0, 7, 111))
    # canyon networks carved into the high ground
    cw = warp(P, 0.25, 2.5, 3, 112)
    can1 = lines(fbm(cw, 2.6, 6, 113), 0.022)
    can2 = lines(fbm(cw, 7.0, 5, 114), 0.022) * ss(0.4, 0.7, fbm(P, 3, 3, 115) + 0.5)
    canyon = np.maximum(can1, can2 * 0.8) * ss(0.42, 0.6, cont)

    # salt flats in the lowest basins
    salt = ss(0.13, 0.07, cont + 0.06 * det)

    # dune seas: wavy asymmetric bands following contours of a warped field
    dmask = ss(0.56, 0.38, cont + 0.05 * det) * (1 - ss(0.3, 0.9, salt))
    dw = warp(P, 0.10, 3.0, 4, 116)
    phase = fbm(dw, 1.6, 4, 117, stretch=(1, 2.2, 1)) * 70.0 + fbm(P, 12, 3, 118) * 3.0
    p = phase - np.floor(phase)
    prof = np.where(p < 0.72, p / 0.72, (1 - p) / 0.28)
    dune1 = ss(0.0, 1.0, prof)
    phase2 = fbm(warp(P, 0.05, 8, 3, 119), 5.0, 3, 120) * 90.0
    p2 = phase2 - np.floor(phase2)
    dune2 = ss(0.0, 1.0, np.where(p2 < 0.7, p2 / 0.7, (1 - p2) / 0.3))
    dune = 0.75 * dune1 + 0.25 * dune2

    h = (0.55 * hrock + 0.07 * rough * ss(0.45, 0.7, cont)
         + 0.025 * dune * dmask - 0.10 * canyon + 0.012 * det + 0.004 * fine)
    h = lerp(h, F32(0.05) + 0.005 * fine, salt * 0.85)

    # --- colour ---
    sand = ramp(nrm(det + 0.5 * cont), [
        (0.0, (0.66, 0.46, 0.28)), (0.35, (0.80, 0.60, 0.38)),
        (0.7, (0.87, 0.70, 0.47)), (1.0, (0.91, 0.78, 0.57))])
    c = sand * (0.90 + 0.20 * dune * dmask)[..., None]
    # reddish iron-rich sand patches
    red = ss(0.1, 0.5, fbm(warp(P, 0.2, 2, 3, 121), 2.2, 5, 122))
    c = lerp(c, c * col(1.05, 0.86, 0.72), red * 0.7)
    # rock + strata
    strata = 0.5 + 0.5 * np.sin(cont * 140.0 + det * 6.0)
    rock = ramp(nrm(rough + 0.3 * strata), [
        (0.0, (0.40, 0.27, 0.18)), (0.4, (0.55, 0.38, 0.25)),
        (0.75, (0.66, 0.48, 0.32)), (1.0, (0.76, 0.60, 0.42))])
    rmask = np.clip(plateau * 0.9 + ss(0.5, 0.8, rough) * ss(0.45, 0.6, cont) * 0.5, 0, 1)
    c = lerp(c, rock, rmask)
    # mesa tops slightly sand-dusted
    top = plateau * ss(0.6, 0.95, (cont * 9) % 1.0) * 0.0 + plateau * (1 - ss(0.0, 0.35, (cont * 9) % 1.0))
    c = lerp(c, c * 0.5 + sand * 0.5, top * 0.45)
    # canyons: dark shadowed floors
    c = lerp(c, col(0.40, 0.25, 0.16), canyon * 0.65)
    # salt flats with crusty polygon texture
    crust = lines(fbm(P, 40, 2, 123), 0.05)
    saltc = lerp(col(0.90, 0.85, 0.76), col(0.78, 0.70, 0.60), crust * 0.6 + 0.2 * (fine * 0.5 + 0.5))
    c = lerp(c, saltc, salt)
    # pale rim around salt (evaporites)
    rim = ss(0.30, 0.15, cont + 0.06 * det) * (1 - salt)
    c = lerp(c, col(0.88, 0.80, 0.66), rim * 0.35)
    c *= (0.96 + 0.06 * fine)[..., None]
    c = large_scale_variation(c, g, 130, 0.10, (1.04, 0.90, 0.78))
    save_rgb("Desert_Albedo.png", c)
    save_rgb("Desert_Normal.png", normal_map(h, 70.0, g))


# ---------------------------------------------------------------------------
# Ice world
# ---------------------------------------------------------------------------


def gen_ice():
    g = Grid()
    P = g.P
    wp = warp(P, 0.4, 1.0, 4, 200)
    base = nrm(fbm(wp, 1.5, 8, 201))
    # glacier flow streaks (stretched, warped)
    flow = fbm(warp(P, 0.25, 2.0, 4, 202), 3.0, 6, 203, stretch=(1, 3.0, 1))
    fine = fbm(P, 50, 3, 204)
    # rocky mountain ridges
    rr = ridged(warp(P, 0.2, 2.0, 3, 205), 2.2, 8, 206)
    rocks = ss(0.70, 0.86, nrm(rr) + 0.15 * (base - 0.5))
    # crevasse networks at several scales
    cw = warp(P, 0.18, 3.0, 3, 207)
    rift = lines(fbm(cw, 2.2, 5, 208), 0.014)
    crev_mask = ss(0.1, 0.5, fbm(P, 2.5, 4, 209) + 0.3)
    crev1 = lines(fbm(cw, 9.0, 4, 210), 0.018) * crev_mask
    crev2 = lines(fbm(warp(P, 0.05, 12, 2, 211), 28.0, 3, 212), 0.06) * crev_mask * 0.7
    cracks = np.clip(np.maximum(rift, np.maximum(crev1, crev2)), 0, 1)
    # blue ice fields
    blue = ss(0.05, 0.45, fbm(warp(P, 0.3, 1.5, 3, 213), 2.0, 6, 214))

    h = 0.45 * base + 0.06 * flow + 0.35 * rocks * nrm(rr) - 0.08 * cracks + 0.01 * fine
    crest_h = ridged(warp(P, 0.03, 10, 2, 215), 22.0, 4, 217)
    h = h + 0.05 * crest_h * rocks

    snow = ramp(nrm(base + 0.25 * flow), [
        (0.0, (0.70, 0.76, 0.84)), (0.35, (0.84, 0.88, 0.93)),
        (0.7, (0.93, 0.95, 0.98)), (1.0, (0.98, 0.99, 1.0))])
    c = snow
    ice = ramp(nrm(flow + 0.3 * fine), [
        (0.0, (0.42, 0.62, 0.78)), (0.5, (0.58, 0.76, 0.88)), (1.0, (0.75, 0.87, 0.95))])
    c = lerp(c, ice, blue * 0.85)
    # streaks of compressed ice
    c = c * (0.95 + 0.07 * flow)[..., None]
    # cracks: deep blue shadows
    c = lerp(c, col(0.30, 0.48, 0.66), cracks * 0.75)
    # rocks: dark grey with snow in gullies
    rock = ramp(nrm(rr + 0.3 * fine), [
        (0.0, (0.16, 0.17, 0.20)), (0.5, (0.28, 0.29, 0.32)), (1.0, (0.42, 0.42, 0.45))])
    crest = ridged(warp(P, 0.03, 10, 2, 215), 22.0, 4, 217)
    rc = lerp(rock, col(0.86, 0.90, 0.95), ss(0.35, 0.75, crest) * 0.85)
    c = lerp(c, rc, rocks * 0.9)
    # bright polar caps
    polar = ss(0.65, 0.9, np.abs(P[1]) + 0.08 * fbm(P, 3, 4, 216))
    c = lerp(c, col(0.97, 0.98, 1.0), polar * 0.7)
    c = large_scale_variation(c, g, 230, 0.06, (0.90, 0.96, 1.05))
    save_rgb("Ice_Albedo.png", c)
    save_rgb("Ice_Normal.png", normal_map(h, 55.0, g))


# ---------------------------------------------------------------------------
# Volcanic lava world
# ---------------------------------------------------------------------------


def gen_lava():
    g = Grid()
    P = g.P
    wp = warp(P, 0.4, 1.2, 4, 300)
    elev = nrm(fbm(wp, 1.6, 8, 301))
    rr = nrm(ridged(warp(P, 0.25, 2.0, 3, 302), 2.5, 8, 303))
    fine = fbm(P, 40, 4, 304)
    # lava rivers following warped zero-crossings, preferring low ground
    rw = warp(P, 0.3, 2.0, 4, 305)
    width = 0.020 + 0.025 * ss(-0.3, 0.5, fbm(P, 2.0, 3, 306))
    riv1 = lines(fbm(rw, 2.0, 6, 307), width)
    riv2 = lines(fbm(rw, 5.0, 5, 308), width * 0.7) * ss(0.3, 0.6, fbm(P, 2.5, 3, 309) + 0.5)
    low = ss(0.70, 0.35, elev)
    rivers = np.maximum(riv1, riv2 * 0.85) * low
    lakes = ss(0.16, 0.10, elev + 0.05 * fine)
    # crust cracks (cooling fissures) at two scales
    cmask = ss(0.0, 0.5, fbm(P, 3.0, 3, 310) + 0.25) * (1 - ss(0.65, 0.85, rr))
    crk1 = lines(fbm(warp(P, 0.05, 8, 2, 311), 14.0, 3, 312), 0.040) * cmask
    crk2 = lines(fbm(warp(P, 0.03, 20, 2, 313), 40.0, 2, 314), 0.07) * cmask * 0.6
    cracks = np.maximum(crk1, crk2)
    lava = np.clip(np.maximum(np.maximum(lakes, rivers), cracks * 0.55), 0, 1)
    # cooled skin floating on lakes
    skin = ss(-0.15, 0.25, fbm(warp(P, 0.04, 10, 2, 319), 16, 4, 315)) * lakes
    lava = lava * (1 - 0.8 * skin)
    heat = blur(lava, 6)

    h = 0.5 * elev + 0.25 * rr * ss(0.4, 0.8, elev) + 0.02 * fine - 0.12 * lava
    h = lerp(h, F32(0.05), lakes * 0.8)

    crust = ramp(nrm(rr * 0.6 + fine * 0.4 + elev * 0.3), [
        (0.0, (0.035, 0.03, 0.03)), (0.45, (0.08, 0.07, 0.065)),
        (0.8, (0.15, 0.13, 0.12)), (1.0, (0.24, 0.22, 0.20))])
    # ash plains on high ground: lighter grey dust
    ash = ss(0.2, 0.6, fbm(warp(P, 0.2, 2, 3, 316), 2.5, 5, 317)) * ss(0.45, 0.75, elev)
    c = lerp(crust, crust * 0.4 + col(0.30, 0.28, 0.27) * 0.6, ash * 0.7)
    # sulphur deposits (subtle yellow-brown) near vents
    sul = ss(0.55, 0.8, nrm(fbm(P, 6, 4, 318))) * ss(0.02, 0.2, heat)
    c = lerp(c, col(0.45, 0.38, 0.14), sul * 0.4)
    # heated crust glows reddish near lava
    c = lerp(c, col(0.35, 0.08, 0.03), np.clip(heat * 1.4, 0, 1) * 0.6)
    core = np.maximum(lines(fbm(rw, 2.0, 6, 307), width * 0.35) * low, lakes * (1 - skin))
    t = np.clip(lava * (0.45 + 0.3 * (fine * 0.5 + 0.5)) + 0.35 * core * lava, 0, 1)
    lava_col = ramp(t, [(0.0, (0.25, 0.03, 0.01)), (0.35, (0.75, 0.16, 0.02)),
                        (0.7, (1.0, 0.48, 0.06)), (0.9, (1.0, 0.78, 0.25)),
                        (1.0, (1.0, 0.95, 0.65))])
    c = lerp(c, lava_col, ss(0.05, 0.5, lava))
    c = large_scale_variation(c, g, 330, 0.10, (1.1, 0.9, 0.85))
    save_rgb("Lava_Albedo.png", c)
    save_rgb("Lava_Normal.png", normal_map(h, 60.0, g))
    em = lava_col * ss(0.08, 0.6, lava)[..., None]
    em += col(0.6, 0.12, 0.02) * (np.clip(heat * 1.2, 0, 1) ** 2 * 0.25)[..., None]
    save_rgb("Lava_Emission.png", em)


# ---------------------------------------------------------------------------
# Forest moon
# ---------------------------------------------------------------------------


def gen_forest():
    g = Grid()
    P = g.P
    wp = warp(P, 0.45, 1.0, 4, 400)
    elev = nrm(fbm(wp, 1.3, 8, 401))
    rr = nrm(ridged(warp(P, 0.2, 2.0, 3, 402), 2.4, 8, 403))
    fine = fbm(P, 45, 4, 404)
    sea_level = np.percentile(elev, 30)
    land = ss(sea_level - 0.004, sea_level + 0.004, elev)
    rel = np.clip((elev - sea_level) / (1 - sea_level), 0, 1)
    rrs = rr * rr
    mount = ss(0.45, 0.80, rrs + 0.25 * rel) * ss(0.04, 0.35, rel)
    # lakes on low land
    lk = fbm(warp(P, 0.1, 6, 2, 405), 9.0, 5, 406)
    lakes = ss(0.30, 0.38, lk) * ss(0.35, 0.05, rel) * land
    # rivers
    rw = warp(P, 0.25, 2.5, 4, 407)
    rivers = np.maximum(lines(fbm(rw, 3.0, 6, 408), 0.010),
                        lines(fbm(rw, 7.0, 5, 409), 0.008) * 0.8)
    rivers *= land * ss(0.55, 0.15, rel) * ss(0.0, 0.03, rel)
    water = np.clip(np.maximum(1 - land, np.maximum(lakes, rivers)), 0, 1)

    h = 0.25 * rel + 0.45 * mount * rrs + 0.02 * fine * land - 0.03 * rivers
    h = h * land

    moist = fbm(warp(P, 0.3, 1.5, 3, 410), 2.0, 6, 411)
    canopy = fbm(P, 90, 3, 412) * 0.5 + fbm(P, 22, 3, 413) * 0.5
    forest = ramp(nrm(moist + 0.4 * canopy), [
        (0.0, (0.05, 0.13, 0.06)), (0.3, (0.08, 0.20, 0.08)),
        (0.6, (0.14, 0.27, 0.10)), (0.85, (0.24, 0.33, 0.13)),
        (1.0, (0.36, 0.38, 0.18))])
    # canopy clumping shadows
    forest *= (0.82 + 0.3 * (canopy * 0.5 + 0.5))[..., None]
    # meadows / clearings
    meadow = ss(0.35, 0.6, fbm(P, 6, 5, 414)) * ss(0.3, 0.05, rel)
    c = lerp(forest, col(0.38, 0.45, 0.20), meadow * 0.6)
    # beaches
    beach = ss(0.025, 0.0, rel) * land
    c = lerp(c, col(0.62, 0.58, 0.42), beach * 0.7)
    # mountains: rock and snow
    rock = ramp(nrm(rr + 0.4 * fine), [(0.0, (0.22, 0.21, 0.18)), (0.6, (0.38, 0.35, 0.30)),
                                       (1.0, (0.52, 0.49, 0.44))])
    c = lerp(c, rock, mount * 0.85)
    snow = ss(0.80, 0.95, rrs + 0.25 * rel + 0.08 * fine) * mount * ss(0.3, 0.6, rel)
    # small polar ice
    polar = ss(0.86, 0.95, np.abs(P[1]) + 0.05 * fbm(P, 4, 4, 415))
    # water: depth-dependent colour + coastal shallows
    depth = np.clip((sea_level - elev) / sea_level, 0, 1)
    sea = ramp(depth, [(0.0, (0.12, 0.33, 0.34)), (0.06, (0.06, 0.20, 0.26)),
                       (0.3, (0.03, 0.10, 0.17)), (1.0, (0.02, 0.06, 0.12))])
    c = lerp(c, sea, 1 - land)
    c = lerp(c, col(0.05, 0.16, 0.20), np.maximum(lakes, rivers) * land)
    c = large_scale_variation(c, g, 430, 0.10, (1.05, 1.0, 0.90))
    c = lerp(c, col(0.90, 0.92, 0.95), np.maximum(snow, polar) * land)
    save_rgb("Forest_Albedo.png", c)
    save_rgb("Forest_Normal.png", normal_map(h, 45.0, g))

    # ---- clouds ----
    rng = np.random.default_rng(440)
    centers = []
    for _ in range(9):
        lat = rng.uniform(0.25, 1.1) * rng.choice([-1, 1])
        lon = rng.uniform(-np.pi, np.pi)
        cc = to_sphere(lon, lat)
        sgn = 1.0 if lat > 0 else -1.0       # hemisphere-dependent spin
        centers.append((cc, rng.uniform(0.12, 0.25), sgn * rng.uniform(3.0, 6.0)))
    sp = swirl(P, centers)
    cw = warp(sp, 0.35, 1.5, 4, 441, stretch=(1, 0.6, 1))
    cw = warp(cw, 0.12, 5.0, 3, 444)
    dens = fbm(cw, 1.8, 8, 447, gain=0.55, stretch=(1, 1.6, 1))
    lat = g.lat
    bands = (0.18 * np.cos(lat * 6.0) + 0.10 * np.cos(lat * 2.0) - 0.05)
    d = dens + bands
    erosion = fbm(P, 30, 3, 448) * 0.10
    alpha = ss(-0.04, 0.50, d - np.abs(erosion)) ** 1.3
    alpha = np.clip(alpha * 0.95, 0, 1)
    rgba = np.ones((H, W, 4), F32)
    rgba[..., :3] = (0.92 + 0.08 * alpha)[..., None]
    rgba[..., 3] = alpha
    save_rgba("Forest_Clouds.png", rgba)


# ---------------------------------------------------------------------------
# Ecumenopolis (planet-wide city)
# ---------------------------------------------------------------------------


def hash3(a, b, c, seed=0):
    u = np.uint32
    hsh = (a.astype(np.int64).astype(u) * u(0x8da6b343)) ^ \
          (b.astype(np.int64).astype(u) * u(0xd8163841)) ^ \
          (c.astype(np.int64).astype(u) * u(0xcb1ab31f)) ^ u((seed * 0x9e3779b9) & 0xffffffff)
    hsh ^= hsh >> u(16)
    hsh *= u(0x7feb352d)
    hsh ^= hsh >> u(15)
    hsh *= u(0x846ca68b)
    hsh ^= hsh >> u(16)
    return (hsh.astype(np.float64) / 4294967296.0).astype(F32)


def cube_coords(P):
    x, y, z = P
    ax, ay, az = np.abs(x), np.abs(y), np.abs(z)
    m = np.argmax(np.stack([ax, ay, az]), 0)
    big = np.where(m == 0, ax, np.where(m == 1, ay, az))
    u = np.where(m == 0, z, x) / big
    v = np.where(m == 2, y, np.where(m == 0, y, z)) / big
    sgn = np.where(m == 0, x, np.where(m == 1, y, z)) < 0
    face = (m * 2 + sgn).astype(np.int32)
    # equal-angle remap for uniform cell sizes
    u = np.arctan(u) * F32(4 / np.pi)
    v = np.arctan(v) * F32(4 / np.pi)
    return face, u.astype(F32), v.astype(F32)


def gen_city():
    g = Grid()
    P = g.P
    face, u, v = cube_coords(P)
    # gentle warp so the grid is not ruler-straight everywhere
    u = u + 0.006 * fbm(P, 4.0, 3, 500)
    v = v + 0.006 * fbm(P, 4.0, 3, 501)
    U = (u + 1) * 0.5
    V = (v + 1) * 0.5
    N1 = 7
    iu1 = np.floor(U * N1)
    iv1 = np.floor(V * N1)
    fu1 = U * N1 - iu1
    fv1 = V * N1 - iv1
    dist_id = hash3(iu1 + face * 97, iv1, face, 1)
    n2 = np.choose((dist_id * 4).astype(np.int32) % 4, [4, 5, 6, 8]).astype(F32)
    iu2 = np.floor(fu1 * n2)
    iv2 = np.floor(fv1 * n2)
    fu2 = fu1 * n2 - iu2
    fv2 = fv1 * n2 - iv2
    blk_id = hash3(iu2 + iu1 * 31 + face * 1013, iv2 + iv1 * 37, face, 2)
    n3 = np.choose((blk_id * 3).astype(np.int32) % 3, [2, 3, 4]).astype(F32)
    iu3 = np.floor(fu2 * n3)
    iv3 = np.floor(fv2 * n3)
    fu3 = fu2 * n3 - iu3
    fv3 = fv2 * n3 - iv3
    bld_id = hash3(iu3 + iu2 * 7 + iu1 * 131 + face * 4099, iv3 + iv2 * 11 + iv1 * 173, face, 3)
    bld_id2 = hash3(iu3 + iu2 * 7 + iu1 * 131, iv3 + iv2 * 11 + iv1 * 173, face, 4)

    def edge(fu, fv):
        return np.minimum(np.minimum(fu, 1 - fu), np.minimum(fv, 1 - fv))

    e1 = edge(fu1, fv1)
    e2 = edge(fu2, fv2)
    e3 = edge(fu3, fv3)
    avenue = 1 - ss(0.010, 0.022, e1)
    street = (1 - ss(0.025, 0.07, e2)) * (1 - avenue)
    alley = (1 - ss(0.04, 0.12, e3)) * (1 - avenue) * (1 - street)

    # building tones (metallic greys with slight tints)
    tone = 0.30 + 0.45 * bld_id
    tint_sel = bld_id2
    bcol = np.stack([tone, tone, tone], -1)
    bcol = lerp(bcol, bcol * col(0.92, 0.97, 1.08), ss(0.6, 0.9, tint_sel))
    bcol = lerp(bcol, bcol * col(1.08, 0.98, 0.86), ss(0.4, 0.1, tint_sel))
    # bevel shading (fake height): lit top-left edges, dark bottom-right
    bev = ss(0.25, 0.0, fu3) * 0.18 + ss(0.25, 0.0, 1 - fv3) * 0.12 \
        - ss(0.75, 1.0, fu3) * 0.15 - ss(0.75, 1.0, 1 - fv3) * 0.12
    roof = ss(0.30, 0.34, e3) * (bld_id2 > 0.5)   # inner roof structure
    bcol = bcol * (1 + bev)[..., None]
    bcol = bcol * (1 - 0.12 * roof)[..., None]
    # rooftop micro-detail
    micro = fbm(P, 220, 2, 502)
    bcol *= (0.93 + 0.1 * micro)[..., None]

    c = bcol
    c = lerp(c, col(0.13, 0.13, 0.15), alley * 0.6)
    c = lerp(c, col(0.09, 0.09, 0.10), street * 0.85)
    c = lerp(c, col(0.05, 0.05, 0.06), avenue)

    # mega-structure districts: concentric ring complexes
    mega = (hash3(iu1 + face * 97, iv1, face, 9) > 0.95).astype(F32)
    rr = np.sqrt((fu1 - 0.5) ** 2 + (fv1 - 0.5) ** 2)
    rings = 0.5 + 0.5 * np.cos(rr * 45.0)
    spokes = 0.5 + 0.5 * np.cos(np.arctan2(fv1 - 0.5, fu1 - 0.5) * 12)
    mcol = lerp(col(0.38, 0.40, 0.44), col(0.66, 0.68, 0.71), rings * 0.5 + 0.3 * ss(0.3, 0.0, rr))
    mcol = mcol * (0.85 + 0.15 * spokes)[..., None]
    mmask = mega * ss(0.47, 0.42, rr) * 0.85
    c = lerp(c, mcol, mmask)
    # giant circular plazas / arcologies at random points of the sphere
    rng = np.random.default_rng(510)
    plaza = np.zeros_like(u)
    for _ in range(5):
        cc = to_sphere(rng.uniform(-np.pi, np.pi), np.arcsin(rng.uniform(-0.9, 0.9)))
        d = P[0] * cc[0] + P[1] * cc[1] + P[2] * cc[2]
        th = np.arccos(np.clip(d, -1, 1))
        r0 = rng.uniform(0.03, 0.07)
        ring = np.exp(-((th - r0) / (r0 * 0.12)) ** 2)
        disc = ss(r0 * 0.8, r0 * 0.6, th)
        plaza = np.maximum(plaza, np.maximum(ring, disc * (0.3 + 0.2 * np.cos(th / r0 * 9))))
    c = lerp(c, col(0.66, 0.68, 0.72), plaza * 0.5)
    # canyons: huge dark trenches crossing the surface
    cwp = warp(P, 0.2, 1.5, 3, 520)
    cfield = fbm(cwp, 1.4, 4, 521)
    canyon = lines(cfield, 0.030)
    canyon_core = lines(cfield, 0.012)
    c = lerp(c, c * 0.5, canyon)
    c = lerp(c, col(0.07, 0.07, 0.08), canyon_core * 0.7)
    # large-scale age/zoning variation
    zone = fbm(warp(P, 0.3, 1.0, 3, 530), 1.5, 5, 531)
    c = lerp(c, c * col(0.80, 0.74, 0.66), ss(0.0, 0.5, zone) * 0.7)      # old brown sectors
    c = lerp(c, c * col(1.06, 1.10, 1.16), ss(0.0, -0.5, zone) * 0.6)     # newer bright sectors
    polar = ss(0.85, 0.95, np.abs(P[1]) + 0.04 * fbm(P, 5, 3, 532))
    c = lerp(c, col(0.82, 0.86, 0.90), polar * 0.5)
    c = large_scale_variation(c, g, 540, 0.10, (1.0, 0.95, 0.9))
    save_rgb("City_Albedo.png", c)

    # ---- night lights ----
    dens = nrm(fbm(warp(P, 0.3, 1.2, 3, 550), 1.8, 7, 551))
    dens = ss(0.25, 0.8, dens) * (1 - 0.6 * polar)
    warm = col(1.0, 0.68, 0.32)
    white = col(1.0, 0.90, 0.72)
    cool = col(0.55, 0.80, 1.0)
    lamp = fbm(P, 260, 2, 552) * 0.5 + 0.5
    em = np.zeros((H, W, 3), F32)
    em += white * (avenue * (0.3 + 0.5 * lamp) * (0.05 + 0.8 * dens * dens))[..., None]
    em += warm * (street * (0.35 + 0.5 * lamp) * dens)[..., None]
    em += warm * (alley * 0.25 * lamp * dens * dens)[..., None]
    # lit buildings (windows) - sparse per building
    lit = (bld_id2 > 1.0 - 0.45 * dens).astype(F32) * (1 - avenue) * (1 - street)
    em += lerp(warm, white, bld_id[..., None] * 1.0) * (lit * 0.22 * (0.5 + lamp) * ss(0.12, 0.3, e3))[..., None]
    em += cool * (mmask * rings * 0.35 * dens)[..., None]
    em += white * (plaza * 0.2 * dens)[..., None]
    em += warm * (canyon * (1 - canyon_core) * 0.5 * (0.5 + lamp))[..., None]
    save_rgb("City_Emission.png", em)


# ---------------------------------------------------------------------------
# Banded gas giant + ring
# ---------------------------------------------------------------------------


def gen_gas():
    g = Grid()
    rng = np.random.default_rng(600)
    lon = g.lon.copy()
    lat = g.lat.copy()

    # storms: elliptical vortices in (lon, lat) space
    storms = [(-1.9, -0.36, 0.24, 0.11, 5.0)]   # great oval storm
    for _ in range(16):
        la = rng.uniform(-1.1, 1.1)
        storms.append((rng.uniform(-np.pi, np.pi), la, rng.uniform(0.04, 0.09),
                       rng.uniform(0.02, 0.045), rng.choice([-1, 1]) * rng.uniform(3, 6)))
    storm_masks = []
    for (lo0, la0, a, b, s) in storms:
        dx = (lon - lo0 + np.pi) % (2 * np.pi) - np.pi
        dx = dx * np.cos(la0)
        dy = lat - la0
        ex, ey = dx / a, dy / b
        r2 = ex * ex + ey * ey
        ang = s * np.exp(-r2 * 1.2)
        ca, sa = np.cos(ang), np.sin(ang)
        nx = ex * ca - ey * sa
        ny = ex * sa + ey * ca
        lon = lo0 + nx * a / np.cos(la0)
        lat = la0 + ny * b
        storm_masks.append(np.exp(-r2))
    lat = np.clip(lat, -np.pi / 2, np.pi / 2)

    # differential rotation shear + turbulence in band space
    P0 = to_sphere(lon, lat)
    turb = fbm(warp(P0, 0.15, 3.0, 3, 601), 4.0, 7, 602, stretch=(1, 4.0, 1))
    turb2 = fbm(P0, 14.0, 4, 603, stretch=(1, 3.0, 1))
    shear = 0.25 * np.sin(lat * 9.0)
    lon2 = lon + shear + 0.10 * turb
    P1 = to_sphere(lon2, lat)
    wob = fbm(P1, 3.0, 6, 604, stretch=(1, 2.5, 1))
    kh = fbm(warp(P1, 0.05, 8.0, 2, 606), 10.0, 5, 607, stretch=(1, 2.0, 1))
    t = np.sin(lat) + 0.045 * turb + 0.022 * turb2 + 0.025 * wob + 0.015 * kh

    # band lookup table along sin(lat)
    n = 4096
    tt = np.linspace(-1.1, 1.1, n)
    palette = [(0.93, 0.88, 0.76), (0.86, 0.72, 0.52), (0.72, 0.50, 0.32),
               (0.55, 0.35, 0.22), (0.95, 0.92, 0.84), (0.80, 0.60, 0.40),
               (0.66, 0.44, 0.30), (0.90, 0.80, 0.62), (0.62, 0.52, 0.46)]
    lut = np.zeros((n, 3), F32)
    edges = np.sort(np.concatenate([[-1.1, 1.1], rng.uniform(-1, 1, 30)]))
    cols = []
    for i in range(len(edges) - 1):
        zone = i % 2 == 0
        if zone:
            c0 = palette[rng.choice([0, 4, 7, 1])]
        else:
            c0 = palette[rng.choice([2, 3, 5, 6, 8])]
        cols.append(np.array(c0, F32) * rng.uniform(0.92, 1.05))
    idx = np.clip(np.searchsorted(edges, tt) - 1, 0, len(cols) - 1)
    lut[:] = np.array(cols)[idx]
    # smooth transitions + fine striations
    k = 21
    ker = np.ones(k) / k
    for c in range(3):
        for _ in range(3):
            lut[:, c] = np.convolve(np.pad(lut[:, c], k, mode="edge"), ker, "same")[k:-k]
    stri = np.zeros(n)
    for f in [37, 61, 97, 151, 233]:
        stri += np.sin(tt * f + rng.uniform(0, 6.28)) / math.sqrt(f)
    lut *= (1 + 0.07 * stri)[:, None].astype(F32)
    # polar regions: muted blue-grey
    polar = np.clip((np.abs(tt) - 0.82) / 0.15, 0, 1)[:, None]
    lut = lut * (1 - polar) + (lut * 0.45 + np.array([0.42, 0.44, 0.48], F32) * 0.55) * polar

    ti = np.clip((t + 1.1) / 2.2 * (n - 1), 0, n - 1).astype(np.int32)
    c = lut[ti]
    # local brightness/fine turbulence
    fine = fbm(P1, 30.0, 4, 605, stretch=(1, 2.0, 1))
    c *= (0.93 + 0.10 * fine + 0.06 * turb + 0.05 * kh)[..., None]

    # storm colouring
    gm = storm_masks[0]
    c = lerp(c, c * col(1.12, 0.78, 0.58), ss(0.15, 0.7, gm) * 0.85)
    c = lerp(c, col(0.80, 0.42, 0.25), ss(0.55, 0.95, gm) * 0.55)
    halo = np.exp(-((np.sqrt(-np.log(np.maximum(gm, 1e-6))) - 1.15) / 0.18) ** 2)
    c = lerp(c, col(0.95, 0.90, 0.80), halo * 0.55)
    for i, m in enumerate(storm_masks[1:]):
        if i % 3 == 0:
            c = lerp(c, col(0.97, 0.95, 0.90), ss(0.3, 0.9, m) * 0.8)
        elif i % 3 == 1:
            c = lerp(c, c * col(0.85, 0.72, 0.62), ss(0.3, 0.9, m) * 0.6)
    c = large_scale_variation(c, g, 630, 0.05, (1.05, 0.95, 0.88))
    save_rgb("GasGiant_Albedo.png", c)

    # ---- ring strip ----
    rw = 1024
    r = np.linspace(0, 1, rw)
    dens = np.zeros(rw)
    dens += 0.22 * ss(0.00, 0.06, r) * ss(0.30, 0.24, r)           # faint C ring
    dens += 0.90 * ss(0.24, 0.30, r) * ss(0.60, 0.585, r)          # bright B ring
    dens += 0.65 * ss(0.635, 0.65, r) * ss(0.90, 0.88, r)          # A ring
    dens *= 1 - 0.95 * np.exp(-((r - 0.835) / 0.006) ** 2)        # Encke gap
    dens += 0.45 * np.exp(-((r - 0.955) / 0.004) ** 2)            # F ring
    rr = np.random.default_rng(650)
    ringlets = np.zeros(rw)
    for f in [23, 41, 67, 113, 181, 263, 397]:
        ringlets += np.sin(r * f * 2 * np.pi + rr.uniform(0, 6.28)) * (f ** -0.4)
    ringlets += np.convolve(rr.normal(size=rw), np.ones(3) / 3, "same") * 0.8
    dens *= np.clip(1 + 0.22 * ringlets, 0.2, 1.6)
    dens *= 1 - 0.9 * np.exp(-((r - 0.705) / 0.004) ** 2)
    dens = np.clip(dens, 0, 1)
    hue = 0.5 + 0.5 * np.sin(r * 9 + 1.0) * 0.6 + 0.2 * np.sin(r * 41)
    ring_col = (np.array([0.86, 0.80, 0.70])[None] * hue[:, None]
                + np.array([0.72, 0.71, 0.70])[None] * (1 - hue[:, None]))
    ring_col *= (0.9 + 0.12 * dens)[:, None]
    rgba = np.zeros((64, rw, 4), F32)
    rgba[..., :3] = ring_col[None].astype(F32)
    rgba[..., 3] = dens[None].astype(F32)
    save_rgba("GasRing.png", rgba)


# ---------------------------------------------------------------------------

PLANETS = {
    "desert": gen_desert,
    "ice": gen_ice,
    "lava": gen_lava,
    "forest": gen_forest,
    "city": gen_city,
    "gas": gen_gas,
}


def _run(name):
    t0 = time.time()
    print(f"[{name}] generating...", flush=True)
    PLANETS[name]()
    print(f"[{name}] done in {time.time() - t0:.1f}s", flush=True)
    return name


def main(argv):
    names = [a.lower() for a in argv]
    if not names:
        names = list(PLANETS)
    bad = [n for n in names if n not in PLANETS]
    if bad:
        sys.exit(f"Unknown planet(s): {bad}. Choose from: {' '.join(PLANETS)}")
    os.makedirs(OUT, exist_ok=True)
    t0 = time.time()
    for n in names:
        _run(n)
    print(f"All done in {time.time() - t0:.1f}s -> {os.path.normpath(OUT)}")


if __name__ == "__main__":
    main(sys.argv[1:])

#!/usr/bin/env python3
"""Star-Wars-flavoured planet textures for X-Wing Runner (original procedural art).

Same map conventions as generate_planets.py (equirectangular, seamless, sampled
from 3D noise on the sphere, OpenGL tangent-space normals) - it reuses its noise.

    python Tools/generate_sw_planets.py                    # all planets
    python Tools/generate_sw_planets.py dune lava          # selected planets
Planets: dune ice forest lava city gas
Environment: SW_OUT=<dir> output directory (default Assets/Art/Space/Planets),
             SW_RES=<width> map width (default 4096, height = width / 2).

Output (file names match the planet slots in ModelBuilder.PlanetNames):
    Desert_*   dune world under twin suns: pale dune seas, rust mesas, canyons
    Ice_*      frozen world: snowfields, blue crevasses, wind-scoured ridges, haze
    Forest_*   jungle moon: dark canopy, lakes, river valleys, heavy cloud
    Lava_*     volcanic world: black basalt, glowing lava rivers and lakes
    City_*     planet-wide city: metal districts by day, a sea of lights at night
    GasGiant_* cloud-city gas giant: soft peach/cream bands, white storms, ring
"""
import os
import sys
import time

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import generate_planets as gp  # noqa: E402
from generate_planets import (F32, Grid, fbm, ridged, warp, swirl, nrm, ss, lerp,  # noqa: E402
                              col, ramp, blur, normal_map, terrace, lines, hash3)

OUT = os.environ.get("SW_OUT") or os.path.join(
    os.path.dirname(os.path.abspath(__file__)), "..", "Assets", "Art", "Space", "Planets")
W = int(os.environ.get("SW_RES", "4096"))
H = W // 2
gp.OUT = OUT


def grid():
    return Grid(W, H)


def variation(c, g, seed, amount=0.08, tint=(1.0, 0.95, 0.9)):
    return gp.large_scale_variation(c, g, seed, amount, tint)


def dunes(P, seed, freq=1.6, count=70.0, stretch=(1, 2.2, 1)):
    """Asymmetric dune crests (gentle windward slope, steep lee face), 0..1."""
    dw = warp(P, 0.10, 3.0, 4, seed)
    phase = fbm(dw, freq, 4, seed + 1, stretch=stretch) * count + fbm(P, 12, 3, seed + 2) * 3.0
    p = phase - np.floor(phase)
    return ss(0.0, 1.0, np.where(p < 0.75, p / 0.75, (1 - p) / 0.25))


def cells3(P, freq, seed):
    """Polygonal cells from a randomly rotated 3D lattice cut by the sphere: id, distance to edge."""
    R = gp._rot(np.random.default_rng(seed))
    x, y, z = P
    xs = (R[0, 0] * x + R[0, 1] * y + R[0, 2] * z) * freq
    ys = (R[1, 0] * x + R[1, 1] * y + R[1, 2] * z) * freq
    zs = (R[2, 0] * x + R[2, 1] * y + R[2, 2] * z) * freq
    ix, iy, iz = np.floor(xs), np.floor(ys), np.floor(zs)
    fx, fy, fz = xs - ix, ys - iy, zs - iz
    edge = np.minimum(np.minimum(np.minimum(fx, 1 - fx), np.minimum(fy, 1 - fy)), np.minimum(fz, 1 - fz))
    return hash3(ix, iy, iz, seed), edge.astype(F32)


# ---------------------------------------------------------------------------
# Dune world (twin suns)
# ---------------------------------------------------------------------------


def gen_dune():
    g = grid()
    P = g.P
    cont = nrm(fbm(warp(P, 0.4, 1.0, 4, 1000), 1.15, 8, 1001))
    det = fbm(warp(P, 0.12, 4.0, 3, 1002), 6.5, 6, 1003)
    fine = fbm(P, 90.0, 3, 1004)

    # rocky badlands with stepped mesas on the high ground
    high = ss(0.60, 0.72, cont + 0.08 * det)
    terr = terrace(cont, 11, 0.2)
    rough = nrm(ridged(warp(P, 0.2, 2.5, 3, 1005), 3.2, 8, 1006))
    cw = warp(P, 0.22, 2.4, 3, 1007)
    canyon = np.maximum(lines(fbm(cw, 2.4, 6, 1008), 0.018),
                        lines(fbm(cw, 6.5, 5, 1009), 0.016) * 0.7) * ss(0.48, 0.66, cont)
    # dry sea beds / salt pans in the lowest basins
    salt = ss(0.05, 0.0, cont + 0.05 * det)
    # big pale dune seas everywhere else
    dmask = ss(0.62, 0.42, cont + 0.06 * det) * (1 - ss(0.3, 0.9, salt))
    dune = 0.7 * dunes(P, 1010) + 0.3 * dunes(P, 1020, 4.5, 85.0, (1, 1.6, 1))

    h = (0.50 * lerp(cont, terr, high) + 0.08 * rough * high + 0.03 * dune * dmask
         - 0.09 * canyon + 0.012 * det + 0.003 * fine)
    h = lerp(h, F32(0.06) + 0.004 * fine, salt * 0.85)

    sand = ramp(nrm(det * 0.8 + 0.6 * cont + 0.25 * fbm(P, 2.0, 4, 1011)), [
        (0.0, (0.78, 0.58, 0.36)), (0.3, (0.87, 0.70, 0.47)),
        (0.65, (0.93, 0.80, 0.58)), (1.0, (0.96, 0.88, 0.70))])
    c = sand * (0.88 + 0.18 * dune * dmask)[..., None]
    # sun-bleached pale zones and darker gravel plains
    pale = ss(0.1, 0.6, fbm(warp(P, 0.3, 1.5, 3, 1012), 1.8, 5, 1013))
    c = lerp(c, col(0.97, 0.92, 0.80), pale * 0.35)
    gravel = ss(0.2, 0.6, fbm(P, 3.5, 5, 1014)) * (1 - dmask) * (1 - high)
    c = lerp(c, c * col(0.82, 0.74, 0.66), gravel * 0.6)
    # rust-coloured rock with strata
    strata = 0.5 + 0.5 * np.sin(cont * 170.0 + det * 5.0)
    rock = ramp(nrm(rough + 0.35 * strata), [
        (0.0, (0.42, 0.27, 0.17)), (0.4, (0.60, 0.40, 0.25)),
        (0.75, (0.72, 0.52, 0.33)), (1.0, (0.82, 0.66, 0.46))])
    rmask = np.clip(high + ss(0.55, 0.85, rough) * ss(0.5, 0.64, cont) * 0.5, 0, 1)
    c = lerp(c, rock, rmask)
    # wind-blown sand streaks across the rock (east-west)
    streak = ss(0.15, 0.55, fbm(P, 6.0, 4, 1015, stretch=(1, 6, 1)))
    c = lerp(c, sand, streak * rmask * 0.35)
    c = lerp(c, col(0.36, 0.22, 0.14), canyon * 0.7)
    crust = lines(fbm(P, 45, 2, 1016), 0.05)
    c = lerp(c, lerp(col(0.95, 0.92, 0.85), col(0.80, 0.74, 0.64), crust * 0.6 + 0.15 * (fine + 0.5)), salt)
    c *= (0.96 + 0.06 * fine)[..., None]
    c = variation(c, g, 1017, 0.07, (1.05, 0.92, 0.80))
    gp.save_rgb("Desert_Albedo.png", c)
    gp.save_rgb("Desert_Normal.png", normal_map(h, 80.0 * W / 2048, g))


# ---------------------------------------------------------------------------
# Ice world
# ---------------------------------------------------------------------------


def gen_ice():
    g = grid()
    P = g.P
    cont = nrm(fbm(warp(P, 0.35, 1.2, 4, 2000), 1.3, 8, 2001))
    det = fbm(warp(P, 0.1, 5.0, 3, 2002), 8.0, 6, 2003)
    fine = fbm(P, 110.0, 3, 2004)
    mtn = nrm(ridged(warp(P, 0.25, 2.0, 4, 2005), 2.6, 9, 2006))
    mmask = ss(0.55, 0.75, cont) * ss(0.35, 0.7, mtn)
    # crevasse fields on the glaciers
    crev = np.maximum(lines(fbm(warp(P, 0.05, 6, 3, 2007), 14.0, 4, 2008), 0.03),
                      lines(fbm(warp(P, 0.08, 3, 3, 2009), 5.0, 5, 2010), 0.018) * 0.8)
    crev *= ss(0.3, 0.55, cont) * (1 - mmask)
    # frozen seas: smooth, slightly darker blue-grey ice with pressure ridges
    sea = ss(0.30, 0.22, cont + 0.04 * det)
    pres = lines(fbm(P, 9.0, 4, 2011), 0.04) * sea
    # wind-packed snow drifts streaking east-west
    drift = fbm(warp(P, 0.05, 4, 3, 2012), 6.0, 5, 2013, stretch=(1, 5, 1))

    h = 0.35 * cont + 0.25 * mtn * mmask + 0.015 * drift - 0.05 * crev + 0.01 * det + 0.003 * fine
    h = lerp(h, F32(0.08) + 0.01 * pres, sea * 0.9)

    snow = ramp(nrm(det + 0.8 * drift), [
        (0.0, (0.80, 0.86, 0.93)), (0.4, (0.90, 0.93, 0.97)),
        (0.75, (0.95, 0.97, 0.99)), (1.0, (0.99, 0.99, 1.0))])
    c = snow
    rock = ramp(nrm(mtn + 0.4 * det), [
        (0.0, (0.30, 0.33, 0.38)), (0.5, (0.45, 0.48, 0.53)), (1.0, (0.62, 0.64, 0.68))])
    expo = ss(0.55, 0.85, mtn + 0.15 * det) * mmask      # bare rock on steep ridges
    c = lerp(c, rock, expo * 0.85)
    c = lerp(c, col(0.55, 0.70, 0.85), crev * 0.75)
    seac = ramp(nrm(det + fine * 0.3), [(0.0, (0.62, 0.72, 0.82)), (1.0, (0.78, 0.85, 0.92))])
    c = lerp(c, seac, sea)
    c = lerp(c, col(0.92, 0.95, 0.98), pres * 0.6)
    # blue glacial tint in valleys
    valley = ss(0.5, 0.35, cont) * (1 - sea)
    c = lerp(c, c * col(0.86, 0.93, 1.02), valley * 0.5)
    c *= (0.97 + 0.04 * fine)[..., None]
    c = variation(c, g, 2014, 0.04, (0.95, 0.98, 1.04))
    gp.save_rgb("Ice_Albedo.png", c)
    gp.save_rgb("Ice_Normal.png", normal_map(h, 60.0 * W / 2048, g))

    # thin streaky haze / blizzard bands
    cl = nrm(fbm(swirl(warp(P, 0.3, 1.5, 3, 2015), [((0.5, 0.6, 0.6), 0.25, 3.0),
                                                     ((-0.6, -0.4, 0.7), 0.2, -3.5)]),
                 2.0, 7, 2016, stretch=(1, 2.5, 1)))
    a = ss(0.55, 0.85, cl) * 0.75
    rgba = np.concatenate([np.broadcast_to(col(0.96, 0.97, 1.0), a.shape + (3,)), a[..., None]], -1)
    gp.save_rgba("Ice_Clouds.png", rgba)


# ---------------------------------------------------------------------------
# Forest moon
# ---------------------------------------------------------------------------


def gen_forest():
    g = grid()
    P = g.P
    cont = nrm(fbm(warp(P, 0.45, 1.0, 4, 3000), 1.4, 8, 3001))
    det = fbm(warp(P, 0.12, 4.5, 3, 3002), 7.5, 6, 3003)
    fine = fbm(P, 120.0, 3, 3004)
    water = ss(0.20, 0.15, cont + 0.04 * det)                       # lakes and small seas
    mtn = nrm(ridged(warp(P, 0.2, 2.0, 3, 3005), 3.0, 8, 3006)) * ss(0.6, 0.8, cont)
    riv = lines(fbm(warp(P, 0.3, 2.0, 3, 3007), 3.0, 6, 3008), 0.012) * ss(0.2, 0.3, cont) * ss(0.85, 0.6, cont)

    h = 0.3 * cont + 0.25 * mtn - 0.04 * riv + 0.02 * det + 0.006 * fine
    h = lerp(h, F32(0.05), water)

    canopy = ramp(nrm(det + 0.5 * fbm(P, 3.0, 5, 3009) + 0.3 * fine), [
        (0.0, (0.035, 0.09, 0.035)), (0.35, (0.06, 0.14, 0.05)),
        (0.7, (0.10, 0.20, 0.07)), (1.0, (0.17, 0.27, 0.10))])
    c = canopy
    # autumn/olive patches and clearings
    olive = ss(0.25, 0.6, fbm(warp(P, 0.2, 2, 3, 3010), 2.5, 5, 3011))
    c = lerp(c, c * col(1.5, 1.25, 0.8), olive * 0.45)
    mtc = ramp(nrm(mtn + 0.3 * det), [(0.0, (0.16, 0.20, 0.10)), (0.6, (0.32, 0.30, 0.24)),
                                      (1.0, (0.62, 0.60, 0.58))])
    c = lerp(c, mtc, ss(0.35, 0.7, mtn))
    c = lerp(c, col(0.05, 0.10, 0.12), riv * 0.8)
    shore = ss(0.26, 0.20, cont + 0.04 * det) * (1 - water)
    c = lerp(c, col(0.12, 0.18, 0.08), shore * 0.5)
    wc = lerp(col(0.03, 0.07, 0.10), col(0.05, 0.13, 0.14), ss(0.0, 0.15, cont))
    c = lerp(c, wc, water)
    c *= (0.95 + 0.08 * fine)[..., None]
    c = variation(c, g, 3012, 0.08, (1.05, 1.0, 0.85))
    gp.save_rgb("Forest_Albedo.png", c)
    gp.save_rgb("Forest_Normal.png", normal_map(h, 50.0 * W / 2048, g))

    sp = swirl(warp(P, 0.35, 1.6, 4, 3013), [((0.6, 0.3, 0.7), 0.22, 4.0), ((-0.5, -0.5, 0.6), 0.18, -4.5),
                                               ((0.1, 0.7, -0.7), 0.2, 3.5)])
    cl = nrm(fbm(sp, 2.2, 8, 3014, stretch=(1, 1.6, 1)))
    cum = nrm(fbm(P, 9.0, 5, 3015))
    a = np.clip(ss(0.58, 0.85, cl) * 0.9 + ss(0.7, 0.92, cum) * ss(0.45, 0.6, cl) * 0.4, 0, 1)
    rgba = np.concatenate([np.broadcast_to(col(0.97, 0.98, 1.0), a.shape + (3,)), a[..., None]], -1)
    gp.save_rgba("Forest_Clouds.png", rgba)


# ---------------------------------------------------------------------------
# Volcanic world
# ---------------------------------------------------------------------------


def gen_lava():
    g = grid()
    P = g.P
    cont = nrm(fbm(warp(P, 0.5, 1.2, 4, 4000), 1.3, 8, 4001))
    det = fbm(warp(P, 0.15, 4.0, 3, 4002), 7.0, 6, 4003)
    fine = fbm(P, 100.0, 3, 4004)
    mtn = nrm(ridged(warp(P, 0.25, 2.2, 4, 4005), 2.8, 9, 4006))
    # lava lakes in the basins, branching rivers flowing between them
    lake = ss(0.24, 0.17, cont + 0.05 * det)
    rw = warp(P, 0.3, 2.0, 4, 4007)
    river = np.maximum(lines(fbm(rw, 2.0, 6, 4008), 0.02), lines(fbm(rw, 5.5, 5, 4009), 0.014) * 0.75)
    river *= ss(0.75, 0.45, cont)
    # glowing cracks in cooling crust near the lava
    crack = lines(fbm(warp(P, 0.05, 10, 2, 4010), 22.0, 3, 4011), 0.05) * ss(0.42, 0.25, cont)
    hot = np.clip(np.maximum(np.maximum(lake, river), crack * 0.6), 0, 1)

    h = 0.35 * cont + 0.3 * mtn * ss(0.45, 0.75, cont) + 0.02 * det + 0.004 * fine - 0.06 * hot
    rock = ramp(nrm(det + 0.5 * mtn + 0.2 * fine), [
        (0.0, (0.03, 0.025, 0.025)), (0.4, (0.07, 0.06, 0.055)),
        (0.75, (0.13, 0.11, 0.10)), (1.0, (0.24, 0.21, 0.19))])
    ash = ss(0.2, 0.6, fbm(warp(P, 0.2, 2, 3, 4012), 2.0, 5, 4013)) * ss(0.4, 0.6, cont)
    c = lerp(rock, col(0.30, 0.28, 0.27), ash * 0.5)
    # scorched reddish crust around the lava
    near = blur(hot, max(2, W // 512))
    c = lerp(c, col(0.25, 0.08, 0.03), ss(0.05, 0.4, near) * 0.7)
    lava = ramp(nrm(det + fine * 0.5), [(0.0, (0.55, 0.10, 0.02)), (0.6, (0.90, 0.32, 0.04)),
                                         (1.0, (1.0, 0.65, 0.15))])
    c = lerp(c, lava, hot)
    c = variation(c, g, 4014, 0.06)
    gp.save_rgb("Lava_Albedo.png", c)
    gp.save_rgb("Lava_Normal.png", normal_map(h, 70.0 * W / 2048, g))

    heat = np.clip(hot + 0.5 * ss(0.15, 0.6, near) * (1 - hot), 0, 1)
    flick = 0.75 + 0.25 * (fbm(P, 30, 3, 4015) + 0.5)
    e = ramp(heat * flick, [(0.0, (0, 0, 0)), (0.3, (0.35, 0.04, 0.0)), (0.7, (1.0, 0.30, 0.02)),
                            (1.0, (1.0, 0.75, 0.25))])
    gp.save_rgb("Lava_Emission.png", e)


# ---------------------------------------------------------------------------
# City planet
# ---------------------------------------------------------------------------


def voronoi3(P, freq, seed, jitter=0.85):
    """3D Voronoi cells cut by the sphere: (id of nearest cell, F2 - F1 edge distance)."""
    R = gp._rot(np.random.default_rng(seed))
    x, y, z = P
    xs = (R[0, 0] * x + R[0, 1] * y + R[0, 2] * z) * freq
    ys = (R[1, 0] * x + R[1, 1] * y + R[1, 2] * z) * freq
    zs = (R[2, 0] * x + R[2, 1] * y + R[2, 2] * z) * freq
    out_id = np.empty(x.shape, F32)
    out_e = np.empty(x.shape, F32)
    step = max(1, 262144 // x.shape[1])
    for r0 in range(0, x.shape[0], step):
        sl = slice(r0, r0 + step)
        X, Y, Z = xs[sl], ys[sl], zs[sl]
        ix, iy, iz = np.floor(X), np.floor(Y), np.floor(Z)
        f1 = np.full(X.shape, 9.0, F32)
        f2 = np.full(X.shape, 9.0, F32)
        best = np.zeros(X.shape, F32)
        for dx in (-1, 0, 1):
            for dy in (-1, 0, 1):
                for dz in (-1, 0, 1):
                    cx, cy, cz = ix + dx, iy + dy, iz + dz
                    px = cx + 0.5 + jitter * (hash3(cx, cy, cz, seed) - 0.5)
                    py = cy + 0.5 + jitter * (hash3(cx, cy, cz, seed + 1) - 0.5)
                    pz = cz + 0.5 + jitter * (hash3(cx, cy, cz, seed + 2) - 0.5)
                    d = np.sqrt((X - px) ** 2 + (Y - py) ** 2 + (Z - pz) ** 2).astype(F32)
                    closer = d < f1
                    f2 = np.where(closer, f1, np.minimum(f2, d))
                    best = np.where(closer, hash3(cx, cy, cz, seed + 3), best)
                    f1 = np.where(closer, d, f1)
        out_id[sl] = best
        out_e[sl] = (f2 - f1)
    return out_id, out_e


def gen_city():
    """Planet-wide city: no visible grid - organic sprawl, glittering lights, rivers of traffic."""
    g = grid()
    P = g.P
    # urban fabric: two tiny, differently rotated building lattices (a few pixels each) look like noise up close
    s1, e1 = cells3(warp(P, 0.002, 20.0, 2, 5000), W * 0.11, 5001)
    s2, e2 = cells3(warp(P, 0.002, 20.0, 2, 5010), W * 0.05, 5002)
    grain = 0.55 * s1 + 0.45 * s2
    # districts and mega-cores are fractal blobs, not cells
    wp = warp(P, 0.35, 1.4, 4, 5003)
    density = nrm(fbm(wp, 1.6, 8, 5004))
    district = nrm(fbm(warp(P, 0.25, 3.0, 3, 5005), 4.0, 6, 5006))
    core = ss(0.66, 0.92, density + 0.15 * (district - 0.5))
    # winding traffic arteries along zero crossings of warped noise (no straight lines)
    aw = warp(P, 0.12, 3.0, 4, 5007)
    art1 = lines(fbm(aw, 3.0, 5, 5008), 0.012)
    art2 = lines(fbm(aw, 8.0, 4, 5009), 0.010) * 0.8
    art3 = lines(fbm(warp(P, 0.05, 9.0, 3, 5011), 22.0, 3, 5012), 0.016) * 0.55
    artery = np.clip(np.maximum(np.maximum(art1, art2), art3), 0, 1)
    # canyons between tower ridges and darker industrial belts
    canyon = ss(0.55, 0.8, nrm(ridged(warp(P, 0.2, 2.0, 3, 5013), 5.0, 6, 5014)))
    ind = ss(0.32, 0.12, density)

    base = ramp(np.clip(0.35 * district + 0.65 * grain, 0, 1), [
        (0.0, (0.22, 0.22, 0.23)), (0.3, (0.38, 0.38, 0.38)),
        (0.65, (0.55, 0.55, 0.54)), (1.0, (0.74, 0.74, 0.73))])
    c = base * lerp(np.broadcast_to(col(1.04, 0.99, 0.92), base.shape),
                                  np.broadcast_to(col(0.94, 0.97, 1.04), base.shape), ss(0.3, 0.7, district))
    c = lerp(c, c * 1.3, core * ss(0.5, 0.9, s1) * 0.7)               # pale tower clusters in the cores
    c = lerp(c, c * 0.7, canyon * 0.45)
    c = lerp(c, c * col(0.85, 0.75, 0.66), ind * 0.6)
    c = lerp(c, c * 0.6, artery * 0.5)
    pole = ss(0.88, 0.95, np.abs(P[1]) + 0.05 * fbm(P, 6, 3, 5015))
    c = lerp(c, col(0.86, 0.89, 0.93), pole)
    c = variation(c, g, 5016, 0.08, (1.03, 0.98, 0.93))
    gp.save_rgb("City_Albedo.png", c)

    h = 0.4 * grain + 0.4 * core * s1 - 0.3 * canyon - 0.2 * artery
    gp.save_rgb("City_Normal.png", normal_map(h.astype(F32), 4.0 * W / 2048, g))

    pop = ss(0.12, 0.8, density)
    sparkle = ss(0.72, 1.0, hash3(np.floor(s1 * 1e6), np.floor(s2 * 1e6), 0 * s1, 5017))
    glow = blur(pop * pop, max(2, W // 400))                          # soft sky-glow over dense areas
    dark = ss(0.35, 0.15, density)                                    # unlit gaps between the megablocks
    lights = (sparkle * (0.1 + 0.9 * pop) * (1 - 0.7 * canyon)
              + artery * (0.25 + 0.9 * pop) + glow * 0.12 + core * 0.12) * (1 - dark)
    lights *= (1 - pole) * (1 - 0.6 * ind)
    hue = ss(0.25, 0.85, fbm(P, 3.0, 4, 5018) + 0.5)
    warm = lerp(np.broadcast_to(col(1.0, 0.70, 0.38), c.shape), np.broadcast_to(col(1.0, 0.92, 0.75), c.shape), hue)
    e = lerp(warm, np.broadcast_to(col(0.70, 0.82, 1.0), c.shape), ss(0.8, 0.97, s2) * 0.5)
    e = e * np.clip(lights, 0, 1.3)[..., None]
    gp.save_rgb("City_Emission.png", e * 0.85)


# ---------------------------------------------------------------------------
# Gas giant with a cloud city vibe
# ---------------------------------------------------------------------------


def gen_gas():
    g = grid()
    P = g.P
    storms = [((0.7, -0.25, 0.65), 0.09, 4.0), ((-0.4, 0.35, 0.85), 0.07, -4.5),
              ((0.2, 0.15, -0.95), 0.06, 4.0), ((-0.8, -0.45, -0.3), 0.08, -3.5)]
    sp = swirl(warp(P, 0.06, 3.0, 4, 6000, stretch=(1, 0.3, 1)), storms)
    lat = np.arcsin(np.clip(sp[1], -1, 1))
    turb = fbm(sp, 4.0, 7, 6001, stretch=(0.35, 3.0, 0.35))
    b = lat * 7.5 + turb * 0.9 + fbm(sp, 1.5, 4, 6002, stretch=(0.3, 2, 0.3)) * 1.4
    band = 0.5 + 0.5 * np.sin(b * 2.0) * 0.6 + 0.25 * np.sin(b * 5.3 + 1.0) + 0.1 * np.sin(b * 13.0)
    t = nrm(band)
    c = ramp(t, [(0.0, (0.78, 0.50, 0.40)), (0.25, (0.90, 0.66, 0.50)),
                 (0.5, (0.96, 0.80, 0.64)), (0.75, (0.99, 0.90, 0.78)), (1.0, (1.0, 0.96, 0.90))])
    # fine wispy streaks along the bands
    wisp = fbm(sp, 12.0, 4, 6003, stretch=(0.3, 5.0, 0.3))
    c *= (0.95 + 0.10 * wisp)[..., None]
    # white oval storms
    for i, (cc, r, _) in enumerate(storms):
        cv = np.asarray(cc, F32)
        cv /= np.linalg.norm(cv)
        d = P[0] * cv[0] + P[1] * cv[1] + P[2] * cv[2]
        th = np.sqrt(2.0 * np.maximum(1.0 - d, 0.0))
        m = ss(r * 1.3, r * 0.5, th)
        c = lerp(c, col(1.0, 0.97, 0.93) if i % 2 == 0 else col(0.85, 0.55, 0.45), m * 0.7)
    pole = ss(0.75, 0.95, np.abs(P[1]))
    c = lerp(c, c * col(0.85, 0.80, 0.82), pole * 0.6)
    c = variation(c, g, 6004, 0.04, (1.02, 0.94, 0.9))
    gp.save_rgb("GasGiant_Albedo.png", c)

    # thin, faint ring
    rw = 1024
    r = np.linspace(0, 1, rw)
    rr = np.random.default_rng(6005)
    dens = 0.25 * ss(0.05, 0.15, r) * ss(0.55, 0.45, r) + 0.55 * ss(0.58, 0.62, r) * ss(0.85, 0.8, r)
    ringlets = sum(np.sin(r * f * 2 * np.pi + rr.uniform(0, 6.28)) * f ** -0.4 for f in [29, 53, 97, 151, 233])
    dens *= np.clip(1 + 0.3 * ringlets + 0.3 * np.convolve(rr.normal(size=rw), np.ones(3) / 3, "same"), 0.1, 1.6)
    dens = np.clip(dens, 0, 1) * 0.8
    rgba = np.zeros((64, rw, 4), F32)
    rgba[..., :3] = (np.array([0.95, 0.85, 0.75])[None] * (0.85 + 0.15 * dens)[:, None]).astype(F32)[None]
    rgba[..., 3] = dens[None].astype(F32)
    gp.save_rgba("GasRing.png", rgba)


PLANETS = {"dune": gen_dune, "ice": gen_ice, "forest": gen_forest,
           "lava": gen_lava, "city": gen_city, "gas": gen_gas}


def main(argv):
    names = [a.lower() for a in argv] or list(PLANETS)
    bad = [n for n in names if n not in PLANETS]
    if bad:
        sys.exit(f"Unknown planet(s): {bad}. Choose from: {' '.join(PLANETS)}")
    os.makedirs(OUT, exist_ok=True)
    for n in names:
        t0 = time.time()
        print(f"[{n}] generating {W}x{H}...", flush=True)
        PLANETS[n]()
        print(f"[{n}] done in {time.time() - t0:.1f}s", flush=True)


if __name__ == "__main__":
    main(sys.argv[1:])

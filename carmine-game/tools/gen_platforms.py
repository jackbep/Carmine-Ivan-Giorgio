#!/usr/bin/env python3
"""Genera le texture delle piattaforme (corpo tileabile, due terminali, asse one-way) per ogni bioma.

Griglia pixel art: 1 pixel d'arte = 2x2 pixel di mondo (come lo sprite del personaggio).
- body.png   : 64x14 (32x7 pixel d'arte), ripetibile in orizzontale senza giunture
- cap_l.png  : 10x14 (terminale sinistro)    cap_r.png: specchiato
- plank.png  : 32x7  (asse sottile one-way, spessore 7 px di mondo)
"""
import os
import random
import sys

from PIL import Image

OUT = sys.argv[1] if len(sys.argv) > 1 else "resources/sprites/platforms"

BODY_W, BODY_H = 32, 7  # pixel d'arte
CAP_W = 5
PLANK_W = 16


def hx(s, a=255):
    s = s.lstrip("#")
    return (int(s[0:2], 16), int(s[2:4], 16), int(s[4:6], 16), a)


CLEAR = (0, 0, 0, 0)


class Tile:
    def __init__(self, w, h, fill=CLEAR):
        self.w, self.h = w, h
        self.px = [[fill for _ in range(w)] for _ in range(h)]

    def put(self, x, y, c):
        if 0 <= y < self.h:
            self.px[y][x % self.w] = c

    def get(self, x, y):
        return self.px[y][x % self.w]

    def fill_row(self, y, c):
        for x in range(self.w):
            self.put(x, y, c)

    def image(self, sx=2, sy=2):
        im = Image.new("RGBA", (self.w, self.h))
        for y in range(self.h):
            for x in range(self.w):
                im.putpixel((x, y), self.px[y][x])
        return im.resize((self.w * sx, self.h * sy), Image.NEAREST)


# ---------------------------------------------------------------- BIOMI --

def obsidian_cyan(rng):
    base, hi, lo, deep = hx("#141720"), hx("#1d2232"), hx("#0f1118"), hx("#0a0b0e")
    edge, rivet = hx("#262b3b"), hx("#323a50")
    cy_dim, cy = hx("#1d6571"), hx("#38f2ff")
    t = Tile(BODY_W, BODY_H, base)
    t.fill_row(0, edge)
    t.fill_row(1, hi)
    t.fill_row(5, lo)
    t.fill_row(6, deep)
    # pannelli metallici: giunture ogni 8 pixel con smusso chiaro
    for sx in range(0, BODY_W, 8):
        for y in range(1, 6):
            t.put(sx, y, deep)
            t.put(sx + 1, y, hi if y > 1 else edge)
        # rivetti
        t.put(sx + 3, 3, rivet)
        t.put(sx + 6, 3, rivet)
        t.put(sx + 3, 4, lo)
        t.put(sx + 6, 4, lo)
    # led / finestrelle luminose, rade come le luci della citta' nello sfondo
    for x, y in ((12, 2), (27, 3)):
        t.put(x, y, cy)
        t.put(x, y + 1, cy_dim)
    for x in (5, 20):
        t.put(x, 4, cy_dim)
    # linea di servizio scura
    for x in range(10, 16):
        t.put(x, 4, lo)
    return t


def graphite_mint(rng):
    stone, stone_hi, mortar = hx("#1a2420"), hx("#23332d"), hx("#0c1210")
    base, speck = hx("#131b18"), hx("#0f1613")
    moss_d, moss, moss_b = hx("#1b5238"), hx("#2f8a5c"), hx("#4ef29b")
    t = Tile(BODY_W, BODY_H, mortar)
    # mattoni sfalsati: righe 1-3 e 4-5
    def brick(x0, x1, y0, y1):
        for y in range(y0, y1 + 1):
            for x in range(x0, x1 + 1):
                t.put(x, y, stone)
        for x in range(x0, x1 + 1):
            t.put(x, y0, stone_hi)
        for y in range(y0, y1 + 1):
            t.put(x0, y, stone_hi if y == y0 else stone)
    for bx in range(0, BODY_W, 8):
        brick(bx + 1, bx + 7, 1, 3)
    for bx in range(0, BODY_W, 8):
        brick(bx + 5, bx + 11, 4, 5)
    t.fill_row(0, stone_hi)
    t.fill_row(6, mortar)
    # macchioline di pietra
    for _ in range(9):
        t.put(rng.randrange(BODY_W), rng.randrange(1, 6), speck)
    # muschio che cola dal bordo superiore (sotto la riga d'accento)
    drips = [(2, 2), (3, 1), (9, 3), (10, 2), (15, 1), (21, 2), (22, 1), (22, 3), (28, 2), (29, 1)]
    for x, d in drips:
        for y in range(1, 1 + d):
            t.put(x, y, moss_d if y > 1 else moss)
    t.put(3, 1, moss_b)
    t.put(15, 1, moss_b)
    t.put(29, 1, moss_b)
    return t


def void_amber(rng):
    sand_l, s1, s2, s3 = hx("#3a2f22"), hx("#2e261c"), hx("#26201a"), hx("#1f1a14")
    s4, deep = hx("#1a160f"), hx("#120f0a")
    strata, peb_l = hx("#3d3226"), hx("#473a2b")
    amb_d, amb = hx("#6b4d1a"), hx("#ffbe3b")
    t = Tile(BODY_W, BODY_H, s2)
    t.fill_row(0, sand_l)
    t.fill_row(1, s1)
    t.fill_row(2, s2)
    t.fill_row(3, s3)
    t.fill_row(4, s4)
    t.fill_row(5, s4)
    t.fill_row(6, deep)
    # vena di strato ondulata (chiude su se stessa: tileabile)
    wave = [0, 0, 0, 1, 1, 1, 1, 0] * 4
    for x in range(BODY_W):
        t.put(x, 3 + wave[x], strata)
    for x in range(0, BODY_W, 2):
        t.put(x, 2, s1)
    # ciottoli e granelli
    for _ in range(10):
        t.put(rng.randrange(BODY_W), rng.randrange(1, 6), rng.choice((peb_l, deep, strata)))
    # bagliori ambra
    for x, y in ((6, 4), (19, 2), (26, 5)):
        t.put(x, y, amb_d)
    t.put(13, 4, amb)
    t.put(13, 5, amb_d)
    return t


def monolith_violet(rng):
    base, soft, line = hx("#181421"), hx("#1d1829"), hx("#2d253d")
    top, deep = hx("#2d253d"), hx("#100d17")
    gl_d, gl = hx("#5b4a86"), hx("#b88cff")
    t = Tile(BODY_W, BODY_H, base)
    for y in range(BODY_H):
        for x in range(BODY_W):
            d = (x + y) % 8
            if d == 0:
                t.put(x, y, line)
            elif d == 1:
                t.put(x, y, soft)
    t.fill_row(0, top)
    t.fill_row(1, soft)
    t.fill_row(6, deep)
    # faccette chiare che richiamano i monoliti sospesi
    for sx in (4, 20):
        t.put(sx, 2, gl_d)
        t.put(sx + 1, 3, gl_d)
    t.put(12, 4, gl)
    t.put(28, 3, gl)
    t.put(28, 4, gl_d)
    return t


def crimson_deathrun(rng):
    base, col, deep = hx("#1c0f13"), hx("#26141a"), hx("#12080b")
    edge = hx("#3d1c25")
    crack, crack_h, ember = hx("#5a1a28"), hx("#8a2236"), hx("#ff3b5c")
    t = Tile(BODY_W, BODY_H, base)
    # colonne di basalto
    for sx in range(0, BODY_W, 6):
        for y in range(1, 6):
            t.put(sx, y, deep)
            t.put(sx + 1, y, col)
    t.fill_row(0, edge)
    t.fill_row(1, col)
    t.fill_row(5, deep)
    # crepe di lava a zig-zag
    for sx, path in ((3, [1, 2, 2, 3, 3, 4, 5]), (21, [1, 1, 2, 3, 3, 4, 5])):
        x = sx
        for i, y in enumerate(path):
            t.put(x, y, crack)
            if y >= 3:
                t.put(x + 1, y, crack_h)
            if i % 2 == 0:
                x += 1
    t.put(5, 3, ember)
    t.put(23, 4, ember)
    t.put(13, 3, crack_h)
    # sotto frastagliato: punte di 1 pixel d'arte che pendono
    spikes = [1, 0, 1, 1, 0, 0, 1, 0, 1, 1, 1, 0, 0, 1, 0, 0] * 2
    for x in range(BODY_W):
        t.put(x, 6, deep if spikes[x] else CLEAR)
    return t


def inverse_violet(rng):
    base, scan, line = hx("#181421"), hx("#1c1726"), hx("#2d253d")
    neon_d, neon = hx("#4b3a80"), hx("#b88cff")
    mag, deep = hx("#d45fd0"), hx("#0f0b16")
    t = Tile(BODY_W, BODY_H, base)
    for y in range(BODY_H):
        for x in range(BODY_W):
            if y % 2 == 0:
                t.put(x, y, scan)
    # griglia synthwave: verticali ogni 8, orizzontale neon al centro
    for sx in range(0, BODY_W, 8):
        for y in range(1, 6):
            t.put(sx, y, line)
    for x in range(BODY_W):
        t.put(x, 3, neon_d)
    for sx in range(0, BODY_W, 8):
        t.put(sx, 3, neon)
    t.put(14, 3, mag)
    t.put(27, 3, mag)
    t.fill_row(0, line)
    t.fill_row(5, scan)
    t.fill_row(6, deep)
    return t


BIOMES = {
    "01_obsidian_cyan": (obsidian_cyan, "#38f2ff"),
    "02_graphite_mint": (graphite_mint, "#4ef29b"),
    "03_void_amber": (void_amber, "#ffbe3b"),
    "04_monolith_violet": (monolith_violet, "#b88cff"),
    "05_crimson_deathrun": (crimson_deathrun, "#ff3b5c"),
    "06_inverse_violet": (inverse_violet, "#b88cff"),
}


# ------------------------------------------------------ terminali & asse --

def make_cap(body, key):
    """Terminale sinistro: prime colonne del corpo + smusso e dettaglio del bioma."""
    c = Tile(CAP_W, BODY_H, CLEAR)
    for y in range(BODY_H):
        for x in range(CAP_W):
            c.put(x, y, body.get(x + 2, y))
    border = {
        "01_obsidian_cyan": hx("#0a0b0e"),
        "02_graphite_mint": hx("#0c1210"),
        "03_void_amber": hx("#120f0a"),
        "04_monolith_violet": hx("#100d17"),
        "05_crimson_deathrun": hx("#12080b"),
        "06_inverse_violet": hx("#0f0b16"),
    }[key]
    for y in range(1, BODY_H):
        c.put(0, y, border)
    # angoli inferiori arrotondati
    c.put(0, 6, CLEAR)
    c.put(1, 6, border)
    if key == "01_obsidian_cyan":
        c.put(2, 3, hx("#1d6571"))
        c.put(2, 4, hx("#1d6571"))
        c.put(1, 2, hx("#323a50"))
    elif key == "02_graphite_mint":
        for x in range(0, 3):
            c.put(x, 1, hx("#2f8a5c"))
        c.put(0, 2, hx("#1b5238"))
        c.put(1, 2, hx("#1b5238"))
        c.put(0, 3, hx("#1b5238"))
    elif key == "03_void_amber":
        c.put(0, 1, CLEAR)
        c.put(0, 5, CLEAR)
        c.put(1, 5, hx("#473a2b"))
        c.put(0, 6, CLEAR)
    elif key == "04_monolith_violet":
        c.put(0, 1, CLEAR)
        c.put(0, 5, CLEAR)
        c.put(1, 6, CLEAR)
        c.put(1, 3, hx("#b88cff"))
        c.put(2, 4, hx("#5b4a86"))
    elif key == "05_crimson_deathrun":
        for y in (4, 5):
            c.put(0, y, CLEAR)
        c.put(1, 6, CLEAR)
        c.put(1, 3, hx("#ff3b5c"))
        c.put(2, 3, hx("#8a2236"))
    elif key == "06_inverse_violet":
        for y in range(1, 6):
            c.put(0, y, hx("#b88cff"))
        c.put(1, 3, hx("#d45fd0"))
    return c


def mirror(tile):
    m = Tile(tile.w, tile.h, CLEAR)
    for y in range(tile.h):
        for x in range(tile.w):
            m.px[y][tile.w - 1 - x] = tile.px[y][x]
    return m


def make_plank(key, accent):
    """Asse sottile one-way: 16 celle larghe 2 px x 7 righe da 1 px = 32x7."""
    pal = {
        "01_obsidian_cyan": ("#3a4460", "#2a3144", "#0d0f15", "#38f2ff"),
        "02_graphite_mint": ("#3a5448", "#2a3d34", "#0c1210", "#4ef29b"),
        "03_void_amber": ("#54442f", "#3d3223", "#120f0a", "#ffbe3b"),
        "04_monolith_violet": ("#4a3c68", "#352b4a", "#100d17", "#b88cff"),
        "05_crimson_deathrun": ("#5a2a37", "#3f1f29", "#12080b", "#ff3b5c"),
        "06_inverse_violet": ("#4a3c68", "#352b4a", "#0f0b16", "#d45fd0"),
    }[key]
    hi, mid, lo, mark = (hx(c) for c in pal)
    t = Tile(PLANK_W, 7, mid)
    for x in range(PLANK_W):
        t.put(x, 1, hi)
        t.put(x, 4, lo)
        t.put(x, 5, lo)
        t.put(x, 6, lo)
        t.put(x, 0, hi)
    for sx in range(0, PLANK_W, 8):
        for y in range(1, 5):
            t.put(sx, y, lo)  # giunto
    t.put(4, 2, mark)
    t.put(4, 3, mark)
    t.put(12, 2, mark)
    t.put(12, 3, mark)
    return t


# ------------------------------------------------------------------ main --

def main():
    os.makedirs(OUT, exist_ok=True)
    for i, (key, (fn, accent)) in enumerate(BIOMES.items()):
        rng = random.Random(1000 + i)
        body = fn(rng)
        cap_l = make_cap(body, key)
        cap_r = mirror(cap_l)
        plank = make_plank(key, accent)
        d = os.path.join(OUT, key)
        os.makedirs(d, exist_ok=True)
        body.image(2, 2).save(os.path.join(d, "body.png"))
        cap_l.image(2, 2).save(os.path.join(d, "cap_l.png"))
        cap_r.image(2, 2).save(os.path.join(d, "cap_r.png"))
        plank.image(2, 1).save(os.path.join(d, "plank.png"))
        print("ok", key)


if __name__ == "__main__":
    main()

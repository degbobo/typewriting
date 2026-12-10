"""Build base-Regular.ttf from the project's Courier Prime specimen with FontTools."""

import math
import random
from pathlib import Path
from string import ascii_letters, digits

from fontTools.feaLib.builder import addOpenTypeFeaturesFromString
from fontTools.pens.basePen import BasePen
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.ttLib import TTFont


FONTS = Path(__file__).resolve().parents[1]
SOURCE = FONTS.parents[1] / "output/font-comparison/fonts/CourierPrime-Regular.ttf"


class DieOutline(BasePen):
    """Sample the die at a finer interval than the ribbon texture (2048 UPM)."""

    def __init__(self, glyphs):
        super().__init__(glyphs)
        self.contours = []

    def _moveTo(self, p):
        self.contours.append([complex(*p)])

    def _lineTo(self, p):
        points = self.contours[-1]
        start, end = points[-1], complex(*p)
        steps = max(1, math.ceil(abs(end - start) / 24))
        points.extend(start + (end - start) * (i / steps) for i in range(1, steps + 1))

    def _qCurveToOne(self, control, end):
        points = self.contours[-1]
        a, b, c = points[-1], complex(*control), complex(*end)
        steps = max(1, math.ceil((abs(b - a) + abs(c - b)) / 24))
        for i in range(1, steps + 1):
            t = i / steps
            points.append(a * (1 - t)**2 + 2 * b * t * (1 - t) + c * t*t)

    def _closePath(self):
        points = self.contours[-1]
        if abs(points[-1] - points[0]) > .01:
            self._lineTo((points[0].real, points[0].imag))
        points.pop()


def ribbon_fleck(pen, outlines, rng):
    """Let a small fibre interrupt the ink inside a broad stroke."""
    low = min(p.imag for points in outlines for p in points)
    high = max(p.imag for points in outlines for p in points)
    if high - low < 200:
        return
    y = rng.uniform(low + 50, high - 50)

    def ink_intervals(height):
        crossings = []
        for points in outlines:
            for i, a in enumerate(points):
                b = points[i - 1]
                if (a.imag > height) != (b.imag > height):
                    crossings.append(a.real + (b.real - a.real) * (height - a.imag) / (b.imag - a.imag))
        crossings.sort()
        return list(zip(crossings[::2], crossings[1::2]))

    bands = [ink_intervals(y + dy) for dy in (-23, 0, 23)]
    for left, right in sorted(bands[1], key=lambda span: span[0] - span[1]):
        x = (left + right) / 2
        if all(any(a + 32 < x < b - 32 for a, b in band) for band in bands):
            x, y = round(x), round(y)
            pen.moveTo((x - 25, y - 8))
            pen.qCurveTo((x - 8, y - 16), (x + 24, y + 5), (x + 21, y + 10))
            pen.qCurveTo((x + 6, y + 17), (x - 28, y), (x - 25, y - 8))
            pen.closePath()
            break


def impression(contours, name, advance):
    rng = random.Random("base-1/" + name)
    pressure = rng.uniform(13, 31)
    if name.endswith(".light"):
        pressure -= 12
    elif name.endswith(".dark"):
        pressure += 14
    vertical = rng.uniform(-13, 13)
    slope = rng.uniform(-.012, .012)
    phase = [rng.uniform(0, math.tau) for _ in range(3)]
    pen = TTGlyphPen(None)
    outlines = []

    def xy(p):
        return round(p.real), round(p.imag)

    for contour in contours:
        points = []
        for i, p in enumerate(contour):
            tangent = contour[(i + 1) % len(contour)] - contour[i - 1]
            normal = 1j * tangent / abs(tangent) if tangent else 0j
            x, y = p.real, p.imag
            # Ink pools along some edges and breaks at the scale of ribbon fibres.
            pool = 10 * math.sin(x / 75 + y / 106 + phase[0])
            grain = 7 * math.sin(y / 24 - x / 39 + phase[1]) + rng.uniform(-9, 9)
            dry = max(0, math.sin(x / 52 + y / 43 + phase[2]))**8
            p += normal * (pressure + pool + grain - 48 * dry)
            x = (p.real - advance / 2) * .966 + advance / 2
            y = p.imag * .970 + vertical + (x - advance / 2) * slope
            points.append(complex(x, y))
        if len(points) < 3:
            continue
        outlines.append(points)
        # Round the sampled edges, including the corners of the metal serifs.
        pen.moveTo(xy((points[-1] + points[0]) / 2))
        pen.qCurveTo(*(xy(p) for p in points), xy((points[-1] + points[0]) / 2))
        pen.closePath()
    if outlines and rng.random() < .55:
        ribbon_fleck(pen, outlines, rng)
    return pen.glyph()


def build():
    source = TTFont(SOURCE)
    font = TTFont(SOURCE, recalcTimestamp=False)
    glyphs = source.getGlyphSet()
    cmap = source.getBestCmap()
    keys = [cmap[ord(c)] for c in ascii_letters + digits]
    order = source.getGlyphOrder().copy()
    for name in source.getGlyphOrder():
        pen = DieOutline(glyphs)
        glyphs[name].draw(pen)
        advance = source["hmtx"][name][0]
        strikes = [name]
        if name in keys:
            strikes.extend([name + ".light", name + ".dark"])
            order.extend(strikes[1:])
        for strike in strikes:
            glyph = impression(pen.contours, strike, advance)
            font["glyf"][strike] = glyph
            glyph.recalcBounds(font["glyf"])
            font["hmtx"][strike] = (advance, getattr(glyph, "xMin", 0))
    font.setGlyphOrder(order)
    for table in ("fpgm", "prep", "cvt ", "DSIG", "GDEF", "GSUB"):
        del font[table]
    font["gasp"].gaspRange = {65535: 10}
    font["head"].flags &= ~0x18
    font["head"].fontRevision = 1.0

    # The previous key selects the next strike. Runs of one key cycle through all three.
    def group(names):
        return "[" + " ".join(names) + "]"

    feature = ["languagesystem DFLT dflt;", "languagesystem latn dflt;"]
    for suffix in ("light", "dark"):
        feature.append(f"lookup {suffix} {{ sub {group(keys)} by {group([k + '.' + suffix for k in keys])}; }} {suffix};")
    feature.extend([
        "feature calt {",
        f"sub {group([k + '.light' for k in keys])} {group(keys)}' lookup dark;",
        f"sub {group(keys)} {group(keys)}' lookup light;",
        "} calt;",
    ])
    addOpenTypeFeaturesFromString(font, "\n".join(feature))
    names = font["name"]
    # Preserve the original author, copyright and license in the standalone TTF.
    values = {1: "base", 2: "Regular", 3: "base-Regular-1.000", 4: "base Regular",
              5: "Version 1.000", 6: "base-Regular",
              10: "A ribbon-struck adaptation of Courier Prime. Modified outlines and contextual impressions."}
    for platform, encoding, language in {(n.platformID, n.platEncID, n.langID) for n in names.names}:
        for number, value in values.items():
            names.setName(value, number, platform, encoding, language)
    for number in (8, 11):
        names.removeNames(nameID=number)
    font.save(FONTS / "base-Regular.ttf")


if __name__ == "__main__":
    build()

"""Makes src/fonts/worn.woff2 from Courier Prime: letters sit slightly high, low or tilted, as on an old machine.

Every letter has a fixed misalignment (its typebar is bent) plus three small variations per strike. A 'calt' feature
steps through the variations letter by letter, so the page needs no extra markup. Needs: pip install fonttools brotli
"""
import math, pathlib, random
from fontTools.feaLib.builder import addOpenTypeFeaturesFromString
from fontTools.misc.transform import Transform
from fontTools.pens.recordingPen import DecomposingRecordingPen
from fontTools.pens.transformPen import TransformPen
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.ttLib import TTFont

folder = pathlib.Path(__file__).parent / "fonts"
font = TTFont(folder / "courier-prime-latin-400-normal.woff2")
rng = random.Random(1961)
em, glyphs, cmap = font["head"].unitsPerEm, font.getGlyphSet(), font.getBestCmap()
visible = sorted({name for code, name in cmap.items() if code > 32 and font["glyf"][name].numberOfContours})
outlines = {}
for name in visible:
    outlines[name] = DecomposingRecordingPen(glyphs)
    glyphs[name].draw(outlines[name])

order = list(font.getGlyphOrder())
def moved(name, dx, dy, angle):
    width = font["hmtx"][name][0]
    pen = TTGlyphPen(None)
    turn = Transform().translate(width / 2 + dx, em * 0.25 + dy).rotate(math.radians(angle)).translate(-width / 2, -em * 0.25)
    outlines[name].replay(TransformPen(pen, turn))
    return pen.glyph()

for name in visible:
    bent = rng.gauss(0, 0.004) * em, rng.gauss(0, 0.011) * em, rng.gauss(0, 0.55)
    for number in range(4):
        dx, dy, angle = (b + rng.gauss(0, s) for b, s in zip(bent, (0.003 * em, 0.0045 * em, 0.25)))
        target = name if number == 0 else f"{name}.s{number}"
        glyph = moved(name, dx, max(-0.024 * em, min(0.024 * em, dy)), max(-1.3, min(1.3, angle)))
        width = font["hmtx"][name][0]
        if number:
            order.append(target)
        font["glyf"].glyphs[target] = glyph
        glyph.recalcBounds(font["glyf"])
        font["hmtx"].metrics[target] = (width, glyph.xMin)
font.setGlyphOrder(order)
font["glyf"].glyphOrder = order

group = lambda number: " ".join(name if number == 0 else f"{name}.s{number}" for name in visible)
features = "\n".join(f"@s{n} = [{group(n)}];" for n in range(4)) + "\nfeature calt {\n"
features += "\n".join(f"  sub @s{n} @s0' by @s{n + 1};" for n in range(3)) + "\n} calt;\n"
for table in ("GSUB", "GPOS", "GDEF", "fpgm", "prep", "cvt ", "gasp", "hdmx", "DSIG"):
    if table in font:
        del font[table]
addOpenTypeFeaturesFromString(font, features)
for record in font["name"].names:
    if record.nameID in (1, 3, 4, 6, 16):
        record.string = "TypewriterWorn"
font.flavor = "woff2"
font.save(folder / "worn.woff2")

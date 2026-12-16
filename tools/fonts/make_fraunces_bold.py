import sys
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont
src, dst = sys.argv[1:]
font = TTFont(src)
axes = {a.axisTag:a.defaultValue for a in font["fvar"].axes}
print("SOURCE_AXES", axes)
axes.update(wght=700, opsz=72, SOFT=0, WONK=1)
for a in font["fvar"].axes:
    assert a.minValue <= axes[a.axisTag] <= a.maxValue
static = instantiateVariableFont(font, axes, inplace=False, updateFontNames=True)
assert "fvar" not in static
static["OS/2"].usWeightClass = 700
cmap = static.getBestCmap()
assert all(ord(c) in cmap for c in "İıŞşĞğÇçÖöÜü")
print("FAMILY", static["name"].getDebugName(1), "TYPOGRAPHIC", static["name"].getDebugName(16), "STYLE", static["name"].getDebugName(2))
static.save(dst)
print("STATIC_FONT_PASS")
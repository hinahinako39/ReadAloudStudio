"""Build Stefn icon assets: SVG masters (text outlined), PNG sizes, multi-size .ico, preview sheet."""
import io
import sys
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont
from fontTools.pens.svgPathPen import SVGPathPen
from fontTools.pens.transformPen import TransformPen
import cairosvg
from PIL import Image

FONT, OUT = sys.argv[1], sys.argv[2]
CAP, BASELINE, WAVE_Y = 44, 89, 101

inst = instantiateVariableFont(TTFont(FONT), {"wght": 700, "opsz": 72})
gs, cmap, upm = inst.getGlyphSet(), inst.getBestCmap(), inst["head"].unitsPerEm
scale = CAP / inst["OS/2"].sCapHeight
names = [cmap[ord(c)] for c in "St"]
widths = [inst["hmtx"][n][0] * scale for n in names]
x = 80 - sum(widths) / 2
d = ""
for n, w in zip(names, widths):
    pen = SVGPathPen(gs)
    gs[n].draw(TransformPen(pen, (scale, 0, 0, -scale, x, BASELINE)))
    d += pen.getCommands() + " "
    x += w
d = d.strip()

BUBBLE = "M34 38 H126 Q136 38 136 48 V102 Q136 112 126 112 H72 L48 132 V112 H34 Q24 112 24 102 V48 Q24 38 34 38 Z"
WAVE = f"M54 {WAVE_Y} q6.5 -5 13 0 t13 0 t13 0 t13 0 t13 0"


def svg(variant):
    sw = {"full": 6, "mid": 7, "small": 10}[variant]
    parts = [
        f'<rect x="4" y="4" width="152" height="152" rx="36" fill="#FAF8F2" stroke="#1B1B1B" stroke-width="{sw}"/>',
        f'<path d="{BUBBLE}" fill="#F7D046" stroke="#1B1B1B" stroke-width="{sw}" stroke-linejoin="round"/>',
    ]
    if variant in ("full", "mid"):
        parts.append(f'<path d="{d}" fill="#1B1B1B"/>')
    if variant == "full":
        parts.append(f'<path d="{WAVE}" stroke="#D9472B" stroke-width="4.5" fill="none" stroke-linecap="round" stroke-linejoin="round"/>')
    return '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 160 160" width="160" height="160">' + "".join(parts) + "</svg>"


variants = {k: svg(k) for k in ("full", "mid", "small")}
for k, v in variants.items():
    open(f"{OUT}/stefn-icon-{k}.svg", "w").write(v)

plan = {16: "small", 20: "small", 24: "small", 32: "mid", 40: "mid", 48: "full", 64: "full", 128: "full", 256: "full", 512: "full"}
imgs = {}
for s, v in plan.items():
    png = cairosvg.svg2png(bytestring=variants[v].encode(), output_width=s, output_height=s)
    imgs[s] = Image.open(io.BytesIO(png)).convert("RGBA")
    if s in (16, 24, 32, 48, 256, 512):
        imgs[s].save(f"{OUT}/stefn-{s}.png")

ico_sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
imgs[256].save(f"{OUT}/stefn.ico", format="ICO", sizes=[(s, s) for s in ico_sizes],
               append_images=[imgs[s] for s in ico_sizes if s != 256])

out = Image.new("RGBA", (760, 280), (248, 246, 240, 255))
x = 20
for s in (256, 128, 64, 48, 32, 24, 16):
    im = imgs[s].resize((180, 180), Image.LANCZOS) if s == 256 else imgs[s]
    out.alpha_composite(im, (x, 20 + (180 - im.size[1]) // 2))
    x += im.size[0] + 24
dark = Image.new("RGBA", (760, 60), (32, 32, 32, 255))
x = 20
for s in (48, 32, 24, 16):
    dark.alpha_composite(imgs[s], (x, (60 - s) // 2))
    x += s + 30
out.alpha_composite(dark, (0, 220))
out.save(f"{OUT}/preview.png")

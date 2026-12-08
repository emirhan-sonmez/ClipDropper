import json
import math
import os
import subprocess
import tempfile
from pathlib import Path

from PIL import Image

TOOLS = Path(__file__).resolve().parent
BRAND = TOOLS.parent
NODE = os.environ.get("BRAND_NODE", str(Path.home() / ".local/opt/node-v24.22.1-linux-x64/bin/node"))
NODE_MODULES = os.environ.get("BRAND_NODE_MODULES", str(Path.home() / ".local/opt/brandtools/node/node_modules"))
FONTS = sorted(str(p) for p in (TOOLS / "fonts").glob("*.ttf"))


def render_many(jobs):
    with tempfile.TemporaryDirectory() as tmp:
        spec = []
        outs = []
        for i, (svg, width) in enumerate(jobs):
            out = os.path.join(tmp, f"{i}.png")
            spec.append({"svg": svg, "width": width, "out": out})
            outs.append(out)
        jf = os.path.join(tmp, "jobs.json")
        Path(jf).write_text(json.dumps(spec))
        env = dict(os.environ, BRAND_NODE_MODULES=NODE_MODULES, BRAND_FONTS=":".join(FONTS))
        subprocess.run([NODE, str(TOOLS / "render.mjs"), jf], check=True, env=env)
        imgs = []
        for o in outs:
            im = Image.open(o)
            im.load()
            imgs.append(im.convert("RGBA"))
        return imgs


def render(svg, width):
    return render_many([(svg, width)])[0]


def svg_doc(body, size=1024, defs="", w=None, h=None):
    w = w or size
    h = h or size
    return (
        f'<svg xmlns="http://www.w3.org/2000/svg" width="{w}" height="{h}" viewBox="0 0 {w} {h}">'
        f"<defs>{defs}</defs>{body}</svg>"
    )


def drop_path(cx, cy, r, tip_y):
    d = cy - tip_y
    a = math.asin(r / d)
    tx = r * math.cos(a)
    ty = r * math.sin(a)
    lx, ly = cx - tx, cy - ty
    rx_, ry_ = cx + tx, cy - ty
    return (
        f"M {cx:.2f} {tip_y:.2f} "
        f"L {rx_:.2f} {ry_:.2f} "
        f"A {r} {r} 0 1 1 {lx:.2f} {ly:.2f} Z"
    )


def squircle_mask(size):
    r = size * 0.2237
    svg = svg_doc(f'<rect width="{size}" height="{size}" rx="{r}" fill="#fff"/>', size)
    return render(svg, size).split()[3]


def to_ico(path, images):
    images = sorted(images, key=lambda im: im.size[0], reverse=True)
    sizes = [im.size for im in images]
    images[0].save(path, format="ICO", sizes=sizes, append_images=images[1:])

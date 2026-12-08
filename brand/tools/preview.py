from PIL import Image, IcoImagePlugin

from brandlib import BRAND

OUT = BRAND / "out/windows"
ICOS = ["app", "tray-idle-dark", "tray-connected-dark", "tray-busy-dark", "tray-idle-light", "tray-connected-light", "tray-busy-light"]
ZOOM = 4
CELL = 48 * ZOOM + 12


def frames(path):
    ico = Image.open(path)
    out = []
    for size in sorted(ico.info["sizes"]):
        ico.size = size
        out.append(ico.copy().convert("RGBA"))
    return out


def main():
    rows = [(name, frames(OUT / f"{name}.ico")) for name in ICOS]
    cols = max(len(f) for _, f in rows)
    sheet = Image.new("RGB", (cols * CELL + 12, len(rows) * 2 * CELL + 12), "#888")
    for r, (name, fr) in enumerate(rows):
        for k, bgc in enumerate(["#F3F3F3", "#202020"]):
            y = 12 + (2 * r + k) * CELL
            for c, im in enumerate(fr):
                w = min(im.size[0], 48) * ZOOM
                z = im.resize((w, w), Image.NEAREST if im.size[0] <= 48 else Image.LANCZOS)
                x = 12 + c * CELL
                sheet.paste(Image.new("RGB", (CELL - 12, CELL - 12), bgc), (x, y))
                sheet.paste(z, (x, y), z)
    sheet.save(BRAND / "concepts/ico-preview.png")


if __name__ == "__main__":
    main()

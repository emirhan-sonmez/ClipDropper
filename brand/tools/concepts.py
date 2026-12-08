from PIL import Image, ImageDraw, ImageFont

from brandlib import BRAND, FONTS, drop_path, render_many, squircle_mask, svg_doc

ACCENT_TOP = "#FF9748"
ACCENT_BOT = "#FF6A1F"
BG_TOP = "#1D1E23"
BG_BOT = "#0C0D10"

DEFS = (
    f'<linearGradient id="bg" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="{BG_TOP}"/><stop offset="1" stop-color="{BG_BOT}"/></linearGradient>'
    f'<linearGradient id="ac" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="{ACCENT_TOP}"/><stop offset="1" stop-color="{ACCENT_BOT}"/></linearGradient>'
    '<linearGradient id="pa" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#F7F5F1"/><stop offset="1" stop-color="#E4E0DA"/></linearGradient>'
)
BG = '<rect width="1024" height="1024" fill="url(#bg)"/>'


def concept_a():
    board = '<rect x="252" y="236" width="520" height="640" rx="104" fill="url(#pa)"/>'
    clip = f'<rect x="372" y="180" width="280" height="120" rx="60" fill="{BG_BOT}"/><rect x="396" y="200" width="232" height="80" rx="40" fill="url(#ac)"/>'
    drop = f'<path d="{drop_path(512, 640, 118, 400)}" fill="url(#ac)" stroke="url(#ac)" stroke-width="24" stroke-linejoin="round"/>'
    return svg_doc(BG + board + clip + drop, defs=DEFS)


def concept_b():
    drop = f'<path d="{drop_path(512, 620, 262, 150)}" fill="url(#ac)" stroke="url(#ac)" stroke-width="40" stroke-linejoin="round"/>'
    clip = f'<path d="M 452 330 L 452 640 A 60 60 0 0 0 572 640 L 572 420" fill="none" stroke="{BG_BOT}" stroke-width="44" stroke-linecap="round" stroke-linejoin="round"/>'
    return svg_doc(BG + drop + clip, defs=DEFS)


def concept_c():
    pc = '<rect x="168" y="252" width="560" height="380" rx="72" fill="none" stroke="#ECE8E2" stroke-width="48"/>'
    gap = f'<rect x="556" y="408" width="300" height="468" rx="84" fill="{BG_BOT}"/>'
    phone = '<rect x="584" y="436" width="244" height="412" rx="60" fill="url(#ac)"/>'
    drop = f'<path d="{drop_path(706, 672, 52, 566)}" fill="{BG_BOT}" stroke="{BG_BOT}" stroke-width="12" stroke-linejoin="round"/>'
    return svg_doc(BG + pc + gap + phone + drop, defs=DEFS)


def main():
    concepts = [("A  Clipboard + drop", concept_a()), ("B  Drop with clip", concept_b()), ("C  PC + phone", concept_c())]
    jobs = []
    for _, svg in concepts:
        jobs += [(svg, 1024), (svg, 32), (svg, 16)]
    imgs = render_many(jobs)
    mask = squircle_mask(1024)
    W, H = 3 * 600 + 80, 820
    sheet = Image.new("RGB", (W, H), "#F2F2F2")
    dark = Image.new("RGB", (W, H // 2), "#2A2A2E")
    d = ImageDraw.Draw(sheet)
    font = ImageFont.truetype(next(f for f in FONTS if "Medium" in f), 28)
    for i, (name, svg) in enumerate(concepts):
        big, s32, s16 = imgs[3 * i: 3 * i + 3]
        big = big.copy()
        big.putalpha(mask)
        x0 = 40 + i * 600
        sheet.paste(big.resize((440, 440), Image.LANCZOS), (x0 + 40, 40), big.resize((440, 440), Image.LANCZOS))
        d.text((x0 + 40, 500), name, fill="#222", font=font)
        for j, bgc in enumerate(["#F2F2F2", "#1F1F22"]):
            y = 560 + j * 120
            d.rectangle([x0 + 30, y - 10, x0 + 560, y + 110], fill=bgc)
            sheet.paste(s16, (x0 + 50, y + 40), s16)
            sheet.paste(s32, (x0 + 90, y + 32), s32)
            z16 = s16.resize((96, 96), Image.NEAREST)
            z32 = s32.resize((96, 96), Image.NEAREST)
            sheet.paste(z16, (x0 + 160, y), z16)
            sheet.paste(z32, (x0 + 280, y), z32)
            a = big.resize((96, 96), Image.LANCZOS)
            sheet.paste(a, (x0 + 420, y), a)
    out = BRAND / "concepts"
    out.mkdir(exist_ok=True)
    sheet.save(out / "sheet.png")
    for i, (_, svg) in enumerate(concepts):
        (out / f"concept-{'abc'[i]}.svg").write_text(svg)


if __name__ == "__main__":
    main()

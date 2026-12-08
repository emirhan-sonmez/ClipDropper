ACCENT = "#FF7A2E"
ACCENT_DARK = "#E2590F"
ACCENT_LIGHT = "#FFA066"
ACCENT_TOP = "#FF9A52"
ACCENT_BOT = "#FF6420"
BG_DARK_TOP = "#1E1F24"
BG_DARK_BOT = "#0C0D10"
BG_DARK = "#121317"
BG_LIGHT = "#F5F3EF"
INK = "#121317"

CX = 512
TIP = 176
CY = 612
R = 250
DROP_STROKE = 30


def drop_d(cx=CX, tip=TIP, cy=CY, r=R, a=70, b=62, c=196):
    return (
        f"M {cx} {tip} C {cx + a} {tip + b} {cx + r} {cy - c} {cx + r} {cy} "
        f"A {r} {r} 0 0 1 {cx - r} {cy} C {cx - r} {cy - c} {cx - a} {tip + b} {cx} {tip} Z"
    )


def clip_d(cx=CX, top=334, bot=770, g=66, end_in=474, end_out=566):
    x0, x1, x2, x3 = cx - 1.5 * g, cx - 0.5 * g, cx + 0.5 * g, cx + 1.5 * g
    yt = top + g
    yb = bot - 1.5 * g
    ri, ro = 0.5 * g, 1.5 * g
    return (
        f"M {x1} {end_in} L {x1} {yb} A {ri} {ri} 0 0 0 {x2} {yb} "
        f"L {x2} {yt} A {g} {g} 0 0 0 {x0} {yt} L {x0} {yb} "
        f"A {ro} {ro} 0 0 0 {x3} {yb} L {x3} {end_out}"
    )


def clip_small_d(cx=CX, top=360, bot=760, g=84, end_out=560):
    x0, x1 = cx - 0.5 * g, cx + 0.5 * g
    ri = 0.5 * g
    yb = bot - ri
    return f"M {x0} {top} L {x0} {yb} A {ri} {ri} 0 0 0 {x1} {yb} L {x1} {end_out}"


def glyph_mask(mid, detail="full", clip_w=38):
    if detail == "full":
        cut = f'<path d="{clip_d()}" fill="none" stroke="#000" stroke-width="{clip_w}" stroke-linecap="round" stroke-linejoin="round"/>'
    elif detail == "simple":
        cut = f'<path d="{clip_small_d()}" fill="none" stroke="#000" stroke-width="{clip_w}" stroke-linecap="round" stroke-linejoin="round"/>'
    else:
        cut = ""
    return (
        f'<mask id="{mid}" maskUnits="userSpaceOnUse" x="0" y="0" width="1024" height="1024">'
        f'<path d="{drop_d()}" fill="#fff" stroke="#fff" stroke-width="{DROP_STROKE}" stroke-linejoin="round"/>'
        f"{cut}</mask>"
    )


def accent_grad(gid="ac", top=ACCENT_TOP, bot=ACCENT_BOT):
    return (
        f'<linearGradient id="{gid}" gradientUnits="userSpaceOnUse" x1="0" y1="160" x2="0" y2="880">'
        f'<stop offset="0" stop-color="{top}"/><stop offset="1" stop-color="{bot}"/></linearGradient>'
    )


def glyph(fill="url(#ac)", mid="gm", detail="full", clip_w=38):
    return glyph_mask(mid, detail, clip_w), f'<rect width="1024" height="1024" fill="{fill}" mask="url(#{mid})"/>'


GLYPH_BBOX = (CX - R - DROP_STROKE / 2, TIP - DROP_STROKE / 2, CX + R + DROP_STROKE / 2, CY + R + DROP_STROKE / 2)


def fit_transform(fill_ratio, canvas=1024):
    x0, y0, x1, y1 = GLYPH_BBOX
    h = y1 - y0
    s = fill_ratio * canvas / h
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    return f"translate({canvas / 2 - s * cx:.3f} {canvas / 2 - s * cy:.3f}) scale({s:.5f})"


def fit_scale(fill_ratio, canvas=1024):
    return fill_ratio * canvas / (GLYPH_BBOX[3] - GLYPH_BBOX[1])

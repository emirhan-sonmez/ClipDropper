from pathlib import Path

from PIL import Image

from brandlib import BRAND, render_many, svg_doc, to_ico
from mark import (
    ACCENT,
    ACCENT_DARK,
    ACCENT_LIGHT,
    BG_DARK_BOT,
    BG_DARK_TOP,
    BG_LIGHT,
    INK,
    accent_grad,
    drop_d,
    DROP_STROKE,
    fit_scale,
    fit_transform,
    glyph,
)

SRC = BRAND / "src"
OUT = BRAND / "out"
ICO_APP = [16, 20, 24, 32, 40, 48, 64, 256]
ICO_TRAY = [16, 20, 24, 32, 40, 48]


def bg_defs():
    return (
        f'<linearGradient id="bg" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="{BG_DARK_TOP}"/>'
        f'<stop offset="1" stop-color="{BG_DARK_BOT}"/></linearGradient>'
        '<radialGradient id="glow" cx="512" cy="600" r="460" gradientUnits="userSpaceOnUse">'
        f'<stop offset="0" stop-color="{ACCENT}" stop-opacity="0.16"/><stop offset="1" stop-color="{ACCENT}" stop-opacity="0"/></radialGradient>'
    )


def app_icon_svg():
    defs, body = glyph()
    bg = '<rect width="1024" height="1024" fill="url(#bg)"/><rect width="1024" height="1024" fill="url(#glow)"/>'
    return svg_doc(bg + body, defs=bg_defs() + accent_grad() + defs)


def app_icon_dark_svg():
    defs, body = glyph()
    return svg_doc(body, defs=accent_grad("ac", "#FFA466", "#FF6A26") + defs)


def app_icon_tinted_svg():
    defs, body = glyph()
    return svg_doc(body, defs=accent_grad("ac", "#FFFFFF", "#C8C8C8") + defs)


def win_glyph_svg(detail, clip_w):
    defs, body = glyph(detail=detail, clip_w=clip_w)
    return svg_doc(f'<g transform="{fit_transform(0.94)}">{body}</g>', defs=accent_grad() + defs)


def win_detail(size):
    if size <= 24:
        return "none", 0
    return "full", 38


BADGE_C = (800, 800)
BADGE_R = 180
GAP = 70
TRAY_STROKE_PX = {16: 1.5, 20: 1.75, 24: 2.0, 32: 2.5, 40: 3.0, 48: 3.5}
ARROW = "M {x} {y0} L {x} {y1} M {xl} {ya} L {x} {y1} L {xr} {ya}"


def arrow_d():
    x, y = BADGE_C
    return ARROW.format(x=x, y0=y - 200, y1=y + 170, xl=x - 150, xr=x + 150, ya=y + 20)


def tray_svg(state, glyph_col, accent_col, size=32):
    t = fit_transform(0.94)
    if state == "idle":
        units = TRAY_STROKE_PX.get(size, size / 12) * 1024 / size
        return svg_doc(
            f'<g transform="{t}"><path d="{drop_d()}" fill="none" stroke="{glyph_col}" '
            f'stroke-width="{units / fit_scale(0.94):.2f}" stroke-linejoin="round"/></g>'
        )
    if state == "connected":
        x, y = BADGE_C
        knock = f'<circle cx="{x}" cy="{y}" r="{BADGE_R + GAP}" fill="#000"/>'
        badge = f'<circle cx="{x}" cy="{y}" r="{BADGE_R}" fill="{accent_col}"/>'
    else:
        knock = f'<path d="{arrow_d()}" fill="none" stroke="#000" stroke-width="{100 + 2 * GAP}" stroke-linecap="round" stroke-linejoin="round"/>'
        badge = f'<path d="{arrow_d()}" fill="none" stroke="{accent_col}" stroke-width="100" stroke-linecap="round" stroke-linejoin="round"/>'
    mask = (
        '<mask id="k" maskUnits="userSpaceOnUse" x="0" y="0" width="1024" height="1024">'
        f'<rect width="1024" height="1024" fill="#fff"/>{knock}</mask>'
    )
    shape = (
        f'<g mask="url(#k)"><g transform="{t}"><path d="{drop_d()}" fill="{glyph_col}" stroke="{glyph_col}" '
        f'stroke-width="{DROP_STROKE}" stroke-linejoin="round"/></g></g>'
    )
    return svg_doc(shape + badge, defs=mask)


TRAY_THEMES = {
    "dark": ("#FFFFFF", ACCENT_LIGHT),
    "light": ("#1A1A1A", ACCENT_DARK),
}


def banner_svg(theme):
    w, h = 1600, 640
    dark = theme == "dark"
    bg = (
        f'<linearGradient id="bb" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="{"#17181C" if dark else "#FAF9F6"}"/>'
        f'<stop offset="1" stop-color="{"#0B0C0E" if dark else BG_LIGHT}"/></linearGradient>'
        '<radialGradient id="bglow" cx="400" cy="330" r="520" gradientUnits="userSpaceOnUse">'
        f'<stop offset="0" stop-color="{ACCENT}" stop-opacity="{0.14 if dark else 0.10}"/>'
        f'<stop offset="1" stop-color="{ACCENT}" stop-opacity="0"/></radialGradient>'
        '<filter id="sh" x="-30%" y="-30%" width="160%" height="170%"><feDropShadow dx="0" dy="18" stdDeviation="26" '
        f'flood-color="#000" flood-opacity="{0.55 if dark else 0.22}"/></filter>'
        '<clipPath id="sq"><rect width="1024" height="1024" rx="229"/></clipPath>'
    )
    defs, body = glyph()
    icon_bg = '<rect width="1024" height="1024" fill="url(#bg)"/><rect width="1024" height="1024" fill="url(#glow)"/>'
    s = 340 / 1024
    border = "#2A2C33" if dark else "#00000000"
    icon = (
        f'<g transform="translate(230 150) scale({s})">'
        f'<rect width="1024" height="1024" rx="229" fill="#000" filter="url(#sh)"/>'
        f'<g clip-path="url(#sq)">{icon_bg}{body}</g>'
        f'<rect x="2" y="2" width="1020" height="1020" rx="228" fill="none" stroke="{border}" stroke-width="4"/></g>'
    )
    title_col = "#F4F2EE" if dark else INK
    sub_col = "#9A9CA4" if dark else "#5E6068"
    text = (
        f'<text x="660" y="318" font-family="Inter Display" font-weight="600" font-size="118" letter-spacing="-3" fill="{title_col}">ClipDropper</text>'
        f'<text x="664" y="392" font-family="Inter" font-weight="400" font-size="31" fill="{sub_col}">Clipboard &amp; files between Windows and iPhone.</text>'
        f'<text x="664" y="438" font-family="Inter" font-weight="500" font-size="31" fill="{ACCENT if dark else ACCENT_DARK}">No cloud.</text>'
    )
    return svg_doc(
        f'<rect width="{w}" height="{h}" fill="url(#bb)"/><rect width="{w}" height="{h}" fill="url(#bglow)"/>{icon}{text}',
        defs=bg + bg_defs() + accent_grad() + defs,
        w=w,
        h=h,
    )


def wizard_svg():
    w, h = 164, 314
    defs, body = glyph()
    s = 104 / 1024
    return svg_doc(
        f'<rect width="{w}" height="{h}" fill="url(#bg)"/>'
        f'<rect width="{w}" height="{h}" fill="url(#wglow)"/>'
        f'<g transform="translate({(w - 104) / 2} 92) scale({s})">{body}</g>',
        defs=bg_defs()
        + '<radialGradient id="wglow" cx="82" cy="150" r="140" gradientUnits="userSpaceOnUse">'
        f'<stop offset="0" stop-color="{ACCENT}" stop-opacity="0.18"/><stop offset="1" stop-color="{ACCENT}" stop-opacity="0"/></radialGradient>'
        + accent_grad()
        + defs,
        w=w,
        h=h,
    )


def small_svg():
    defs, body = glyph()
    bg = '<rect width="1024" height="1024" fill="url(#bg)"/><rect width="1024" height="1024" fill="url(#glow)"/>'
    return svg_doc(f'<g transform="translate(512 512) scale(1.06) translate(-512 -522)">{bg}{body}</g>', defs=bg_defs() + accent_grad() + defs)


def flatten_rgb(im, color=(0, 0, 0)):
    base = Image.new("RGB", im.size, color)
    base.paste(im, mask=im.split()[3])
    return base


def write_sources(svgs):
    SRC.mkdir(parents=True, exist_ok=True)
    for name, svg in svgs.items():
        (SRC / f"{name}.svg").write_text(svg + "\n")


def main():
    for d in ("ios", "windows", "readme"):
        (OUT / d).mkdir(parents=True, exist_ok=True)
    svgs = {
        "appicon": app_icon_svg(),
        "appicon-dark": app_icon_dark_svg(),
        "appicon-tinted": app_icon_tinted_svg(),
        "glyph": win_glyph_svg("full", 38),
        "glyph-tiny": win_glyph_svg("none", 0),
        "banner-dark": banner_svg("dark"),
        "banner-light": banner_svg("light"),
        "installer-wizard": wizard_svg(),
        "installer-small": small_svg(),
    }
    for state in ("idle", "connected", "busy"):
        for theme, (g, a) in TRAY_THEMES.items():
            svgs[f"tray-{state}-{theme}"] = tray_svg(state, g, a, 32)
    write_sources(svgs)

    ios = render_many([(svgs["appicon"], 1024), (svgs["appicon-dark"], 1024), (svgs["appicon-tinted"], 1024)])
    flatten_rgb(ios[0]).save(OUT / "ios/AppIcon.png")
    ios[1].save(OUT / "ios/AppIcon-Dark.png")
    tinted = ios[2].convert("LA")
    tinted.save(OUT / "ios/AppIcon-Tinted.png")

    app_imgs = render_many([(win_glyph_svg(*win_detail(s)), s) for s in ICO_APP])
    to_ico(OUT / "windows/app.ico", app_imgs)
    render_many([(svgs["glyph"], 512)])[0].save(OUT / "windows/app-512.png")

    for state in ("idle", "connected", "busy"):
        for theme in TRAY_THEMES:
            g, a = TRAY_THEMES[theme]
            imgs = render_many([(tray_svg(state, g, a, s), s) for s in ICO_TRAY])
            to_ico(OUT / f"windows/tray-{state}-{theme}.ico", imgs)

    banners = render_many([(svgs["banner-dark"], 1600), (svgs["banner-light"], 1600)])
    flatten_rgb(banners[0]).save(OUT / "readme/banner.png")
    flatten_rgb(banners[1]).save(OUT / "readme/banner-light.png")

    inst = render_many([(svgs["installer-wizard"], 164), (svgs["installer-small"], 55)])
    flatten_rgb(inst[0]).save(OUT / "windows/installer-wizard.png")
    flatten_rgb(inst[1]).save(OUT / "windows/installer-small.png")


if __name__ == "__main__":
    main()

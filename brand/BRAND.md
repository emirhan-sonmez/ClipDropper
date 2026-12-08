# ClipDropper brand

## Mark

**Drop + clip.** A single warm drop with a paperclip cut through it. The drop is the "drop" in
ClipDropper (something landing on the other device), the paperclip is the clipboard and files.
One shape, one colour, no text. The drop silhouette alone still reads at 16 px, so the smallest
Windows sizes (16-24 px) drop the paperclip on purpose; from 32 px up the full mark is used.

Picked over two other concepts (see `concepts/sheet.png`): a clipboard with a drop (clear but
generic) and PC + phone cards (literal, busy at small sizes).

## Colour

| Role | Hex |
| --- | --- |
| Accent | `#FF7A2E` |
| Accent dark (on light backgrounds, light-taskbar tray badges) | `#E2590F` |
| Accent light (on dark backgrounds, dark-taskbar tray badges) | `#FFA066` |
| Glyph gradient (top to bottom, subtle) | `#FF9A52` to `#FF6420` |
| Background dark | `#121317` (icon plate gradient `#1E1F24` to `#0C0D10`) |
| Background light | `#F5F3EF` |
| Ink (text on light) | `#121317` |

Warm orange on near-black: calm and confident, one accent only, and clearly different from the
blue system/cloud apps it sits next to in the tray and on the home screen.

## Type

Inter / Inter Display (Rasmus Andersson), SIL Open Font License 1.1. Copies used by the build are in
`tools/fonts/` with `Inter-OFL.txt`. Wordmark: Inter Display SemiBold, tight tracking. Tagline: Inter.

## Files

- `src/*.svg`: master vectors (app icon, dark, tinted, Windows glyph full/tiny, tray states, banners, installer art)
- `out/ios/AppIcon.png`: 1024, opaque RGB, square (iOS applies the mask)
- `out/ios/AppIcon-Dark.png`: 1024, transparent background, dark appearance
- `out/ios/AppIcon-Tinted.png`: 1024, grayscale + alpha, tinted appearance
- `out/windows/app.ico`: 16, 20, 24, 32, 40, 48, 64, 256 (16-24 px without the paperclip); `out/windows/app-512.png`
- `out/windows/tray-{idle,connected,busy}-{light,dark}.ico`: 16, 20, 24, 32, 40, 48.
  `-dark` = white glyph for a dark taskbar, `-light` = dark glyph for a light taskbar.
  Idle = outline drop, connected = filled drop + accent dot, busy = filled drop + accent down arrow.
  Outline stroke is set per size (1.5 px at 16 px) to stay crisp.
- `out/windows/installer-wizard.png` (164x314), `out/windows/installer-small.png` (55x55): Inno Setup
- `out/readme/banner.png`, `out/readme/banner-light.png`: 1600x640
- `concepts/sheet.png`: the three concepts at 1024 (masked), 32 and 16 px; `concepts/ico-preview.png`: every .ico frame zoomed

## Regenerate

Needs Python 3 with Pillow, and Node with `@resvg/resvg-js` (SVG renderer, MPL-2.0).

```
PYTHONPATH=<pillow dir> BRAND_NODE_MODULES=<node_modules dir> python3 tools/build.py
python3 tools/preview.py
python3 tools/verify.py
python3 tools/concepts.py
```

from PIL import Image

from brandlib import BRAND

OUT = BRAND / "out"
EXPECT_PNG = {
    "ios/AppIcon.png": ((1024, 1024), "RGB"),
    "ios/AppIcon-Dark.png": ((1024, 1024), "RGBA"),
    "ios/AppIcon-Tinted.png": ((1024, 1024), "LA"),
    "readme/banner.png": ((1600, 640), "RGB"),
    "readme/banner-light.png": ((1600, 640), "RGB"),
    "windows/installer-wizard.png": ((164, 314), "RGB"),
    "windows/installer-small.png": ((55, 55), "RGB"),
}
APP = [16, 20, 24, 32, 40, 48, 64, 256]
TRAY = [16, 20, 24, 32, 40, 48]


def main():
    ok = True
    for rel, (size, mode) in EXPECT_PNG.items():
        im = Image.open(OUT / rel)
        good = im.size == size and im.mode == mode
        ok &= good
        print(f"{'ok ' if good else 'BAD'} {rel} {im.size} {im.mode}")
    icos = {"app": APP} | {f"tray-{s}-{t}": TRAY for s in ("idle", "connected", "busy") for t in ("light", "dark")}
    for name, sizes in icos.items():
        ico = Image.open(OUT / f"windows/{name}.ico")
        got = sorted(w for w, _ in ico.info["sizes"])
        good = got == sizes
        ok &= good
        print(f"{'ok ' if good else 'BAD'} windows/{name}.ico {got}")
    raise SystemExit(0 if ok else 1)


if __name__ == "__main__":
    main()

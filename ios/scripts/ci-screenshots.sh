#!/usr/bin/env bash
set -euo pipefail

if [ "$#" -lt 2 ]; then
  echo "Usage: $0 <app-path> <out-dir>" >&2
  exit 1
fi

APP_PATH="$1"
OUT_DIR="$2"
BUNDLE_ID="com.emirhansonmez.clipdropper"
SCREENS="${CLIP_SCREENS:-home pair settings history onboarding}"

if [ ! -d "$APP_PATH" ]; then
  echo "App bundle not found: $APP_PATH" >&2
  exit 1
fi

mkdir -p "$OUT_DIR"

read -r IPHONE_UDID IPAD_UDID < <(
  xcrun simctl list devices available -j | python3 -c '
import json, re, sys
data = json.load(sys.stdin)
def runtime_key(rid):
    if "SimRuntime.iOS-" not in rid:
        return None
    return tuple(int(x) for x in re.findall(r"\d+", rid))
def natural_key(name):
    return tuple((0, int(p)) if p.isdigit() else (1, p) for p in re.split(r"(\d+)", name))
runtimes = []
for rid, devs in data.get("devices", {}).items():
    key = runtime_key(rid)
    avail = [d for d in devs if d.get("isAvailable", False)]
    if key is not None and avail:
        runtimes.append((key, avail))
runtimes.sort(key=lambda x: x[0], reverse=True)
def pick(kind, preferred, exclude):
    for _, devs in runtimes:
        matching = [d for d in devs if kind in d.get("name", "") and not any(e in d.get("name", "") for e in exclude)]
        if not matching:
            continue
        pref = [d for d in matching if preferred in d.get("name", "")]
        pool = pref if pref else matching
        pool.sort(key=lambda d: natural_key(d.get("name", "")), reverse=True)
        return pool[0]["udid"]
    return ""
iphone = pick("iPhone", "Pro", ["Max", "Plus", " e", "SE"])
ipad = pick("iPad Pro", "13-inch", [])
if not ipad:
    ipad = pick("iPad", "", ["mini"])
if not iphone or not ipad:
    sys.stderr.write("Could not find available iPhone and iPad simulators.\n")
    sys.exit(1)
print(iphone, ipad)
'
)

capture_device() {
  local label="$1"
  local udid="$2"
  xcrun simctl boot "$udid" >/dev/null 2>&1 || true
  xcrun simctl bootstatus "$udid" -b
  xcrun simctl status_bar "$udid" override --time 9:41 --batteryState charged --batteryLevel 100 --cellularBars 4 --wifiBars 3 || true
  xcrun simctl install "$udid" "$APP_PATH"
  for mode in light dark; do
    xcrun simctl ui "$udid" appearance "$mode"
    for screen in $SCREENS; do
      xcrun simctl launch --terminate-running-process "$udid" "$BUNDLE_ID" -demo -screen "$screen" >/dev/null
      sleep 4
      xcrun simctl io "$udid" screenshot --type=png "$OUT_DIR/${label}-${screen}-${mode}.png" >/dev/null
    done
  done
  xcrun simctl ui "$udid" appearance light
  for screen in home onboarding; do
    xcrun simctl launch --terminate-running-process "$udid" "$BUNDLE_ID" -demo -screen "$screen" -AppleLanguages "(tr)" -AppleLocale tr_TR >/dev/null
    sleep 4
    xcrun simctl io "$udid" screenshot --type=png "$OUT_DIR/${label}-${screen}-tr.png" >/dev/null
  done
  xcrun simctl shutdown "$udid" >/dev/null 2>&1 || true
}

capture_device "iphone" "$IPHONE_UDID"
capture_device "ipad" "$IPAD_UDID"
ls -1 "$OUT_DIR"

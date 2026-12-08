import pathlib
import sys
import xml.etree.ElementTree as ET

root = pathlib.Path(sys.argv[1])
ns = {"x": "urn:oasis:names:tc:xliff:document:1.2"}
missing = []
for xliff in root.rglob("*.xliff"):
    tree = ET.parse(xliff)
    for unit in tree.getroot().iterfind(".//x:trans-unit", ns):
        source = unit.find("x:source", ns)
        target = unit.find("x:target", ns)
        state = target.get("state") if target is not None else None
        if target is None or not (target.text or "").strip() or state == "new":
            missing.append(unit.get("id"))
for key in sorted(set(missing)):
    print(f"MISSING-TR\t{key}")
print(f"{len(set(missing))} strings without Turkish translation")

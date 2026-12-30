#!/usr/bin/env python3
"""List what a translation still needs after the English has changed.

Run from anywhere:  python -I scripts/l10n-changed-list.py es de

For each culture it compares QuickMail/Resources/Strings.<culture>.resx with
Strings.resx and prints three lists, one line per string:

    missing   in the English, not in the translation
    changed   the English is no longer the text the translation was made from
              (the "Translates: ..." line in the translation's comment)
    removed   in the translation, no longer in the English

The exit code is 1 when any list has an entry, 0 when the translation is up to date.
Nothing is written.
"""
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

RES = Path(__file__).resolve().parent.parent / "QuickMail" / "Resources"
PREFIX = "Translates: "


def read(name):
    return {d.get("name"): (d.findtext("value") or "", d.findtext("comment") or "")
            for d in ET.parse(RES / name).getroot().findall("data")}


def main(cultures):
    if not cultures:
        print(__doc__)
        return 2
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    english = read("Strings.resx")
    found = False
    for culture in cultures:
        translated = read(f"Strings.{culture}.resx")
        missing = [k for k in english if k not in translated]
        removed = [k for k in translated if k not in english]
        changed = [(k, translated[k][1].split("\n")[0].removeprefix(PREFIX)) for k in english
                   if k in translated and translated[k][1].split("\n")[0].rstrip("\r") != PREFIX + english[k][0]]
        print(f"{culture}: {len(translated)} strings; {len(missing)} missing, {len(changed)} changed, {len(removed)} removed.")
        for k in missing:
            print(f"  missing  {k}: {english[k][0]}")
        for k, was in changed:
            print(f"  changed  {k}: {was}  ->  {english[k][0]}")
        for k in removed:
            print(f"  removed  {k}")
        found = found or bool(missing or changed or removed)
    return 1 if found else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

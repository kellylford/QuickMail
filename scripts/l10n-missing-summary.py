#!/usr/bin/env python3
"""Print, as Markdown, the strings each translation doesn't have yet.

Run from anywhere:  python -I scripts/l10n-missing-summary.py

CI's `translations` job puts this on the run's summary page. Those strings show in English until they
are translated, so finding some is not an error. The list made for the Dutch translator, with context
for each string, is docs/localization/nl/missing/ (l10n-missing-list.py).
"""
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

RESOURCES = Path(__file__).resolve().parent.parent / "QuickMail" / "Resources"


def load(path):
    return {e.get("name"): e.findtext("value") or "" for e in ET.parse(path).getroot().findall("data")}


def main():
    sys.stdout.reconfigure(encoding="utf-8")  # Windows would write the local code page to a file or pipe
    english = load(RESOURCES / "Strings.resx")
    # Strings.nl.resx, Strings.pt-BR.resx. The pseudo-language is made by the build and is complete.
    translations = sorted(p for p in RESOURCES.glob("Strings.*.resx")
                          if re.fullmatch(r"Strings\.[a-z]{2,3}(-[A-Za-z]+)?\.resx", p.name)
                          and ".qps-" not in p.name)
    if not english or not translations:
        print(f"No strings or no translations found in {RESOURCES}.", file=sys.stderr)
        return 1
    print("# Strings with no translation\n")
    print("These show in English until they are translated.")
    for path in translations:
        language = path.name.split(".")[1]
        translated = load(path)
        missing = [key for key in english if key not in translated]
        print(f"\n## {language}: {len(missing)} of {len(english)}\n")
        for key in missing:
            text = " ".join(english[key].split()).replace("`", "'")
            print(f"- `{key}`: `{text}`")
    return 0


if __name__ == "__main__":
    sys.exit(main())

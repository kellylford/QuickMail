"""Give each entry of a translation resx a <comment> recording the English it translates.

Usage: python -I add_source_comments.py <Strings.resx> <Strings.xx.resx>
Rewrites the translation file in place, adding a comment only to entries that have none. An
existing comment is never changed, because it records the English the translation was made
from. Run it only on entries just mapped from the current English.
"""
import re
import sys
import xml.etree.ElementTree as ET
from xml.sax.saxutils import escape

en_path, tr_path = sys.argv[1], sys.argv[2]
english = {d.get("name"): d.findtext("value") or "" for d in ET.parse(en_path).getroot().iter("data")}

with open(tr_path, encoding="utf-8-sig", newline="") as f:
    text = f.read()
had_bom = open(tr_path, "rb").read(3) == b"\xef\xbb\xbf"
eol = "\r\n" if "\r\n" in text else "\n"

entry = re.compile(r'(<data name="([^"]+)"[^>]*>\s*<value>.*?</value>)(\s*<comment>.*?</comment>)?(\s*</data>)', re.S)
missing = []

def repl(m):
    key = m.group(2)
    if m.group(3):
        # Never rewrite an existing comment: it records the English the Dutch was made from, and
        # LocalizationTests compares it with the current English to catch stale Dutch.
        return m.group(0)
    if key not in english:
        missing.append(key)
        return m.group(0)
    indent = re.search(r"\n([ \t]*)<value>", m.group(1))
    pad = indent.group(1) if indent else "    "
    return f"{m.group(1)}{eol}{pad}<comment>Translates: {escape(english[key])}</comment>{m.group(4)}"

text, n = entry.subn(repl, text)
if missing:
    sys.exit(f"keys not in English: {missing}")
with open(tr_path, "w", encoding="utf-8-sig" if had_bom else "utf-8", newline="") as f:
    f.write(text)
print(n, "entries")

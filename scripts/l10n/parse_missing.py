"""Turn the translator's filled-in missing/ lists into a resx for merge.py.

Usage: python -I -X utf8 parse_missing.py <Strings.resx> <Strings.nl.resx> <out matched.resx> <report.txt> <file.md>...

A filled-in line reads "- <English> → <Dutch>   `Key`". Lines starting with two spaces are notes
and are skipped. The English is matched against Strings.resx as an exact prefix (some English
contains an arrow), so a line whose English no longer matches the current English is reported
and not used.

The Dutch is trimmed. If the English starts or ends with white space, the same white space is put
back on the Dutch, and that is reported for review.

The report lists, per problem kind: English that doesn't match, unknown keys, keys given twice
with different Dutch, keys that already have Dutch (with both values; merge.py skips them, so apply any change by hand),
lines that couldn't be read, keys still without Dutch that no line gave (expected when the
translator did only part of the lists), and checks against the English (placeholders, underscore count,
ellipsis, trailing colon, edge white space). Nothing is written to Strings.nl.resx.
"""
import re
import sys
import xml.etree.ElementTree as ET
from xml.sax.saxutils import escape

en_path, nl_path, out_path, report_path, *md_files = sys.argv[1:]

english = {d.get("name"): d.findtext("value") or "" for d in ET.parse(en_path).getroot().iter("data")}
dutch_now = {d.get("name"): d.findtext("value") or "" for d in ET.parse(nl_path).getroot().iter("data")}

LINE = re.compile(r"^- (.*)`([A-Za-z0-9_]+)`\s*$")
ARROW = " → "

problems = {k: [] for k in (
    "unreadable", "unknown key", "English differs", "given twice", "already has Dutch",
    "placeholders", "underscore", "ellipsis", "colon", "edge white space", "empty", "not returned")}
found = {}
where = {}

for path in md_files:
    name = path.replace("\\", "/").rsplit("/", 1)[-1]
    for n, raw in enumerate(open(path, encoding="utf-8-sig"), 1):
        line = raw.rstrip("\r\n")
        if not line.startswith("- "):
            continue
        m = LINE.match(line)
        if not m:
            if ARROW in line:
                problems["unreadable"].append(f"{name}:{n}: {line}")
            continue
        body, key = m.group(1), m.group(2)
        loc = f"{name}:{n}"
        if key not in english:
            problems["unknown key"].append(f"{loc}: {key}")
            continue
        en = english[key]
        # The list wrote "- {English} →   `Key`", so the English is followed by " →".
        if body.startswith(en + " →"):
            nl = body[len(en) + 2:]
        else:
            problems["English differs"].append(f"{loc}: {key}\n    now:  {en}\n    line: {body}")
            continue
        nl = nl.strip()
        if not nl:
            problems["empty"].append(f"{loc}: {key}")
            continue
        lead = en[: len(en) - len(en.lstrip())]
        trail = en[len(en.rstrip()):]
        if lead or trail:
            nl = lead + nl + trail
            problems["edge white space"].append(f"{loc}: {key}: put back {lead!r}/{trail!r} -> {nl!r}")
        if key in found and found[key] != nl:
            problems["given twice"].append(f"{loc}: {key}: {found[key]!r} vs {nl!r} (first at {where[key]})")
            continue
        found[key] = nl
        where[key] = loc
        if key in dutch_now:
            problems["already has Dutch"].append(f"{loc}: {key}\n    repo: {dutch_now[key]}\n    new:  {nl}")
        if sorted(re.findall(r"\{\d+[^}]*\}", en)) != sorted(re.findall(r"\{\d+[^}]*\}", nl)):
            problems["placeholders"].append(f"{loc}: {key}\n    en: {en}\n    nl: {nl}")
        if en.count("_") != nl.count("_"):
            problems["underscore"].append(f"{loc}: {key}\n    en: {en}\n    nl: {nl}")
        if en.rstrip().endswith(("…", "...")) != nl.rstrip().endswith(("…", "...")):
            problems["ellipsis"].append(f"{loc}: {key}\n    en: {en}\n    nl: {nl}")
        if en.rstrip().endswith(":") != nl.rstrip().endswith(":"):
            problems["colon"].append(f"{loc}: {key}\n    en: {en}\n    nl: {nl}")

# Keys still without Dutch that no line gave: compare with what the lists were made from.
for key in sorted(set(english) - set(dutch_now) - set(found)):
    problems["not returned"].append(key)

with open(out_path, "w", encoding="utf-8", newline="\r\n") as f:
    f.write('<?xml version="1.0" encoding="utf-8"?>\n<root>\n')
    for key in sorted(found):
        f.write(f'  <data name="{key}" xml:space="preserve">\n    <value>{escape(found[key])}</value>\n  </data>\n')
    f.write("</root>\n")

with open(report_path, "w", encoding="utf-8") as f:
    f.write(f"Read {len(found)} keys from {len(md_files)} files.\n")
    for kind, items in problems.items():
        f.write(f"\n== {kind}: {len(items)}\n")
        for item in items:
            f.write(item + "\n")

print(f"{len(found)} keys; " + ", ".join(f"{k}: {len(v)}" for k, v in problems.items() if v))

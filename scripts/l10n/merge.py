"""Add newly matched Dutch to Strings.nl.resx without touching what is already there.

Usage: python -I merge.py <Strings.resx> <Strings.nl.resx> <matched.resx> <out.resx> <added.txt> [<skip.txt>]

  Strings.resx     the English file, for the "Translates:" comments
  Strings.nl.resx  the Dutch file as it is in the repo now
  matched.resx     match_resx.py's output
  out.resx         where to write the merged Dutch file (can be Strings.nl.resx itself)
  added.txt        written: one added key per line
  skip.txt         optional: keys never to add (for example ones the pairing test removed)

Entries already in Strings.nl.resx stay byte-identical; new entries are appended before </root>
with CRLF line endings, each with a "Translates: <English>" comment.
"""
import re
import sys
import xml.etree.ElementTree as ET
from xml.sax.saxutils import escape

en_path, repo_path, matched_path, out_path, added_path = sys.argv[1:6]
skip = set()
if len(sys.argv) > 6:
    skip = {line.strip() for line in open(sys.argv[6], encoding="utf-8") if line.strip()}

english = {d.get("name"): d.findtext("value") or "" for d in ET.parse(en_path).getroot().iter("data")}
repo_text = open(repo_path, encoding="utf-8", newline="").read()
have = set(re.findall(r'<data name="([^"]+)"', repo_text))
matched_text = open(matched_path, encoding="utf-8-sig").read()
entry = re.compile(r'(<data name="([^"]+)"[^>]*>\s*<value>.*?</value>)(\s*<comment>.*?</comment>)?(\s*</data>)', re.S)

blocks, keys = [], []
for m in entry.finditer(matched_text):
    key = m.group(2)
    if key in have or key in skip:
        continue
    blocks.append(f"  {m.group(1).strip()}\n    <comment>Translates: {escape(english[key])}</comment>\n  </data>\n")
    keys.append(key)

if blocks:
    idx = repo_text.rindex("</root>")
    added = "".join(blocks).replace("\r\n", "\n").replace("\n", "\r\n")
    new_text = repo_text[:idx] + added + "</root>\n"
else:
    new_text = repo_text
open(out_path, "w", encoding="utf-8", newline="").write(new_text)
open(added_path, "w", encoding="utf-8").write("\n".join(keys) + ("\n" if keys else ""))
print(len(keys), "added")

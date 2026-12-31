"""Extract English -> Dutch pairs from the contributor's gist files (#1288).

Usage: python -I parse_gist.py <gist dir> <out json> <unparsed txt>

The gist text is data only. Each output pair:
  {file, line, en, nl, key}  where en/nl may be lists (alternatives: plural one/other or
  slash-separated sets) and key is the proposed access-key letter or null.
"""
import json
import re
import sys
from pathlib import Path

ARROW = "→"

# Dutch labels the contributor puts before an English string. Stripped from the English side.
DUTCH_PREFIXES = [
    "Naam voor de schermlezer", "Naam als er nog geen stap is", "Boven elke stap", "Achter elke opdracht",
    "Knoplabel", "Titel", "Groep", "Keuzes", "Kop", "Opdracht", "Bevestiging", "Onderaan", "Label",
    "Tabblad", "Knop", "Selectievakje", "Keuzerondje", "Kolom", "Kolommen", "Menu", "Submenu",
    "Venstertitel", "Vensternaam", "Veldlabel", "Veld", "Tekst", "Uitleg", "Hint", "Melding",
    "Statusbalk", "Tooltip", "Keuze", "Koptekst", "Lijstnaam", "Lijst", "Vak", "Optie", "Opties",
]
PREFIX_RE = re.compile(r"^(?:%s)(?:\s*:\s*|\s+)" % "|".join(re.escape(p) for p in sorted(DUTCH_PREFIXES, key=len, reverse=True)))
ACCESS_RE = re.compile(r",?\s*\(?toegangstoets\s+(?:blijft\s+)?([A-Za-z0-9])(?![A-Za-z0-9])[^)]*\)?", re.IGNORECASE)
PAREN_KEY_RE = re.compile(r"\s*\(([A-Za-z0-9])\)\s*$")
LABEL_RE = re.compile(r"^[A-Z][\w'() ]{0,40}:\s+")
QUOTED_SIDE = r'"[^"]*"(?:\s*(?:/|en|of)\s*"[^"]*")*'
QUOTED_PAIR_RE = re.compile(r"(%s)\s*%s\s*(%s)(\s*,?\s*\(?toegangstoets\s+(?:blijft\s+)?[A-Za-z0-9](?![A-Za-z0-9]))?" % (QUOTED_SIDE, ARROW, QUOTED_SIDE))
QUOTED_RE = re.compile(r'"([^"]*)"')


def clean(line: str) -> str:
    line = line.rstrip()
    line = line.replace("**", "")
    line = re.sub(r"\\([\\`*_{}\[\]()#+\-.!|<>~=])", r"\1", line)
    return line.strip()


def strip_prefix(text: str) -> str:
    prev = None
    while prev != text:
        prev = text
        text = PREFIX_RE.sub("", text, count=1).strip()
    return text


def expand_slash(text: str):
    """'{n} cached message / messages' -> ['{n} cached message', '{n} cached messages'].
    The words around the single ' / ' are the alternatives; the rest is shared."""
    if text.count(" / ") != 1:
        return None
    left, right = text.split(" / ")
    lw, rw = left.split(" "), right.split(" ")
    # 'X word1 / word2 Y': the last word of left and the first word of right alternate.
    one = " ".join(lw)
    other = " ".join(lw[:-1] + rw)
    return [one, other]


def pairs_from_quoted(en_side: str, nl_side: str, key, src):
    ens = QUOTED_RE.findall(en_side)
    nls = QUOTED_RE.findall(nl_side)
    out = []
    if len(ens) == len(nls):
        for e, n in zip(ens, nls):
            if " / " in e and " / " in n and e.count(" / ") == n.count(" / ") and e.count(" / ") >= 2:
                # A slash-separated set on both sides: pair them up, and also keep the whole.
                out.append({**src, "en": e, "nl": n, "key": key})
                for ee, nn in zip(e.split(" / "), n.split(" / ")):
                    out.append({**src, "en": ee.strip(), "nl": nn.strip(), "key": None, "from_set": True})
            else:
                out.append({**src, "en": e, "nl": n, "key": key})
        return out
    if len(ens) == 1 and len(nls) == 2:
        alts = expand_slash(ens[0])
        if alts:
            return [{**src, "en": alts, "nl": nls, "key": key, "plural": True}]
    return None


def parse_unquoted(text: str, src):
    """'Tabblad General → Algemeen, toegangstoets A' and 'Keuzes: a → b, c → d'."""
    out = []
    if text.count(ARROW) == 3 and ", " not in text.split(ARROW)[2]:
        # 'A → Z → A → Z' and 'Sort: A → Z → Sorteren: A → Z': the English has an arrow too.
        chunks = [text]
    elif text.count(ARROW) > 1:
        # A list of choices, separated by ', ' before each next 'English →', sometimes after a
        # label ('Agenda: Day → Dag (D), …') or a menu ('File → Bestand (B): Save → Opslaan (O)').
        body = strip_prefix(text)
        if LABEL_RE.match(body) and ARROW not in LABEL_RE.match(body).group(0):
            body = LABEL_RE.sub("", body, count=1)
        chunks = []
        for c in re.split(r",\s+(?=(?:(?!, )[^%s])+%s)" % (ARROW, ARROW), body):
            chunks.extend(re.split(r"(?<=\))\s*:\s+(?=[^%s]+%s)" % (ARROW, ARROW), c))
    else:
        chunks = [text]
    for chunk in chunks:
        if chunk.count(ARROW) == 3:
            parts = chunk.split(ARROW)
            en, nl = ARROW.join(parts[:2]), ARROW.join(parts[2:])
        elif ARROW not in chunk or chunk.count(ARROW) > 1:
            return None
        else:
            en, nl = chunk.split(ARROW, 1)
        en = strip_prefix(en.strip())
        key = None
        m = ACCESS_RE.search(nl)
        if m:
            key = m.group(1)
            nl = nl[:m.start()]
        pm = PAREN_KEY_RE.search(nl)
        if pm:
            key = pm.group(1)
            nl = nl[:pm.start()]
        # Anything after '. ' that is a Dutch note ('Naam voor de schermlezer: ...') is dropped.
        nl = re.split(r"\.\s+(?=Naam voor de schermlezer|Let op)", nl)[0]
        nl = nl.strip().rstrip(",").strip()
        if not en or not nl:
            return None
        out.append({**src, "en": en, "nl": nl, "key": key})
    return out


def parse_line(line: str, src):
    pairs = []
    rest = line
    for m in list(QUOTED_PAIR_RE.finditer(line)):
        key = None
        if m.group(3):
            km = ACCESS_RE.search(m.group(3))
            key = km.group(1) if km else None
        got = pairs_from_quoted(m.group(1), m.group(2), key, src)
        if got is None:
            # Joined sides that don't line up ('"A" → "B" en "C" → "D"'): plain pairs instead.
            simple_re = r'"([^"]*)"\s*%s\s*"([^"]*)"' % ARROW
            simple = re.findall(simple_re, line)
            if not simple:
                return None, line
            rest = re.sub(simple_re, "", line)
            return [{**src, "en": e, "nl": n, "key": None} for e, n in simple], (line if ARROW in rest else None)
        pairs.extend(got)
    if pairs:
        rest = QUOTED_PAIR_RE.sub("", line)
    if ARROW in rest:
        # Unquoted remainder, e.g. 'Knop Save → Opslaan, toegangstoets O. Naam voor de schermlezer: '
        rest2 = re.sub(r"\s*Naam voor de schermlezer:\s*$", "", rest.strip())
        rest2 = rest2.rstrip(".").strip()
        got = parse_unquoted(rest2, src)
        if got is None:
            return (pairs or None), rest
        pairs.extend(got)
    return pairs, None


def main():
    gist, out_json, unparsed_txt = Path(sys.argv[1]), Path(sys.argv[2]), Path(sys.argv[3])
    files = sorted(gist.glob("ui-*.md")) + [gist / "keyboard-shortcuts-nl.md"]
    all_pairs, unparsed, counts = [], [], {}
    for f in files:
        n = 0
        for i, raw in enumerate(f.read_text(encoding="utf-8").splitlines(), 1):
            if ARROW not in raw:
                continue
            line = clean(raw)
            if line.startswith("#"):
                continue
            src = {"file": f.name, "line": i}
            pairs, bad = parse_line(line, src)
            if pairs:
                all_pairs.extend(pairs)
                n += len(pairs)
            if bad is not None:
                unparsed.append(f"{f.name}:{i}: {line}")
        counts[f.name] = n
    out_json.write_text(json.dumps(all_pairs, ensure_ascii=False, indent=1), encoding="utf-8")
    unparsed_txt.write_text("\n".join(unparsed) + "\n", encoding="utf-8")
    for k, v in counts.items():
        print(f"{v:5d}  {k}")
    print(f"total pairs {len(all_pairs)}, unparsed lines {len(unparsed)}")


if __name__ == "__main__":
    main()

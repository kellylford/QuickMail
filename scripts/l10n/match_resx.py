"""Match the contributor's English -> Dutch pairs to Strings.resx keys and write Strings.nl.resx.

Usage: python -I match_resx.py <Strings.resx> <pairs.json> <out Strings.nl.resx> <report dir> <gist dir>

Never invents Dutch: a key gets Dutch only from a pair whose English matches its value.
Mechanical changes only: placeholders renamed to the resx's numbered ones, the access-key
underscore put before the contributor's proposed letter, and trailing "…" / ":" made to
follow the English.
"""
import collections
import json
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path
from xml.sax.saxutils import escape

PH_RE = re.compile(r"\{[^{}]*\}")
NUM_PH_RE = re.compile(r"\{\d+(?:[,:][^{}]*)?\}")
ALT_PH_RE = re.compile(r"%[sd]|\bN\b")
ELLIPSIS = "…"


def resx_entries(path):
    root = ET.parse(path).getroot()
    out = []
    for d in root.findall("data"):
        c = d.find("comment")
        out.append((d.get("name"), d.find("value").text or "", c.text if c is not None else ""))
    return out


def norm(s: str) -> str:
    s = s.replace("_", "")
    s = s.replace("“", '"').replace("”", '"').replace("‘", "'").replace("’", "'")
    s = s.replace("...", ELLIPSIS)
    s = PH_RE.sub("{}", s)
    s = re.sub(r"\s+", " ", s).strip()
    while s and s[-1] in (ELLIPSIS, ":", ".", " "):
        s = s[:-1]
    return s.casefold()


def norm_alt(s: str) -> str:
    """norm(), also reading N / %s / %d as a placeholder."""
    return norm(ALT_PH_RE.sub("{}", s))


def generic(s: str) -> str:
    return PH_RE.sub("{}", s)


def tail(s: str):
    s = s.rstrip()
    if s.endswith("..."):
        return "..."
    if s.endswith((ELLIPSIS, ":", ".")):
        return s[-1]
    return ""


def fix_tail(gist_en: str, english: str, dutch: str, notes: list):
    """Where the matched English differs from the contributor's English only in its last mark
    ('Settings' / 'S_ettings…', 'Sync range:' / 'Sync range', '… {n} events' / '… {0} events.'),
    make the same change to the Dutch. Otherwise the Dutch is left exactly as written."""
    want, had = tail(english), tail(gist_en)
    d = dutch.rstrip()
    if want == had:
        return d
    if had and d.endswith(had):
        d = d[: -len(had)].rstrip()
    elif tail(d) in (ELLIPSIS, "...", ":") and tail(d) != want:
        # The Dutch has a mark its English didn't; leave it unless it now contradicts.
        d = d[: -len(tail(d))].rstrip()
    if want and not d.endswith(want):
        d += want
    notes.append(f"trailing '{had}' -> '{want}'")
    return d


def map_placeholders(gist_en: str, resx_en: str, dutch: str, problems: list, key: str, is_one: bool):
    """Rename the gist's placeholders to the resx's. Returns the Dutch, or None if ambiguous."""
    g = PH_RE.findall(gist_en)
    r = PH_RE.findall(resx_en)
    alt = []
    if not g and r:
        alt = ALT_PH_RE.findall(gist_en)
    if g:
        if len(g) != len(r):
            problems.append((key, f"placeholder count differs: gist {g} vs resx {r}"))
            return None
        mapping = {}
        for a, b in zip(g, r):
            if mapping.get(a, b) != b:
                problems.append((key, f"placeholder {a} maps to two resx placeholders"))
                return None
            mapping[a] = b
        if len(set(mapping.values())) != len(mapping):
            # Two gist names for one resx placeholder: fine only if the Dutch then reads the same.
            pass
        out = PH_RE.sub(lambda m: mapping.get(m.group(0), "\x00" + m.group(0)), dutch)
        if "\x00" in out:
            problems.append((key, f"Dutch has a placeholder not in the English: {dutch}"))
            return None
        dutch = out
    elif alt:
        if len(set(r)) == 1 and len(alt) == len(r) and len(ALT_PH_RE.findall(dutch)) == len(alt):
            dutch = ALT_PH_RE.sub(r[0], dutch)
        else:
            problems.append((key, f"different placeholder syntax ({alt} vs {r}), not unambiguous"))
            return None
    # The one-form of a plural often reads "1 bericht" where the English has {0}.
    want = set(NUM_PH_RE.findall(resx_en))
    have = set(NUM_PH_RE.findall(dutch))
    if is_one and want - have:
        missing = want - have
        count_ph = sorted(missing)[0] if len(missing) == 1 else None
        ones = re.findall(r"(?<![\d{])1(?![\d}])", dutch)
        if count_ph and len(ones) == 1 and count_ph.startswith("{0"):
            dutch = re.sub(r"(?<![\d{])1(?![\d}])", count_ph, dutch, count=1)
            problems.append((key, f"note: one-form '1' read as {count_ph}"))
            have = set(NUM_PH_RE.findall(dutch))
    if want != have:
        problems.append((key, f"placeholders differ: English {sorted(want)} vs Dutch {sorted(have)}: {dutch}"))
        return None
    stray = [m for m in PH_RE.findall(dutch) if not NUM_PH_RE.fullmatch(m)]
    if stray or dutch.count("{") != dutch.count("}"):
        problems.append((key, f"Dutch has braces that are not the English placeholders {stray}: {dutch}"))
        return None
    return dutch


def add_access_key(english: str, dutch: str, letter, problems: list, key: str):
    if "_" not in english:
        return dutch.replace("_", "")
    if "_" in dutch:
        # The contributor put the underscore in the Dutch already.
        return dutch
    if not letter:
        problems.append((key, "access key: no letter proposed"))
        return None
    if len(letter) != 1:
        problems.append((key, f"access key: proposal '{letter}' is not one letter"))
        return None
    # The letter's first occurrence outside a placeholder.
    masked = PH_RE.sub(lambda m: "\x00" * len(m.group(0)), dutch)
    at = masked.casefold().find(letter.casefold())
    if at < 0:
        problems.append((key, f"access key: letter '{letter}' is not in '{dutch}'"))
        return None
    return dutch[:at] + "_" + dutch[at:]


# Which gist files cover which part of the resx. Used to break ties between different Dutch for
# the same English, and to decide whose proposed access key applies: a letter proposed for the
# same words in another window (the compose window, the message window) is not used.
AREA_FILES = {
    "MainWindow_": ("ui-01", "ui-02", "ui-12", "ui-13", "ui-18"),
    "MainVm_": ("ui-01", "ui-02", "ui-12", "ui-13", "ui-18"),
    "MainVmParts_": ("ui-01", "ui-02", "ui-12", "ui-13", "ui-18"),
    "Settings_": ("ui-04", "ui-05"),
    "SettingsVm_": ("ui-04", "ui-05", "ui-06", "ui-20"),
    "AddAccount_": ("ui-07", "ui-15", "ui-19"),
    "AccountEditor_": ("ui-07", "ui-15", "ui-19"),
    "AccountHints_": ("ui-07", "ui-15", "ui-19"),
    "Providers_": ("ui-07", "ui-19"),
    "SignIn_": ("ui-07", "ui-13", "ui-15", "ui-19"),
    "Commands_": ("ui-06",),
}
LETTER_FILES = {
    "MainWindow_": ("ui-01", "ui-02", "ui-18"),
    "MainVm_": ("ui-01", "ui-02", "ui-18"),
    "Settings_": ("ui-04", "ui-05"),
    "AddAccount_": ("ui-07",),
}


def area(key):
    return key.split("_")[0] + "_"


def in_files(pair, files):
    for f in files:
        name, _, sec = f.partition("#")
        if pair["file"].startswith(name) and (not sec or pair.get("section") == sec):
            return True
    return False


exec(open(Path(__file__).with_name("tables_extra.py"), encoding="utf-8").read())


def add_sections(pairs, gist_dir):
    """Give each pair the '## ' heading of the gist section its line is in."""
    cache = {}
    for p in pairs:
        if p["file"] not in cache:
            heads, cur = {}, None
            for n, line in enumerate((gist_dir / p["file"]).read_text(encoding="utf-8").splitlines(), 1):
                if line.startswith("## "):
                    cur = line[3:].replace("**", "").replace("*", "").strip()
                heads[n] = cur
            cache[p["file"]] = heads
        p["section"] = cache[p["file"]].get(p["line"])


def truncated(p):
    vals = []
    for x in (p["en"], p["nl"]):
        vals.extend(x if isinstance(x, list) else [x])
    return any(v.startswith(("...", "…")) or v.endswith((" ...", " …")) for v in vals)


LOCALIZED_XAML = ["Views/AddAccountDialog.xaml", "Views/MainWindow.xaml",
                  "Views/SettingsDialog.xaml", "Styles/ThemedControls.xaml"]
STATIC_RE = re.compile(r"^\{x:Static res:Strings\.(\w+)\}$")
X_NS = "{http://schemas.microsoft.com/winfx/2006/xaml}"


def xaml_pairs(app_dir):
    """Label/name pairs straight from the localized XAML, as LocalizationTests pairs them:
    Content/Header/Text with AutomationProperties.Name on one element, and a Label's Content
    with the AutomationProperties.Name of its Target."""
    out = []
    for rel in LOCALIZED_XAML:
        root = ET.parse(app_dir / rel).getroot()
        keyed = {}

        def key(el, local):
            for a, v in el.attrib.items():
                if a.split("}")[-1] == local:
                    m = STATIC_RE.match(v)
                    return m.group(1) if m else None
            return None

        els = list(root.iter())
        for el in els:
            name = key(el, "AutomationProperties.Name")
            if name is None:
                continue
            xn = el.attrib.get(X_NS + "Name")
            if xn:
                keyed[xn] = name
            for local in ("Content", "Header", "Text"):
                vis = key(el, local)
                if vis and vis != name:
                    out.append((name, vis))
        for el in els:
            if el.tag.split("}")[-1] != "Label":
                continue
            m = re.match(r"^\{Binding ElementName=(\w+)\}$", el.attrib.get("Target", ""))
            vis = key(el, "Content")
            if m and vis and m.group(1) in keyed and keyed[m.group(1)] != vis:
                out.append((keyed[m.group(1)], vis))
    return out


def main():
    resx_path, pairs_path, out_path, report, gist_dir = map(Path, sys.argv[1:6])
    entries = resx_entries(resx_path)
    english = {k: v for k, v, _ in entries}
    pairs = json.loads(pairs_path.read_text(encoding="utf-8"))
    for i, p in enumerate(pairs):
        p["order"] = i
    add_sections(pairs, gist_dir)

    exact_idx = collections.defaultdict(list)
    generic_idx = collections.defaultdict(list)
    norm_idx = collections.defaultdict(list)
    alt_idx = collections.defaultdict(list)
    for k, v, _ in entries:
        exact_idx[v].append(k)
        generic_idx[generic(v)].append(k)
        norm_idx[norm(v)].append(k)
        alt_idx[norm_alt(v)].append(k)

    def lookup_all(en):
        """Every key the English matches, each with the closest way it matched."""
        found = {}
        tiers = [(exact_idx.get(en, []), "exact"),
                 (generic_idx.get(generic(en), []), "exact-names"),
                 (norm_idx.get(norm(en), []) if norm(en) else [], "normalized"),
                 (alt_idx.get(norm_alt(en), []) if ALT_PH_RE.search(en) else [], "normalized-alt")]
        for ks, kind in tiers:
            for k in ks:
                found.setdefault(k, kind)
        return found

    def lookup(en):
        found = lookup_all(en)
        if not found:
            return [], None
        best = min(found.values(), key=lambda t: ["exact", "exact-names", "normalized", "normalized-alt"].index(t))
        return list(found), best

    def add(k, cand):
        cands[k].append(cand)

    cands = collections.defaultdict(list)   # key -> [(rank, pair, en, nl, kind)]
    unmatched = []
    kinds = collections.Counter()
    truncated_pairs = []
    for p in pairs:
        if truncated(p):
            # '"This will permanently delete {n} message / messages ..."': an abbreviated quote,
            # not the whole string. Using it would mean finishing the sentence ourselves.
            truncated_pairs.append(p)
            continue
        if p.get("plural"):
            (e1, e2), (n1, n2) = p["en"], p["nl"]
            if abs(len(n1.split()) - len(n2.split())) > 1:
                # '"Agenda gesynchroniseerd. 1 afspraak" / "{aantal} afspraken"': the second form
                # is shortened to the words that change. Completing it would be our wording.
                truncated_pairs.append(p)
                continue
            k1, t1 = lookup(e1)
            k2, t2 = lookup(e2)
            ones = [k for k in k1 if k.endswith("_One")]
            others = [k for k in k2 if k.endswith("_Other")]
            bases = {k[:-4] for k in ones} & {k[:-6] for k in others}
            if bases:
                kind = "exact" if t1 == t2 == "exact" else ("exact-names" if {t1, t2} <= {"exact", "exact-names"} else "normalized")
                kinds[kind] += 1
                for b in bases:
                    cands[b + "_One"].append((p, e1, n1, kind))
                    cands[b + "_Other"].append((p, e2, n2, kind))
                continue
            # No plural pair: the forms may each be keys of their own.
            hit = False
            for e, n in ((e1, n1), (e2, n2)):
                found = {k: t for k, t in lookup_all(e).items() if not k.endswith(("_One", "_Other"))}
                if found:
                    hit = True
                    kinds[lookup(e)[1]] += 1
                    for k, t in found.items():
                        cands[k].append((p, e, n, t))
            if not hit:
                unmatched.append(p)
            continue
        found = lookup_all(p["en"])
        if not found:
            if not p.get("from_set"):
                unmatched.append(p)
            continue
        kinds[lookup(p["en"])[1]] += 1
        for k, t in found.items():
            cands[k].append((p, p["en"], p["nl"], t))

    rank = {"exact": 0, "exact-names": 1, "normalized": 2, "normalized-alt": 3}
    chosen, problems, conflicts, notes_all = {}, [], [], []
    match_kind = {}
    # Settings tab headers have no access keys (decided in review; main drops the underscores and
    # l10n/main follows at its next sync), so their Dutch gets none either.
    no_access_key = {k for k, _, c in entries if (c or "").startswith("Settings window: tab name")}
    for k, v, _ in entries:
        if k not in cands:
            continue
        if k in no_access_key:
            v = v.replace("_", "")
        # A match that ignored case is used only when the first letter's case agrees: 'calendar
        # event' (mid-sentence) must not take the Dutch for 'Calendar Event' (a title).
        def first_upper(s):
            s = PH_RE.sub("", s)
            return next((ch.isupper() for ch in s if ch.isalpha()), None)

        same_case = [c for c in cands[k] if first_upper(c[1]) == first_upper(v)]
        if not same_case:
            problems.append((k, "only matched with a different capital: " + "; ".join(sorted({f"'{c[1]}' -> '{c[2]}'" for c in cands[k]}))))
            continue
        cands[k] = same_case
        cs = cands[k]
        needs_key = "_" in v
        home = AREA_FILES.get(area(k), ())
        letter_home = LETTER_FILES.get(area(k), home)

        def has_letter(c):
            return needs_key and (("_" in c[2]) or (c[0].get("key") and in_files(c[0], letter_home)))

        cs.sort(key=lambda c: (0 if has_letter(c) else 1, rank[c[3]], 0 if in_files(c[0], home) else 1, c[0]["order"]))
        distinct = []
        for c in cs:
            if c[2] not in [d[2] for d in distinct]:
                distinct.append(c)
        def bare(s):
            return s.rstrip(" .:…").replace("...", "").replace("_", "").casefold()

        if len({bare(PH_RE.sub("{}", d[2])) for d in distinct}) > 1:
            conflicts.append((k, v, [(d[2], d[0]["file"], d[0]["line"]) for d in distinct]))
        p, gist_en, nl, kind = cs[0]
        letter = p.get("key") if in_files(p, letter_home) else None
        if needs_key and not letter:
            # Another pair for the same key may propose a letter for the same Dutch.
            for c in cs:
                if c[2] == nl and c[0].get("key") and in_files(c[0], letter_home):
                    letter = c[0]["key"]
                    break
        if needs_key and not letter and "_" not in nl:
            elsewhere = sorted({f"{c[0]['key']} ({c[0]['file'][:5]})" for c in cs if c[0].get("key")})
            if elsewhere:
                problems.append((k, f"note: letters proposed only in other windows: {', '.join(elsewhere)}"))
        notes = []
        local = []
        d = map_placeholders(gist_en, v, nl, local, k, k.endswith("_One"))
        if d is not None:
            d = fix_tail(gist_en, v, d, notes)
            d = add_access_key(v, d, letter, local, k)
        problems.extend(local)
        if d is None:
            continue
        if notes:
            notes_all.append((k, notes))
        chosen[k] = d
        match_kind[k] = kind

    # Twins come in pairs: a count's _One and _Other, and a control's visible label and its
    # screen reader name (the comment of one says "same words as X" or "visible text is X").
    # One translated and the other not would label a control in one language and name it in
    # the other. Dropping one may orphan another, so repeat until nothing changes.
    twin_ref = re.compile(r"(?:same words as|visible text is) (\w+)(?: and (\w+))?")
    links = []
    for k, _, c in entries:
        if k.endswith("_One") and k[:-4] + "_Other" in english:
            links.append((k, k[:-4] + "_Other", "plural"))
        m = twin_ref.search(c or "")
        if m:
            for g in m.groups():
                if g and g in english and g != k:
                    links.append((k, g, "label/name"))
    for name, vis in xaml_pairs(resx_path.parents[1]):
        links.append((name, vis, "label/name (XAML)"))
    plural_drop = []
    changed = True
    while changed:
        changed = False
        for a, b, why in links:
            if (a in chosen) != (b in chosen):
                gone, other = (a, b) if a in chosen else (b, a)
                chosen.pop(gone)
                plural_drop.append((gone, other, why))
                changed = True

    # Write the satellite, in the English order.
    lines = [
        '<?xml version="1.0" encoding="utf-8"?>',
        "<!--",
        "  QuickMail's Dutch strings (#1313), from the translation contributed in #1288. A key that is",
        "  not here falls back to the English in Strings.resx. Placeholders and access keys follow the",
        "  rules in Strings.resx.",
        "-->",
        "<root>",
        '  <resheader name="resmimetype"><value>text/microsoft-resx</value></resheader>',
        '  <resheader name="version"><value>2.0</value></resheader>',
        '  <resheader name="reader"><value>System.Resources.ResXResourceReader, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value></resheader>',
        '  <resheader name="writer"><value>System.Resources.ResXResourceWriter, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value></resheader>',
        "",
    ]
    for k, v, _ in entries:
        if k in chosen:
            lines.append(f'  <data name="{k}" xml:space="preserve">')
            lines.append(f"    <value>{escape(chosen[k])}</value>")
            lines.append("  </data>")
    lines.append("</root>")
    out_path.write_text("\n".join(lines) + "\n", encoding="utf-8")

    # Reports.
    prefix = lambda k: k.split("_")[0] + "_"
    total = collections.Counter(prefix(k) for k, _, _ in entries)
    done = collections.Counter(prefix(k) for k in chosen)
    r = []
    r.append(f"pairs: {len(pairs)}; pair matches by kind: {dict(kinds)}")
    r.append(f"keys translated: {len(chosen)} / {len(entries)}")
    r.append("keys by how they matched: " + str(dict(collections.Counter(match_kind[k] for k in chosen))))
    r.append(f"unmatched pairs: {len(unmatched)}")
    r.append("")
    r.append("coverage by prefix (translated / total, left in English):")
    for pf, n in total.most_common():
        r.append(f"  {pf:14s} {done[pf]:4d} / {n:4d}   ({n - done[pf]} left)")
    (report / "report.txt").write_text("\n".join(r) + "\n", encoding="utf-8")
    print("\n".join(r))

    with open(report / "unmatched-pairs.txt", "w", encoding="utf-8") as f:
        for p in unmatched:
            f.write(f"{p['file']}:{p['line']}: {p['en']!s} -> {p['nl']!s}\n")
    with open(report / "translated-keys.tsv", "w", encoding="utf-8") as f:
        f.write("key\tmatch\tsource\tenglish\tdutch\n")
        for k, v, _ in entries:
            if k in chosen:
                src = cands[k][0][0]
                f.write(f"{k}\t{match_kind[k]}\t{src['file'][:5]}:{src['line']}\t{v}\t{chosen[k]}\n")
    with open(report / "truncated-pairs.txt", "w", encoding="utf-8") as f:
        for p in truncated_pairs:
            f.write(f"{p['file']}:{p['line']}: {p['en']!s} -> {p['nl']!s}\n")
    with open(report / "problems.txt", "w", encoding="utf-8") as f:
        for k, msg in problems:
            f.write(f"{k} [{english[k]}]: {msg}\n")
        for k, other, why in plural_drop:
            f.write(f"{k}: left out, its {why} twin {other} has no Dutch\n")
    with open(report / "conflicts.txt", "w", encoding="utf-8") as f:
        for k, v, ds in conflicts:
            f.write(f"{k} [{v}] used '{ds[0][0]}' ({ds[0][1]}:{ds[0][2]}); also: " +
                    "; ".join(f"'{d}' ({fl}:{ln})" for d, fl, ln in ds[1:]) + "\n")
    with open(report / "tail-adjustments.txt", "w", encoding="utf-8") as f:
        for k, n in notes_all:
            f.write(f"{k}: {', '.join(n)} -> {chosen.get(k, '(left out: twin rule)')}\n")
    with open(report / "untranslated-keys.txt", "w", encoding="utf-8") as f:
        for k, v, _ in entries:
            if k not in chosen:
                f.write(f"{k}\t{v}\n")


if __name__ == "__main__":
    main()

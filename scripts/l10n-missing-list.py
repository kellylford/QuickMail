#!/usr/bin/env python3
"""Regenerate docs/localization/nl/missing/: the strings that still have no Dutch.

Run from anywhere:  python -I scripts/l10n-missing-list.py

Reads QuickMail/Resources/Strings.resx (English, with translator comments) and
Strings.nl.resx (Dutch so far). Every key in the first that is not in the second
is written, one line per string, to a Markdown file for a volunteer translator:

    - Save Draft →   `Compose_SaveDraft`

Files are grouped by window or area (see AREAS) and numbered from most used to
least used. Controls whose Dutch was set aside until the rest of the control is
translated go to 00-set-aside.md, with the earlier proposal shown as a note; they
are read from docs/localization/nl/set-aside-source.md.

Nothing is translated here. Run it again after each batch of Dutch is merged.
"""
import argparse
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
RES = ROOT / "QuickMail" / "Resources"
OUT = ROOT / "docs" / "localization" / "nl" / "missing"
SET_ASIDE_SRC = ROOT / "docs" / "localization" / "nl" / "set-aside-source.md"

# (window or area name, key prefixes). Order is roughly most used to least used.
# A "Vm" prefix goes with its window.
AREAS = [
    ("Main window", ["MainWindow", "MainVm", "MainVmParts", "RowSpeech", "Tabs", "OpenedMessage",
                     "LinkMenu", "RecentFolderMenu", "ConversationGroup", "SenderList", "MessageTab",
                     "CommandPalette", "CommandPaletteVm", "Toast"]),
    ("New message window", ["Compose", "ComposeVm", "ComposeAddress", "ComposeFormat", "FormattingList",
                            "InsertLink", "MarkdownPreview", "ImageDescription", "TemplatePicker",
                            "TemplatePickerVm", "GrabAddresses", "ForwardAttachment", "InlineImages",
                            "ClipboardStaging", "WebPictures"]),
    ("Message window", ["MessageWindow", "MessageBody", "MessageSaver", "MessageSaveUi", "MessageExport",
                        "Attachment", "MailMessage"]),
    ("Settings", ["Settings", "SettingsVm", "KeyCapture", "LaunchAtSignIn", "RegionalDates"]),
    ("Address book", ["AddressBook", "AddressBookVm", "Groups", "GroupManager", "PeopleSentTo",
                      "PeopleSentToVm", "ICloudContacts", "CardDav"]),
    ("Calendar", ["Calendar", "CalendarVm", "CalendarEvent", "EventEditor", "EventEditorVm", "EventCard",
                  "EventAttendee", "MonthCell", "RecurrenceRule", "CalendarRefusal", "CalendarSync",
                  "CalendarInvitations", "Ics", "GoToDate", "CalDav"]),
    ("Rules", ["RulesVm", "ServerRule"]),
    ("Accounts", ["AddAccount", "AccountManager", "AccountManagerVm", "AccountEditor", "Account", "Imap",
                  "Pop3", "SharedMailbox", "Providers", "SignIn", "AdminConsent", "GoogleOAuth",
                  "MailService"]),
    ("Themes", ["ThemeDescriber", "ThemeManager", "ThemeManagerVm", "ThemeDefinition", "ThemeService",
                "Styles"]),
    ("Sounds", ["SoundCatalog", "SoundSchemeUpdate", "SoundSchemeFile", "SoundSchemeName", "SoundGallery",
                "SoundGalleryVm", "SoundTutorial", "SoundTutorialVm", "SoundService"]),
    ("Import and export settings", ["ImportSettings", "ImportSettingsVm", "ExportSettings",
                                    "ExportSettingsVm", "SettingsImported", "SettingsImportedVm"]),
    ("Message list fields, views and search", ["RowField", "RowFields", "RowFieldsVm", "ViewManager",
                                               "ViewManagerVm", "AdvancedSearch", "AdvancedSearchVm",
                                               "FlagManagerVm", "WatchedConversations",
                                               "WatchedConversationsVm"]),
    ("Folders", ["Folder", "FolderRename", "FolderRemap", "NewFolder", "RenameFolder", "RenameFolderVm",
                 "FolderPicker"]),
    ("Properties", ["Properties", "PropertiesVm"]),
    ("Spell check", ["SpellCheck", "SpellCheckVm"]),
    ("Diagnostics and bug reports", ["Diagnostics", "DiagnosticsVm", "FailureReport", "ReportBug",
                                     "Update", "About"]),
    ("Outbox", ["Outbox"]),
]
# Anything not listed goes to a last file, "Other messages", under a heading per prefix.

PREFIX_AREA = {p: i for i, (_, ps) in enumerate(AREAS) for p in ps}
KEY_RE = re.compile(r"\b[A-Z][A-Za-z0-9]*_[A-Za-z0-9_]+\b")
TOGETHER_RE = re.compile(r"together|same words|visible text is|the same as|same as", re.I)
GROUP_RE = re.compile(r"which must be unique among these: (.*?)(?:\.(?= [A-Z])|\.?$)", re.S)


def load(path):
    out = {}
    for e in ET.parse(path).getroot().findall("data"):
        out[e.get("name")] = (e.findtext("value") or "", (e.findtext("comment") or "").strip())
    return out


def sentences(text):
    return re.split(r"(?<=[.;])\s+", text)


def parse_set_aside(path):
    """Returns [(title, [keys still needed], {key: earlier Dutch})] in file order."""
    controls = []
    if not path.exists():
        return controls
    cur = None
    for line in path.read_text(encoding="utf-8").splitlines():
        if line.startswith("### "):
            cur = (line[4:].strip(), [], {})
            controls.append(cur)
            continue
        m = re.match(r"- .*\(`([A-Za-z0-9_]+)`\)(?::\s*(.*))?$", line)
        if m and cur:
            key, dutch = m.group(1), (m.group(2) or "").strip()
            cur[1].append(key)
            if dutch:
                cur[2][key] = dutch
    return controls


def area_of(key):
    prefix = key.split("_")[0]
    return PREFIX_AREA.get(prefix, len(AREAS)), prefix


def camel_words(s):
    return re.sub(r"(?<=[a-z0-9])(?=[A-Z])", " ", s)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--set-aside", default=str(SET_ASIDE_SRC))
    args = ap.parse_args()

    en = load(RES / "Strings.resx")
    nl = load(RES / "Strings.nl.resx")
    order = {k: i for i, k in enumerate(en)}
    missing = [k for k in en if k not in nl]
    missing_set = set(missing)

    # 00: controls with Dutch set aside.
    aside_controls = []
    aside_keys = set()
    for title, keys, dutch in parse_set_aside(Path(args.set_aside)):
        keys = [k for k in keys if k in missing_set and k not in aside_keys]
        if keys:
            aside_controls.append((title, keys, dutch))
            aside_keys.update(keys)

    rest = [k for k in missing if k not in aside_keys]

    # Group access-key phrases and group items that must be translated together.
    group_of = {}
    group_ids = {}
    for k in rest:
        m = GROUP_RE.search(en[k][1])
        if m:
            group_of[k] = group_ids.setdefault(m.group(1).strip(), len(group_ids))
    group_text = {v: k for k, v in group_ids.items()}

    parent = {k: k for k in rest}

    def find(x):
        while parent[x] != x:
            parent[x] = parent[parent[x]]
            x = parent[x]
        return x

    def union(a, b):
        if a in parent and b in parent:
            ra, rb = find(a), find(b)
            if ra != rb:
                parent[max(ra, rb, key=order.get)] = min(ra, rb, key=order.get)

    for k in rest:
        for s in sentences(en[k][1]):
            if TOGETHER_RE.search(s):
                for ref in KEY_RE.findall(s):
                    if ref != k:
                        union(k, ref)
        for suf, other in (("_One", "_Other"), ("_Other", "_One")):
            if k.endswith(suf):
                union(k, k[: -len(suf)] + other)

    clusters = {}
    for k in rest:
        clusters.setdefault(find(k), []).append(k)
    for c in clusters.values():
        c.sort(key=order.get)

    # Assign each cluster to the file of its first member.
    files = {}
    for c in clusters.values():
        area, prefix = area_of(c[0])
        files.setdefault(area, []).append(c)

    def line_for(k, earlier=None):
        value, comment = en[k]
        out = [f"- {value} →   `{k}`"]
        if k.endswith("_One"):
            out.append(f"  - Singular: used when the count is 1. The plural is `{k[:-4]}_Other`.")
        elif k.endswith("_Other"):
            out.append(f"  - Plural: used for any other count. The singular is `{k[:-6]}_One`.")
        if re.search(r"\{\d+\}", value):
            ph = [f"{a} is {b.strip()}" for a, b in re.findall(r"(\{\d+\}) is ([^;.]*)", comment)]
            if ph:
                out.append("  - Placeholders stay as they are: " + "; ".join(ph) + ".")
            else:
                out.append("  - Placeholders such as {0} stay as they are.")
        if comment and not re.fullmatch(r"Translates:?", comment):
            note = GROUP_RE.sub("which must be unique within the group listed above.", comment)
            out.append(f"  - Context: {note}")
        if earlier:
            out.append(f"  - Earlier proposal: {earlier}")
        return out

    def render_cluster(c):
        lines = []
        if len(c) > 1:
            title = " / ".join(en[k][0] for k in c)
            if len(title) > 70:
                title = title[:67] + "..."
            lines += [f"#### Translate together: {title}", ""]
        for k in c:
            lines += line_for(k)
        lines.append("")
        return lines

    def render_clusters(cs, heading_level_prefix=""):
        lines = []
        grouped = {}
        plain = []
        for c in cs:
            gid = next((group_of[k] for k in c if k in group_of), None)
            (plain if gid is None else grouped.setdefault(gid, [])).append(c)
        for gid in sorted(grouped):
            lines += [f"### Access key group", "",
                      "The access keys (the underscore letters) in this group must all be different. "
                      f"The group is: {group_text[gid]}.", ""]
            for c in grouped[gid]:
                lines += render_cluster(c)
        if plain:
            if grouped:
                lines += ["### Other strings", ""]
            for c in plain:
                lines += render_cluster(c)
        return lines

    results = []  # (filename, title, count, body lines)

    if aside_controls:
        body = []
        n = 0
        for title, keys, dutch in aside_controls:
            body += [f"### {title}", ""]
            for k in keys:
                body += line_for(k, dutch.get(k))
                n += 1
            body.append("")
        results.append(("00-set-aside.md", "Dutch set aside", n, body, True))

    idx = 1
    for area in sorted(files):
        cs = sorted(files[area], key=lambda c: order[c[0]])
        n = sum(len(c) for c in cs)
        if area < len(AREAS):
            title = AREAS[area][0]
            body = render_clusters(cs)
        else:
            title = "Other messages"
            body = []
            by_prefix = {}
            for c in cs:
                by_prefix.setdefault(c[0].split("_")[0], []).append(c)
            for prefix in sorted(by_prefix, key=lambda p: order[by_prefix[p][0][0]]):
                body += [f"## {camel_words(prefix)}", ""]
                body += render_clusters(by_prefix[prefix])
        fname = f"{idx:02d}-" + re.sub(r"[^a-z0-9]+", "-", title.lower()).strip("-") + ".md"
        results.append((fname, title, n, body, False))
        idx += 1

    total = sum(r[2] for r in results)
    OUT.mkdir(parents=True, exist_ok=True)
    for old in OUT.glob("*.md"):
        if old.name != "README.md":
            old.unlink()
    for fname, title, n, body, aside in results:
        head = [f"# {title}: strings that still need Dutch", ""]
        if aside:
            head += ["Each control below has Dutch for some of its strings but not all. A control's text, "
                     "name, help text and heading stay in one language together, so the Dutch for these "
                     "was set aside until the rest of the control has Dutch. Where there is an earlier "
                     "proposal, it is shown under the string. Please check it and write the Dutch for the "
                     "whole control.", ""]
        head += [f"{n} strings. Write the Dutch after the arrow and keep the key in backticks.", ""]
        (OUT / fname).write_text("\n".join(head + body).rstrip() + "\n", encoding="utf-8", newline="\n")

    listing = ("\n".join(f"- [{t}]({f}): {n}" for f, t, n, _, _ in results)
               or "None right now: every string has Dutch.")
    readme = f"""# Strings that still need Dutch

These files list every QuickMail string that has no Dutch yet, one per line, grouped by window or
area, with the most used windows first. They are for the Dutch translation in issue #1288.

## How to fill them in

- Write the Dutch after the arrow, and leave the key in backticks at the end of the line. The key
  maps your text back to the right string.
- Do as many as you like, in any order, at your own pace. Doing none at all is fine too.
- Some lines have a note underneath. It says where the string appears. Please read it, because the
  same English word can need different Dutch in different places.
- Strings under a "Translate together" heading belong to one control. Translate them with the same
  words.

## Access keys

An underscore before a letter marks the access key, as in `_Save`. Keep the underscore in your Dutch
and put it before the letter you choose. Within one group of strings that appear together, every
access key must be different. Where a group has a list, the file says so above it.

## Placeholders

Text in braces, such as `{{0}}` or `{{1}}`, is filled in by the program with a number or a name. Keep
it exactly as it is. A note says what each one stands for. A pair of lines ending in `_One` and
`_Other` is the singular and the plural of one sentence.

## English stays until a control is done

A control's text, name and help text are kept in one language together. Until every string of a
control has Dutch, the control stays in English, so a partly translated control is no problem.

## Files

{listing}

Total: {total} strings.

## Dutch set aside

Some controls already have Dutch for part of their strings. That Dutch is not used until the rest
of the control is translated. It is kept, with each earlier proposal, in `00-set-aside.md`.

These files are generated by `scripts/l10n-missing-list.py`, so they can be made again after each
batch of Dutch is merged.
"""
    if not any(name == "00-set-aside.md" for name, *_ in results):
        # Nothing is set aside, so there is no 00-set-aside.md to point to.
        start = readme.index("## Dutch set aside\n")
        readme = readme[:start] + readme[readme.index("These files are generated", start):]
    (OUT / "README.md").write_text(readme, encoding="utf-8", newline="\n")

    # Check: every key without Dutch is on exactly one line.
    count = 0
    seen = []
    for fname, *_ in results:
        for line in (OUT / fname).read_text(encoding="utf-8").splitlines():
            m = re.match(r"- .* →   `([A-Za-z0-9_]+)`$", line)
            if m:
                count += 1
                seen.append(m.group(1))
    ok = count == len(missing) and sorted(seen) == sorted(missing)
    print(f"keys without Dutch: {len(missing)}; lines written: {count}; {'OK' if ok else 'MISMATCH'}")
    for fname, title, n, *_ in results:
        print(f"{fname}: {n}")
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())

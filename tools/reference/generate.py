"""Writes the Tempo reference: every window, page, control, setting, DG645 command, type, member and test.

    pip install -r tools/reference/requirements.txt
    python3 tools/reference/generate.py                      # docs/REFERENCE.md, links relative to the repository
    python3 tools/reference/generate.py --out Tempo-Reference.md \
        --link-base https://github.com/OWNER/REPO/blob/v1.0.42/ --version 1.0.42 --commit abc1234

Every release attaches a copy made the second way (see .github/workflows/build-and-release.yml), with links to the
source as it was at that release's tag.
"""

from __future__ import annotations

import argparse
import re
import sys
from collections import defaultdict
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))

import descriptions  # noqa: E402
from csmodel import CodeModel, Member, TypeInfo, mnemonics_in  # noqa: E402
from uimodel import KIND_TAGS, UiFile, UiItem, UiModel  # noqa: E402

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "docs" / "REFERENCE.md"
LINK_BASE = "../"

PAGE_TITLES = {
    "MainWindow": "Main window",
    "App": "App templates: how each kind of setting is drawn",
    "InstrumentPage": "Instrument page: header and command bar",
    "SessionView": "Instrument session: page tabs and communication log",
    "DelaysView": "Delays page",
    "OutputsView": "Outputs page",
    "TriggerView": "Trigger page",
    "BurstView": "Burst page",
    "ScanView": "Scan page",
    "SetupsView": "Setups page",
    "StatusView": "Status page",
    "InterfacesView": "Interfaces page",
    "TerminalView": "Terminal page",
    "ChannelOverviewView": "All channels page",
    "AboutWindow": "About window",
    "AuditTrailWindow": "Audit trail window",
    "DiscoveryWindow": "Find instruments window",
    "HelpWindow": "Help window (user guide)",
    "MessageDialog": "Message dialog (messages and questions)",
    "ProfileEditorWindow": "Instrument editor window (add and edit)",
    "Colors": "Colours and brushes",
    "Controls": "Control themes",
    "Styles": "Styles",
}

KIND_ORDER = ["constructor", "property", "event", "method", "indexer", "operator", "field", "enum value", "destructor"]


# ---------------------------------------------------------------------------------------------------- helpers


def cell(text: str) -> str:
    return re.sub(r"\s+", " ", text or "").replace("|", "\\|").strip()


def code(text: str) -> str:
    text = re.sub(r"\s+", " ", text).strip()
    ticks = "``" if "`" in text else "`"
    pad = " " if ticks == "``" else ""
    return f"{ticks}{pad}{text}{pad}{ticks}"


def src_link(path: Path, line: int) -> str:
    return f"[{path.name}:{line}]({LINK_BASE}{path.as_posix()}#L{line})"


def tags(*names: str) -> str:
    seen: list[str] = []
    for n in names:
        if n and n not in seen:
            seen.append(n)
    return " ".join(f"`#{n}`" for n in seen)


def humanise(name: str) -> str:
    words = re.sub(r"(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", " ", name).split()
    if not words:
        return name
    out = [words[0]] + [w if (len(w) > 1 and w.isupper()) or re.match(r"^[A-Z]{2,}\d*$", w) else w.lower() for w in words[1:]]
    return " ".join(out)


UNITS = {"Frequency": "Hz", "Time": "s", "Voltage": "V"}
PREFIXES = [(1e9, "G"), (1e6, "M"), (1e3, "k"), (1, ""), (1e-3, "m"), (1e-6, "\u00b5"), (1e-9, "n"), (1e-12, "p")]


def limit(expr: str, quantity: str) -> str:
    """A limit as people read it: 100e-6 for a frequency is 100 µHz. Expressions that are not numbers stay as code."""
    if not expr:
        return "\u2014"
    try:
        value = float(eval(expr.replace("_", ""), {"__builtins__": {}}, {}))  # literals such as 10e6, -3.5, 1 << 20
    except Exception:
        return code(expr)
    unit = UNITS.get(quantity, "")
    if not unit:
        return f"{value:g}"
    if unit == "V" or value == 0 or (unit == "s" and abs(value) >= 1):
        return f"{value:g} {unit}"
    for scale, prefix in PREFIXES:
        if abs(value) >= scale * (1 - 1e-12):
            return f"{value / scale:g} {prefix}{unit}"
    return f"{value:g} {unit}"


def area(t: TypeInfo) -> str:
    parts = t.file.parts
    if parts[0] == "tests":
        return "tests"
    sub = parts[2:-1]
    return sub[0].lower() if sub else "root"


def project_tag(project: str) -> str:
    return project.lower()


# ---------------------------------------------------------------------------------------------------- generator


class Reference:
    def __init__(self) -> None:
        self.code = CodeModel(ROOT).load(["src", "tests"])
        self.ui = UiModel(ROOT, self.code).load("src/StanfordController.App")
        self.known = self.code.mnemonics()
        self.client = self.code.by_name["Dg645Client"]
        self.simulator = self.code.by_name.get("Dg645Simulator")
        self.methods_by_name: dict[str, list[Member]] = defaultdict(list)
        for m in self.code.all_members():
            if m.owner.project != "Tests":
                self.methods_by_name[m.name].append(m)
        self.ui_users: dict[int, list[UiItem]] = defaultdict(list)
        for f in self.ui.files:
            for item in f.items:
                for ref in item.bindings:
                    for member in ref.chain[-1:] if ref.chain else ([ref.member] if ref.member else []):
                        if item not in self.ui_users[id(member)]:
                            self.ui_users[id(member)].append(item)
                if item.handler is not None:
                    self.ui_users[id(item.handler)].append(item)
        self.calls: dict[int, list[Member]] = {}
        self.callers: dict[int, list[Member]] = defaultdict(list)
        for m in self.code.all_members():
            resolved = self._resolve_calls(m)
            self.calls[id(m)] = resolved
            for target in resolved:
                if m not in self.callers[id(target)]:
                    self.callers[id(target)].append(m)
        self.views_of: dict[str, list[UiFile]] = defaultdict(list)
        for f in self.ui.files:
            if f.data_type:
                self.views_of[f.data_type].append(f)
        self.hosts: dict[str, list[UiItem]] = defaultdict(list)
        for f in self.ui.files:
            for item in f.items:
                if item.kind == "Component":
                    self.hosts[item.label].append(item)
        self.tag_counts: dict[str, int] = defaultdict(int)
        self.used_descriptions: set[str] = set()
        # The first tooltip found for a command describes every item that runs it (a menu item and a button, say).
        self.command_text: dict[int, str] = {}
        for f in self.ui.files:
            for item in f.items:
                if item.command is not None and item.description and id(item.command) not in self.command_text:
                    self.command_text[id(item.command)] = item.description[0]
        # Labels written as Dg645Names.Describe(InterfaceSetting.GpibAddress) are shown as the text Describe gives.
        names = (ROOT / "src/StanfordController.Core/Protocol/Dg645Names.cs").read_text(encoding="utf-8")
        described = dict(re.findall(r'(\w+\.\w+)\s*=>\s*"([^"]+)"', names))
        self.described = described
        for m in self.code.all_members():
            if m.parameter is not None:
                d = re.fullmatch(r"Dg645Names\.Describe\((\w+\.\w+)\)", m.parameter.label)
                if d and d.group(1) in described:
                    m.parameter.label = described[d.group(1)]
                # "{output} amplitude" is one setting per output: "(each output) amplitude".
                m.parameter.label = re.sub(r"\{(\w+)\}\s*", lambda g: f"(each {'input' if g.group(1) == 'Label' else g.group(1).lower()}) ",
                                           m.parameter.label)

    # -- analysis

    def _resolve_calls(self, m: Member) -> list[Member]:
        out: list[Member] = []
        for name in dict.fromkeys(m.calls):
            if name == m.name:
                continue
            same = [x for x in m.owner.members if x.name == name and x.kind in ("method", "property", "constructor")]
            candidates = same or [x for x in self.methods_by_name.get(name, []) if x.kind == "method"]
            if len(candidates) == 1 or (same and len(candidates) >= 1):
                for c in candidates[:1] if not same else same[:1]:
                    if c is not m and c not in out:
                        out.append(c)
            elif name.endswith("Async") and candidates:
                client = [c for c in candidates if c.owner is self.client]
                if len(client) >= 1 and client[0] not in out:
                    out.append(client[0])
        return out

    def describe(self, m: Member | None) -> str:
        """A member's documentation, the documentation it inherits, or failing that its entry in descriptions.py."""
        if m is None:
            return ""
        if m.doc.text and not m.doc.text.startswith("(Documentation inherited"):
            return m.doc.text
        inherited = self.inherited(m)
        if inherited:
            return inherited
        key = f"{m.owner.name}.{m.name}"
        if key in descriptions.MEMBERS:
            self.used_descriptions.add(key)
            return descriptions.MEMBERS[key]
        return ""

    def dg645(self, m: Member) -> list[str]:
        found = mnemonics_in(m.literals, self.known)
        if m.owner is not self.client and m.owner is not self.simulator:
            for target in self.calls.get(id(m), []):
                if target.owner is self.client:
                    for x in mnemonics_in(target.literals, self.known):
                        if x not in found:
                            found.append(x)
        if m.parameter is not None:
            for name in m.parameter.read_calls + m.parameter.write_calls:
                for target in self.client.members:
                    if target.name == name:
                        for x in mnemonics_in(target.literals, self.known):
                            if x not in found:
                                found.append(x)
        return found

    def dg645_tags(self, mnemonics: list[str]) -> list[str]:
        if len(mnemonics) > 8:
            return [f"dg645:{len(mnemonics)}-commands"]
        return [f"dg645:{x}" for x in mnemonics]

    def member_tags(self, m: Member) -> list[str]:
        kind = m.kind.replace(" ", "-")
        if m.kind == "field" and "const" in m.modifiers:
            kind = "const"
        out = [kind, m.visibility.split()[0]]
        out += [x for x in ("static", "async", "abstract", "virtual", "override", "readonly", "sealed") if x in m.modifiers]
        if m.parameter:
            out.append("setting")
        if m.command or (m.kind == "property" and re.search(r"\bI?(Async)?(Relay)?Command\b", m.type) and m.name.endswith("Command")):
            out.append("command")
        if self.ui_users.get(id(m)):
            out.append("ui-bound")
        if m.is_test:
            out.append("test")
            if "Theory" in m.attributes:
                out.append("theory")
        out += self.dg645_tags(self.dg645(m))
        for t in out:
            self.tag_counts[t] += 1
        return out

    def type_tags(self, t: TypeInfo) -> list[str]:
        out = [project_tag(t.project), f"area:{area(t)}", t.kind.replace(" ", "-"), t.visibility]
        out += [x for x in ("static", "abstract", "sealed", "partial") if x in t.modifiers]
        if self.views_of.get(t.name):
            out.append("ui-bound")
        for x in out:
            self.tag_counts[x] += 1
        return out

    def link_member(self, m: Member, label: str | None = None) -> str:
        return f"[{label or (m.owner.name + '.' + m.name)}](#{m.anchor})"

    def link_type(self, name: str) -> str:
        bare = re.sub(r"<.*", "", name).strip().rstrip("?")
        t = self.code.by_name.get(bare)
        return f"[{cell(name)}](#{t.anchor})" if t else code(name)

    def link_item(self, item: UiItem) -> str:
        return f"[{item.id}](#{item.anchor})"

    def ui_label(self, item: UiItem) -> str:
        if item.kind == "Shortcut" and item.command is not None:
            return humanise(item.command.name.removesuffix("Command"))
        if item.parameter is not None and item.parameter.parameter is not None and (item.label.startswith("{") or item.kind == "Content"):
            return item.parameter.parameter.label
        if item.label.startswith("{"):
            if item.command is not None:
                return humanise(item.command.name.removesuffix("Command"))
            inner = item.label.strip("{}").split(".")[-1]
            return f"{humanise(inner)}"
        return item.label

    # ---------------------------------------------------------------------------------------- rendering

    def render(self) -> str:
        intro = (Path(__file__).parent / "intro.md").read_text(encoding="utf-8")
        parts = [
            self.part_ui(),
            self.part_shortcuts(),
            self.part_settings(),
            self.part_actions(),
            self.part_dg645(),
            self.part_code(),
            self.part_tests(),
            self.part_resources(),
        ]
        body = "\n\n".join(parts)
        stats = self.stats()
        return intro.replace("{{STATS}}", stats).rstrip() + "\n\n" + body + "\n\n" + self.part_tags() + "\n"

    def stats(self) -> str:
        types = [t for t in self.code.types if t.project != "Tests"]
        members = [m for t in types for m in t.members]
        tests = [m for m in self.code.all_members() if m.is_test]
        items = sum(len(f.items) for f in self.ui.files)
        settings = [m for m in members if m.parameter]
        commands = [m for m in members if m.command]
        return (
            "| What | How many |\n| --- | --- |\n"
            f"| Windows, pages and dialogs | {sum(1 for f in self.ui.files if f.sections)} |\n"
            f"| On-screen items (menus, buttons, fields, displays, shortcuts…) | {items} |\n"
            f"| Instrument settings (`#setting`) | {len(settings)} |\n"
            f"| Actions behind buttons and menus (`#command`) | {len(commands)} |\n"
            f"| DG645 remote commands | {len(self.code.catalog)} |\n"
            f"| Types in the program (classes, records, enums…) | {len(types)} |\n"
            f"| Members in the program (methods, properties, fields…) | {len(members)} |\n"
            f"| Automated tests (methods / cases) | {len(tests)} / {sum(m.test_cases for m in tests)} |\n"
            f"| Theme resources | {sum(len(f.resources) for f in self.ui.files)} |"
        )

    # -- user interface

    def part_ui(self) -> str:
        out = ['<a id="part-ui"></a>', "", "## User interface, item by item", "",
               "Every window and page, in the order they appear in their files. Each table lists the items in one section of the "
               "screen: its ID, what it is called on screen, what kind of control it is, what it does or shows (from its tooltip, "
               "help text and the setting behind it), what it is bound to in the view model, and its keyboard shortcut or DG645 "
               "commands. A name in braces, such as *{TriggerSummary}*, is text the program fills in.", ""]
        for f in self.ui.files:
            if not f.sections:
                continue
            out.append(self.ui_file(f))
        return "\n".join(out)

    def ui_file(self, f: UiFile) -> str:
        stem = f.path.stem
        title = PAGE_TITLES.get(stem, humanise(stem))
        lines = [f'<a id="{f.anchor}"></a>', "", f"### {title}", ""]
        meta = [tags("app", "ui:" + ("window" if f.root == "Window" else "page" if stem.endswith("View") or stem == "InstrumentPage" else "templates"))]
        meta.append(f"Defined in {src_link(f.path, 1)}")
        if f.data_type:
            meta.append(f"View model: {self.link_type(f.data_type)}")
        if f.code is not None:
            meta.append(f"Code-behind: [{f.code.name}](#{f.code.anchor})")
        if f.title and not f.title.startswith("{"):
            meta.append(f"Title: *{f.title}*")
        hosts = self.hosts.get(stem, [])
        if hosts:
            meta.append("Shown in: " + ", ".join(f"{self.link_item(h)}" + (f" ({h.context[-1]} tab)" if h.context else "") for h in hosts))
        lines.append(" · ".join(meta))
        lines.append("")
        doc = f.code.doc.text if f.code is not None else ""
        vm = self.code.by_name.get(f.data_type)
        shared = sum(1 for other in self.ui.files if other.data_type == f.data_type) > 1
        if doc:
            lines += [doc, ""]
        elif vm is not None and vm.doc.text and not shared:
            lines += [vm.doc.text, ""]
        lines.append(f"{len(f.items)} items.")
        lines.append("")
        for section in f.sections:
            if section.title:
                lines += [f"#### {title.split(':')[0]} ▸ {section.title}", ""]
                if section.help:
                    lines += [f"*{section.help}*", ""]
            lines.append("| ID | Item | Kind | What it does or shows | Bound to | Shortcut · DG645 |")
            lines.append("| --- | --- | --- | --- | --- | --- |")
            for item in section.items:
                lines.append(self.ui_row(item))
            lines.append("")
        return "\n".join(lines)

    def ui_row(self, item: UiItem) -> str:
        label = self.ui_label(item)
        kind = item.kind
        what: list[str] = []
        if item.parameter is not None and item.parameter.parameter is not None:
            p = item.parameter.parameter
            limits = ""
            if p.minimum or p.maximum:
                limits = f" Limits: {limit(p.minimum, p.quantity)} to {limit(p.maximum, p.quantity)}."
            what.append(f"Instrument setting *{p.label}* ({p.factory}{', ' + p.quantity.lower() if p.quantity else ''}).{limits}")
            if p.hint:
                what.append(p.hint)
            elif self.describe(item.parameter):
                what.append(self.describe(item.parameter))
        what += [d for d in item.description if d not in what]
        if item.command is not None:
            command_doc = self.describe(item.command)
            if not command_doc and item.command.command is not None:
                handler = next((item.command.owner.member(h) for h in item.command.command.handler_calls if item.command.owner.member(h)), None)
                command_doc = self.describe(handler)
            if command_doc and command_doc not in what:
                what.append(command_doc)
            if item.command.command and item.command.command.reasons:
                what.append("Unavailable when: " + "; ".join(dict.fromkeys(item.command.command.reasons)))
        if item.handler is not None and self.describe(item.handler):
            what.append(self.describe(item.handler))
        if not what and item.command is not None and id(item.command) in self.command_text:
            what.append(self.command_text[id(item.command)])
        if not what:
            target = next((b.member for b in item.bindings if b.member is not None and b.attribute in ("Text", "Content", "ItemsSource", "IsChecked", "SelectedItem", "Value", "IsVisible")), None)
            if self.describe(target):
                what.append(self.describe(target))
        if not what:
            key = f"{item.file.stem}:{item.label}"
            if key in descriptions.ITEMS:
                self.used_descriptions.add(key)
                what.append(descriptions.ITEMS[key])
        if not what:
            what += self.fallback(item)
        if kind == "Caption":
            what = [f"Fixed text: *{item.label}*"]
            label = "Caption"
        if item.context and kind != "Menu item":
            pass
        bound: list[str] = []
        for ref in item.bindings:
            if ref.attribute.startswith("Classes.") or ref.attribute in ("Foreground", "Background"):
                continue
            target = ref.member
            name = ref.attribute.replace("inf:", "").split(".")[-1] if "." in ref.attribute and not ref.attribute.startswith("ToolTip") else ref.attribute
            if target is not None:
                bound.append(f"{name}: {self.link_member(target, ('not ' if ref.negated else '') + ref.path)}")
            elif ref.path:
                bound.append(f"{name}: {code(ref.path)}")
        if item.handler is not None:
            bound.append(f"Click: {self.link_member(item.handler)}")
        elif item.handler_name:
            bound.append(f"Click: {code(item.handler_name)}")
        extra: list[str] = []
        if item.shortcut:
            extra.append(f"**{item.shortcut}**")
        mnemonics: list[str] = []
        if item.parameter is not None:
            mnemonics += self.dg645(item.parameter)
        if item.command is not None and item.command.command is not None:
            for h in item.command.command.handler_calls:
                target = item.command.owner.member(h)
                if target is not None:
                    mnemonics += [x for x in self.dg645(target) if x not in mnemonics]
        if mnemonics:
            extra.append(" ".join(f"[{x}](#cmd-{x.lstrip('*').lower()})" for x in mnemonics[:8]) + (" …" if len(mnemonics) > 8 else ""))
        kind_tag = "ui:" + KIND_TAGS.get(kind, "item")
        tag_list = [kind_tag] + (["shortcut"] if item.shortcut else [])
        for t in tag_list:
            self.tag_counts[t] += 1
        where = " ▸ ".join(item.context) + " ▸ " if item.context and kind not in ("Menu item",) and item.context[-1] not in label else ""
        return (f'| <a id="{item.anchor}"></a>{item.id} | {cell(where + label)} | {cell(kind)} {tags(*tag_list)} | {cell(" ".join(what))} '
                f"| {'<br>'.join(cell(b) for b in bound)} | {cell(' · '.join(extra))} · {src_link(item.file, item.line)} |")

    def inherited(self, m: Member) -> str:
        """The documentation of the interface member or base member this one implements or overrides."""
        if m.kind not in ("method", "property", "event"):
            return ""
        seen: set[str] = set()
        queue = list(m.owner.bases)
        while queue:
            name = re.sub(r"<.*|\(.*", "", queue.pop(0)).strip()
            if name in seen:
                continue
            seen.add(name)
            t = self.code.by_name.get(name)
            if t is None:
                continue
            other = t.member(m.name)
            if other is not None and other.doc.text and not other.doc.text.startswith("(Documentation inherited"):
                return f"{other.doc.text} (From [{t.name}](#{other.anchor}).)"
            queue += t.bases
        return ""

    def derived(self, m: Member) -> str:
        """For a member with no documentation: what can be read from the code itself. Shown in italics."""
        if m.kind == "enum value":
            key = f"{m.owner.name}.{m.name}"
            return f"Shown as \u201c{self.described[key]}\u201d." if key in self.described else f"{humanise(m.name)}."
        if m.kind == "constructor":
            return f"Creates a {m.owner.name}."
        if m.kind == "field":
            return ""
        arrow = re.search(r"=>\s*(.+?);?\s*$", re.sub(r"\s+", " ", m.body)) if "=>" in m.body.split("{")[0] or m.kind == "property" else None
        if arrow and "{ get" not in m.body.split("=>")[0] and len(arrow.group(1)) <= 160:
            expr = arrow.group(1).rstrip(";").strip()
            if m.kind == "property":
                return f"Value: {code(expr)}."
            return ("Does: " if m.type == "void" else "Returns: ") + code(expr) + "."
        attached = re.fullmatch(r"(Get|Set)(\w+)", m.name)
        if attached and "static" in m.modifiers and m.owner.member(attached.group(2) + "Property") is not None:
            field = m.owner.member(attached.group(2) + "Property")
            what = self.describe(field) or f"the {humanise(attached.group(2)).lower()} attached property"
            return f"{'Reads' if attached.group(1) == 'Get' else 'Sets'} the {attached.group(2)} attached property. {what}"
        handler = re.fullmatch(r"On(\w+)", m.name)
        if handler and "sender" in m.signature:
            return f"Handles {humanise(handler.group(1)).lower()}."
        if "override" in m.modifiers:
            return f"Overrides the base type's {m.name}."
        if m.kind == "property":
            return f"{humanise(m.name)}" + (" (can be changed)." if "set;" in m.accessors and "private set" not in m.accessors else ".")
        if m.kind == "method":
            name = m.name.removesuffix("Async")
            return f"{humanise(name)}" + (", without blocking" if m.name.endswith("Async") else "") + "."
        return ""

    def member_exists(self, key: str) -> bool:
        owner, _, name = key.partition(".")
        t = self.code.by_name.get(owner)
        return t is not None and t.member(name) is not None

    def fallback(self, item: UiItem) -> list[str]:
        """What an item is for when nothing in the code says: tabs, embedded pages, menu headings and the like."""
        if item.kind == "Tab":
            target = next((h for hs in self.hosts.values() for h in hs if h.context and h.context[-1] == item.label), None)
            return [f"Opens the {item.label} page" + (f" ({self.link_item(target)})." if target else ".")]
        if item.kind == "Component":
            f = next((x for x in self.ui.files if x.path.stem == item.label), None)
            if f is not None:
                return [f"Shows the [{PAGE_TITLES.get(f.path.stem, f.path.stem)}](#{f.anchor})."]
            t = self.code.by_name.get(item.label)
            if item.label == "SeriesSwatch":
                return ["A colour swatch matching this channel's or output's colour in the timing diagram."]
            if t is not None and t.doc.text:
                return [t.doc.text]
            if "Timing diagram" in item.label:
                t = self.code.by_name.get("TimingDiagram")
                return [t.doc.text] if t is not None and t.doc.text else []
        if item.kind == "Menu item" and "▸" not in item.label:
            return [f"Opens the {item.label} menu."]
        if item.kind == "Indicator":
            return ["Coloured by the connection: hollow when not connected, green when connected, amber while connecting or not "
                    "responding, red when the connection failed or was lost."]
        if item.kind == "Progress bar":
            return ["Shows that a long operation, such as reading every setting, is in progress."]
        return []

    # -- shortcuts

    def part_shortcuts(self) -> str:
        rows = []
        for f in self.ui.files:
            for item in f.items:
                if not item.shortcut:
                    continue
                action = self.ui_label(item) if item.kind != "Shortcut" else (humanise(item.command.name.removesuffix("Command")) if item.command else item.label)
                target = self.link_member(item.command) if item.command else (self.link_member(item.handler) if item.handler else "")
                rows.append((item.shortcut, action, PAGE_TITLES.get(f.path.stem, f.path.stem), item, target))
        rows.sort(key=lambda r: (r[2] != "Main window", r[2], r[0]))
        out = ['<a id="part-shortcuts"></a>', "", "## Keyboard shortcuts", "",
               "Every shortcut defined on a window or shown beside a menu item. Inside value fields, **Enter** applies the value and "
               "**Esc** puts back the instrument's value ([`FieldBehavior`](#t-app-fieldbehavior)). See also the guide's "
               "[Keyboard shortcuts](USER-GUIDE.md#keyboard-shortcuts).", "",
               "| Shortcut | Action | Where | Item | Runs |", "| --- | --- | --- | --- | --- |"]
        for key, action, where, item, target in rows:
            out.append(f"| **{cell(key)}** | {cell(action)} | {cell(where)} | {self.link_item(item)} | {target} |")
        return "\n".join(out)

    # -- settings

    def part_settings(self) -> str:
        out = ['<a id="part-settings"></a>', "", "## Instrument settings", "",
               "Every view-model property that shows and changes one instrument setting (`#setting`). Each is a "
               "[parameter view model](#t-presentation-parameterviewmodel): it reads the value from the instrument, checks what you "
               "type, writes it, reads it back, records the change in the audit trail and adds an undo step. *(each)* means one per "
               "channel, output or prescaler.", ""]
        by_owner: dict[str, list[Member]] = defaultdict(list)
        for m in self.code.all_members():
            if m.parameter is not None and m.owner.project != "Tests":
                by_owner[m.owner.name].append(m)
        for owner, members in by_owner.items():
            t = self.code.by_name[owner]
            out += [f"### {owner}", "", f"[{owner}](#{t.anchor}) · {t.doc.text}", "",
                    "| Setting | Property | Kind | Limits | DG645 | Read with | Written with | On screen | Description |",
                    "| --- | --- | --- | --- | --- | --- | --- | --- | --- |"]
            for m in members:
                p = m.parameter
                limits = f"{limit(p.minimum, p.quantity)} to {limit(p.maximum, p.quantity)}" if (p.minimum or p.maximum) else ""
                reads = [x for x in p.read_calls if any(c.name == x for c in self.client.members)]
                writes = [x for x in p.write_calls if any(c.name == x for c in self.client.members)]
                link_c = lambda n: next((self.link_member(c, n) for c in self.client.members if c.name == n), code(n))  # noqa: E731
                mnem = self.dg645(m)
                users = self.ui_users.get(id(m), [])
                desc = p.hint or self.describe(m)
                out.append(
                    f"| **{cell(p.label)}** | {self.link_member(m, m.name)} | {cell(p.factory)}{(' · ' + p.quantity.lower()) if p.quantity else ''} "
                    f"| {cell(limits)} | {' '.join(f'[{x}](#cmd-{x.lstrip(chr(42)).lower()})' for x in mnem)} | {', '.join(link_c(x) for x in dict.fromkeys(reads))} "
                    f"| {', '.join(link_c(x) for x in dict.fromkeys(writes)) or 'read only'} | {', '.join(self.link_item(u) for u in users[:6])} | {cell(desc)} |")
            out.append("")
        return "\n".join(out)

    # -- actions

    def part_actions(self) -> str:
        out = ['<a id="part-actions"></a>', "", "## Actions", "",
               "Every command property behind a button, menu item or shortcut (`#command`): the method it runs, when it is "
               "unavailable (shown as the greyed-out item's tooltip), and where it appears on screen.", ""]
        by_owner: dict[str, list[Member]] = defaultdict(list)
        for m in self.code.all_members():
            if m.command is not None and m.owner.project != "Tests":
                by_owner[m.owner.name].append(m)
        for owner, members in by_owner.items():
            t = self.code.by_name[owner]
            out += [f"### {owner} actions", "", f"[{owner}](#{t.anchor})", "",
                    "| Command | Runs | Unavailable when | On screen | DG645 | Description |", "| --- | --- | --- | --- | --- | --- |"]
            for m in members:
                handlers = []
                mnem: list[str] = []
                for h in m.command.handler_calls:
                    target = m.owner.member(h)
                    if target is not None:
                        handlers.append(self.link_member(target, h))
                        mnem += [x for x in self.dg645(target) if x not in mnem]
                    elif h == "Execute":
                        handlers.append("another command (forwards to it)")
                    elif re.match(r"^[A-Z]\w*$", h):
                        handlers.append(code(h))
                users = self.ui_users.get(id(m), [])
                desc = self.describe(m) or self.command_text.get(id(m), "")
                if not desc and m.command.handler_calls:
                    desc = self.describe(m.owner.member(m.command.handler_calls[0]))
                out.append(f"| **{self.link_member(m, m.name)}** | {', '.join(handlers)} | {cell('; '.join(dict.fromkeys(m.command.reasons)))} "
                           f"| {', '.join(self.link_item(u) + ' ' + cell(self.ui_label(u)) for u in users[:6])} "
                           f"| {' '.join(f'[{x}](#cmd-{x.lstrip(chr(42)).lower()})' for x in mnem[:8])}{' …' if len(mnem) > 8 else ''} | {cell(desc)} |")
            out.append("")
        return "\n".join(out)

    # -- DG645 commands

    def part_dg645(self) -> str:
        out = ['<a id="part-dg645"></a>', "", "## DG645 commands", "",
               "Every remote command in the terminal's [command reference](#t-core-commandcatalog), from the DG645 manual. "
               "*Sent by* lists the client methods that send it; *Settings* the instrument settings that use it; *Simulated* "
               "whether the [simulated instrument](#t-core-dg645simulator) answers it. *Checked* means the syntax has been checked "
               "against a real DG645. The full manual text is in [DG645-Command-Reference.md](DG645-Command-Reference.md).", "",
               "| Command | Syntax | Group | What it does | Example | Sent by | Settings | Simulated | Checked |",
               "| --- | --- | --- | --- | --- | --- | --- | --- | --- |"]
        settings_by: dict[str, list[Member]] = defaultdict(list)
        for m in self.code.all_members():
            if m.parameter is not None and m.owner.project != "Tests":
                for x in self.dg645(m):
                    settings_by[x].append(m)
        simulated = set(mnemonics_in(self.simulator.members and [l for m in self.simulator.members for l in m.literals] or [], self.known)) if self.simulator else set()
        for c in self.code.catalog:
            x = c["mnemonic"]
            senders = [m for m in self.client.members if x in mnemonics_in(m.literals, self.known)]
            settings = settings_by.get(x, [])
            out.append(
                f'| <a id="cmd-{x.lstrip("*").lower()}"></a>**`{x}`** | {code(c["syntax"])} | {cell(c["category"])} | {cell(c["description"])} '
                f'| {code(c["example"])} | {", ".join(self.link_member(m, m.name) for m in senders[:8])} '
                f'| {", ".join(self.link_member(m, m.parameter.label) for m in settings[:8])} '
                f'| {"yes" if x in simulated else "no"} | {"yes" if c["cross_checked"] else "not yet"} |')
        return "\n".join(out)

    # -- code

    def part_code(self) -> str:
        out = ['<a id="part-code"></a>', "", "## Code reference", "",
               "Every type in the program, by project and namespace, with every member: constructors, properties, events, methods, "
               "fields and enum values. For each member: its declaration, tags, source line, documentation, and where known the "
               "on-screen items that use it, the DG645 commands it sends, what it calls and what calls it. Each type's heading links to "
               "its source file; `L405` after a member is its line in that file.", ""]
        for project in ("Core", "Presentation", "App"):
            types = [t for t in self.code.types if t.project == project and t.outer is None]
            out += [f'<a id="code-{project.lower()}"></a>', "", f"### {project} project", ""]
            namespaces: dict[str, list[TypeInfo]] = defaultdict(list)
            for t in types:
                namespaces[t.namespace].append(t)
            for ns in sorted(namespaces):
                out += [f"#### Namespace `{ns}`", "", "| Type | Kind | Summary |", "| --- | --- | --- |"]
                for t in sorted(namespaces[ns], key=lambda t: t.name):
                    out.append(f"| [{t.name}](#{t.anchor}) | {t.kind} | {cell(t.doc.text)} |")
                out.append("")
                for t in sorted(namespaces[ns], key=lambda t: t.name):
                    out.append(self.type_block(t))
        return "\n".join(out)

    def type_block(self, t: TypeInfo, depth: int = 0) -> str:
        heading = "#####" if depth == 0 else "######"
        lines = [f'<a id="{t.anchor}"></a>', "", f"{heading} {t.full_name} ({t.kind})", ""]
        lines.append(tags(*self.type_tags(t)) + " · " + ", ".join(src_link(p, l) for p, l in t.locations))
        lines.append("")
        if t.signature:
            lines += ["```csharp", t.signature + (f" : {', '.join(t.bases)}" if t.bases and ":" not in t.signature else ""), "```", ""]
        if t.doc.text:
            lines += [t.doc.text, ""]
        if t.doc.remarks:
            lines += [f"> {t.doc.remarks}", ""]
        for name, text in t.doc.params.items():
            lines.append(f"- Parameter `{name}`: {text}")
        if t.doc.params:
            lines.append("")
        known_bases = [b for b in t.bases if self.code.by_name.get(re.sub(r"<.*|\(.*", "", b).strip())]
        if known_bases:
            lines += ["Based on: " + ", ".join(self.link_type(re.sub(r"\(.*", "", b)) for b in known_bases), ""]
        derived = [x for x in self.code.types if any(re.sub(r"<.*|\(.*", "", b).strip() == t.name for b in x.bases)]
        if derived:
            lines += ["Used as a base by: " + ", ".join(f"[{x.full_name}](#{x.anchor})" for x in derived), ""]
        views = self.views_of.get(t.name, [])
        if views:
            lines += ["Shown by: " + ", ".join(f"[{PAGE_TITLES.get(v.path.stem, v.path.stem)}](#{v.anchor})" for v in views), ""]
        members = sorted(t.members, key=lambda m: (KIND_ORDER.index(m.kind) if m.kind in KIND_ORDER else 99, m.line))
        hidden = [m for m in members if m.kind == "field" and m.visibility == "private" and "const" not in m.modifiers and not m.doc.text]
        members = [m for m in members if m not in hidden]
        if members:
            lines.append(f"{len(members) + len(hidden)} members:")
            lines.append("")
        for m in members:
            lines.append(self.member_block(m))
        if hidden:
            for m in hidden:
                self.member_tags(m)
            lines.append("- Private fields: " + ", ".join(f'<a id="{m.anchor}"></a>`{m.name}` ({cell(m.type)}, L{m.line})' for m in hidden))
        if members or hidden:
            lines.append("")
        if t.nested:
            lines.append("Nested types: " + ", ".join(f"[{n.name}](#{n.anchor})" for n in t.nested))
            lines.append("")
            for n in t.nested:
                lines.append(self.type_block(n, depth + 1))
        return "\n".join(lines)

    def member_block(self, m: Member) -> str:
        name = m.name if m.kind != "constructor" else f"new {m.name}"
        where = f"L{m.line}" if m.file == m.owner.file else f"{m.file.name}:{m.line}"
        head = f'- <a id="{m.anchor}"></a>**{cell(name)}** · {tags(*self.member_tags(m))} · {where}  '
        lines = [head]
        signature = m.signature
        if m.kind == "enum value" and m.value:
            signature = f"{m.name} = {m.value}"
        elif m.value and m.kind == "field" and len(m.value) <= 120:
            signature = f"{signature} = {m.value}"
        lines.append(f"  {code(signature)}  ")
        doc = m.doc
        text = self.describe(m)
        if text:
            lines.append(f"  {text}  ")
        else:
            derived = self.derived(m)
            if derived:
                self.tag_counts["derived-description"] += 1
                lines.append(f"  *{derived}*  ")
        if doc.remarks:
            lines.append(f"  *{doc.remarks}*  ")
        if doc.params:
            lines.append("  Parameters: " + "; ".join(f"`{k}`: {v}" for k, v in doc.params.items()) + "  ")
        if doc.returns:
            lines.append(f"  Returns: {doc.returns}  ")
        if doc.exceptions:
            lines.append("  Throws: " + "; ".join(f"`{k}` {v}" for k, v in doc.exceptions) + "  ")
        if m.parameter is not None:
            p = m.parameter
            bits = [f"*{p.label}*", p.factory]
            if p.quantity:
                bits.append(p.quantity.lower())
            if p.minimum or p.maximum:
                bits.append(f"{limit(p.minimum, p.quantity)} to {limit(p.maximum, p.quantity)}")
            lines.append("  Instrument setting: " + ", ".join(bits) + (f". {p.hint}" if p.hint else "") + "  ")
        if m.command is not None:
            handlers = [self.link_member(x, x.name) for h in m.command.handler_calls if (x := m.owner.member(h)) is not None]
            text = f"  Action ({m.command.kind})" + (": runs " + ", ".join(handlers) if handlers else "")
            if m.command.reasons:
                text += ". Unavailable when: " + "; ".join(dict.fromkeys(m.command.reasons))
            lines.append(text + "  ")
        mnem = self.dg645(m)
        if mnem and m.owner is not self.simulator:
            lines.append("  DG645: " + " ".join(f"[{x}](#cmd-{x.lstrip('*').lower()})" for x in mnem[:12]) + ("…" if len(mnem) > 12 else "") + "  ")
        users = self.ui_users.get(id(m), [])
        if users:
            shown = users[:10]
            lines.append("  On screen: " + ", ".join(f"{self.link_item(u)} {cell(self.ui_label(u))}" for u in shown) + (f" and {len(users) - 10} more" if len(users) > 10 else "") + "  ")
        calls = [c for c in self.calls.get(id(m), []) if c.owner.project != "Tests"]
        if calls:
            lines.append("  Calls: " + ", ".join(self.link_member(c, c.name if c.owner is m.owner else None) for c in calls[:5]) + (f" and {len(calls) - 5} more" if len(calls) > 5 else "") + "  ")
        callers = [c for c in self.callers.get(id(m), []) if c.owner.project != "Tests"]
        if callers:
            lines.append("  Called by: " + ", ".join(self.link_member(c, c.name if c.owner is m.owner else None) for c in callers[:5]) + (f" and {len(callers) - 5} more" if len(callers) > 5 else "") + "  ")
        tests = [c for c in self.callers.get(id(m), []) if c.owner.project == "Tests" and c.is_test]
        if tests:
            lines.append(f"  Tested by: " + ", ".join(self.link_member(c, c.name) for c in tests[:3]) + (f" and {len(tests) - 3} more" if len(tests) > 3 else "") + "  ")
        lines[-1] = lines[-1].rstrip()
        return "\n".join(lines)

    # -- tests

    def part_tests(self) -> str:
        test_types = [t for t in self.code.types if t.project == "Tests" and t.outer is None]
        total = [m for t in test_types for m in t.members if m.is_test]
        out = ['<a id="part-tests"></a>', "", "## Tests", "",
               f"{len(total)} test methods ({sum(m.test_cases for m in total)} cases, counting each example of a theory) in "
               f"`tests/StanfordController.Tests`, run on Windows and Linux by every pull request. Each test's name says what it "
               "checks. Helper types used by the tests are listed with them.", ""]
        for t in sorted(test_types, key=lambda t: t.file.name):
            tests = [m for m in t.members if m.is_test]
            out += [f'<a id="{t.anchor}"></a>', "", f"### {t.name}", "",
                    tags(*self.type_tags(t)) + f" · {src_link(t.file, t.line)}" + (f" · {len(tests)} tests" if tests else ""), ""]
            if t.doc.text:
                out += [t.doc.text, ""]
            for m in sorted(t.members, key=lambda m: m.line):
                if m.is_test:
                    cases = f" ({m.test_cases} cases)" if "Theory" in m.attributes else ""
                    out.append(f'- <a id="{m.anchor}"></a>**{humanise(m.name)}**{cases} · {tags(*self.member_tags(m))} · {src_link(m.file, m.line)}')
                elif m.kind in ("method", "property") and m.visibility != "private" or (m.kind == "method" and not m.name.startswith("<")):
                    out.append(f'- <a id="{m.anchor}"></a>Helper `{m.name}` ({m.kind}) · {src_link(m.file, m.line)}' + (f": {m.doc.text}" if m.doc.text else ""))
            for n in t.nested:
                out.append(f'- <a id="{n.anchor}"></a>Helper type `{n.name}` ({n.kind}) · {src_link(n.file, n.line)}' + (f": {n.doc.text}" if n.doc.text else ""))
            out.append("")
        return "\n".join(out)

    # -- theme

    def part_resources(self) -> str:
        out = ['<a id="part-resources"></a>', "", "## Theme resources", "",
               "Colours, brushes, glyphs, control themes and styles shared by every window. Light and dark variants of a colour share "
               "a key.", ""]
        for f in self.ui.files:
            if not f.resources:
                continue
            out += [f'<a id="{f.anchor}"></a>', "", f"### {PAGE_TITLES.get(f.path.stem, f.path.stem)} (`{f.path.name}`)", "",
                    "| Key or selector | Kind | Source |", "| --- | --- | --- |"]
            for key, kind, line in f.resources:
                out.append(f"| {code(key)} | {kind} | {src_link(f.path, line)} |")
            out.append("")
        return "\n".join(out)

    def part_tags(self) -> str:
        out = ['<a id="tag-index"></a>', "", "## Tag index", "", "How many entries carry each tag. Search this file for a tag, such as `#setting`, to find them all.", "",
               "| Tag | Entries |", "| --- | --- |"]
        for tag, count in sorted(self.tag_counts.items(), key=lambda kv: (kv[0].startswith("dg645:"), kv[0])):
            out.append(f"| `#{tag}` | {count} |")
        return "\n".join(out)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--out", type=Path, default=OUT, help="where to write the reference (default docs/REFERENCE.md)")
    parser.add_argument("--link-base", default="", help="URL of the repository at a tag or commit, ending in /, for links "
                        "that work outside the repository (as in a release)")
    parser.add_argument("--version", default="", help="the release the reference is for")
    parser.add_argument("--commit", default="", help="the commit it was generated from")
    args = parser.parse_args()

    reference = Reference()
    text = reference.render()
    stale = sorted(set(descriptions.MEMBERS) | set(descriptions.ITEMS))
    stale = [k for k in stale if k not in reference.used_descriptions and not reference.member_exists(k)]
    if stale:
        print("descriptions.py has entries that match nothing (remove or update them): " + ", ".join(stale), file=sys.stderr)
    if args.link_base:
        base = args.link_base if args.link_base.endswith("/") else args.link_base + "/"
        text = re.sub(r"\]\(\.\./", f"]({base}", text)
        text = re.sub(r"\]\(((?:USER-GUIDE|DG645-Command-Reference)\.md)", rf"]({base}docs/\1", text)
    if args.version or args.commit:
        made = "Generated for " + (f"**Tempo {args.version}**" if args.version else "this build") + (f" from commit `{args.commit[:12]}`" if args.commit else "")
        first, rest = text.split("\n", 1)
        text = f"{first}\n\n{made}.\n{rest}"
    out = args.out if args.out.is_absolute() else Path.cwd() / args.out
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(text, encoding="utf-8")
    print(f"Wrote {out}: {len(text.splitlines())} lines, {len(text) // 1024} KB")


if __name__ == "__main__":
    main()

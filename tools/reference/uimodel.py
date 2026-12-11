"""The user-interface side of the reference: every window, view, menu, button, field and shortcut in the AXAML files.

Bindings are resolved against the C# model, so each element links to the view-model member behind it, and from
there to the DG645 commands that member sends.
"""

from __future__ import annotations

import re
from dataclasses import dataclass, field
from pathlib import Path

from lxml import etree

from csmodel import CodeModel, Member, TypeInfo

X = "{http://schemas.microsoft.com/winfx/2006/xaml}"

CONTROLS = {
    "Button": "Button",
    "RepeatButton": "Button",
    "ToggleButton": "Toggle button",
    "HyperlinkButton": "Link",
    "SplitButton": "Split button",
    "DropDownButton": "Drop-down button",
    "RadioButton": "Option button",
    "CheckBox": "Check box",
    "ToggleSwitch": "Switch",
    "TextBox": "Text box",
    "AutoCompleteBox": "Text box",
    "NumericUpDown": "Number box",
    "ComboBox": "Drop-down list",
    "ListBox": "List",
    "DataGrid": "Table",
    "TreeView": "Tree",
    "Slider": "Slider",
    "TabItem": "Tab",
    "Expander": "Expandable section",
    "MenuItem": "Menu item",
    "KeyBinding": "Shortcut",
    "ProgressBar": "Progress bar",
    "SelectableTextBlock": "Text",
    "DataGridTextColumn": "Table column",
    "DataGridTemplateColumn": "Table column",
    "DataGridCheckBoxColumn": "Table column",
    "GridSplitter": "Splitter",
}

KIND_TAGS = {
    "Button": "button", "Toggle button": "toggle", "Link": "link", "Split button": "button", "Drop-down button": "button",
    "Option button": "option", "Check box": "checkbox", "Switch": "toggle", "Text box": "textbox", "Number box": "textbox",
    "Drop-down list": "dropdown", "List": "list", "Table": "table", "Tree": "list", "Slider": "slider", "Tab": "tab",
    "Expandable section": "section", "Menu item": "menu", "Shortcut": "shortcut", "Progress bar": "display", "Text": "display",
    "Table column": "column", "Splitter": "layout", "Field": "field", "Display": "display", "Caption": "caption",
    "Indicator": "indicator", "Item list": "list", "Component": "component", "Section": "section", "Content": "field",
}


@dataclass
class BindingRef:
    attribute: str
    raw: str
    path: str
    negated: bool
    member: Member | None = None
    chain: list[Member] = field(default_factory=list)
    static: str = ""


@dataclass
class UiItem:
    id: str
    kind: str
    label: str
    description: list[str]
    file: Path
    line: int
    context: list[str]
    data_type: str
    bindings: list[BindingRef] = field(default_factory=list)
    shortcut: str = ""
    handler: Member | None = None
    handler_name: str = ""
    tooltip: str = ""
    parameter: Member | None = None
    command: Member | None = None
    anchor: str = ""


@dataclass
class UiSection:
    title: str
    help: str
    items: list[UiItem] = field(default_factory=list)


@dataclass
class UiFile:
    path: Path
    root: str
    cls: str
    data_type: str
    title: str
    sections: list[UiSection] = field(default_factory=list)
    resources: list[tuple[str, str, int]] = field(default_factory=list)
    anchor: str = ""
    code: TypeInfo | None = None
    prefix: str = ""
    named: dict[str, str] = field(default_factory=dict)  # x:Name -> element type

    @property
    def items(self) -> list[UiItem]:
        return [i for s in self.sections for i in s.items]


_BINDING_RE = re.compile(r"^\{(Binding|ReflectionBinding|CompiledBinding)\s*(.*)\}$", re.S)


def _local(tag) -> str:
    return tag.split("}")[-1] if isinstance(tag, str) else ""


def _clean_label(text: str) -> str:
    text = text.replace("__", "\0").replace("_", "").replace("\0", "_")
    return re.sub(r"\s+", " ", text).strip()


class UiModel:
    def __init__(self, root: Path, code: CodeModel):
        self.root = root
        self.code = code
        self.files: list[UiFile] = []
        self.templates: dict[str, Path] = {}

    def load(self, folder: str) -> "UiModel":
        paths = sorted((self.root / folder).rglob("*.axaml"))
        order = {"MainWindow.axaml": 0, "App.axaml": 1}
        paths.sort(key=lambda p: (order.get(p.name, 2), "Themes" in p.parts, str(p)))
        for path in paths:
            self._load(path.relative_to(self.root))
        return self

    # -- one file

    def _load(self, rel: Path) -> None:
        tree = etree.parse(str(self.root / rel))
        root = tree.getroot()
        ui = UiFile(rel, _local(root.tag), root.get(X + "Class", ""), _strip_prefix(root.get(X + "DataType", "")), root.get("Title", ""))
        ui.prefix = "UI." + rel.stem.replace(".axaml", "")
        ui.anchor = "ui-" + re.sub(r"[^a-z0-9]+", "-", rel.stem.lower()).strip("-")
        if ui.cls:
            ui.code = self.code.by_name.get(ui.cls.split(".")[-1])
        for el in root.iter():
            if isinstance(el.tag, str) and (el.get(X + "Name") or el.get("Name")):
                ui.named[el.get(X + "Name") or el.get("Name")] = _local(el.tag)
        if "Themes" in rel.parts or ui.root in ("Styles", "ResourceDictionary"):
            self._resources(ui, root)
            self.files.append(ui)
            return

        current = UiSection("", "")
        ui.sections.append(current)
        counter = [0]
        banner = [""]

        def section_for(title: str, help_text: str) -> UiSection:
            nonlocal current
            if current.title != title:
                current = UiSection(title, help_text)
                ui.sections.append(current)
            elif help_text and not current.help:
                current.help = help_text
            return current

        def walk(el, context: list[str], data_type: str, menu: list[str]) -> None:
            if el.tag is etree.Comment:
                text = (el.text or "").strip()
                m = re.match(r"^=+\s*(.*?)\s*=+$", text)
                if m:
                    banner[0] = m.group(1)
                    section_for(banner[0], "")
                return
            if not isinstance(el.tag, str):
                return
            name = _local(el.tag)
            if name.endswith((".Styles", ".Resources")):
                return
            if name in ("Style", "ControlTheme", "Styles", "ResourceDictionary"):
                return
            data_type = _strip_prefix(el.get(X + "DataType") or el.get("DataType") or "") or data_type
            if name == "DataTemplate" and el.get("DataType"):
                self.templates[_strip_prefix(el.get("DataType"))] = rel

            theme = el.get("Theme", "")
            new_context = context
            if name == "HeaderedContentControl" and "Section" in theme:
                title = _header_text(el.get("Header", ""))
                section_for(title, el.get("AutomationProperties.HelpText", ""))
                new_context = context + [title]
            elif name in ("TabItem", "Expander") and el.get("Header") and not el.get("Header").startswith("{"):
                new_context = context + [_clean_label(el.get("Header"))]

            item = self._item(el, name, theme, rel, data_type, new_context, menu, ui)
            if item is not None:
                counter[0] += 1
                item.id = f"{ui.prefix}.{counter[0]:03d}"
                item.anchor = re.sub(r"[^a-z0-9]+", "-", item.id.lower())
                if name == "TabItem":
                    section_for(item.label, "")
                current.items.append(item)
            child_menu = menu + [item.label] if name == "MenuItem" and item is not None else menu
            for child in el:
                walk(child, new_context, data_type, child_menu)

        walk(root, [], ui.data_type, [])
        ui.sections = [s for s in ui.sections if s.items]
        self.files.append(ui)

    def _resources(self, ui: UiFile, root) -> None:
        for el in root.iter():
            if not isinstance(el.tag, str):
                continue
            key = el.get(X + "Key")
            if key:
                ui.resources.append((key, _local(el.tag), el.sourceline))
            elif _local(el.tag) == "Style" and el.get("Selector"):
                ui.resources.append((el.get("Selector"), "Style", el.sourceline))

    # -- one element

    def _item(self, el, name: str, theme: str, rel: Path, data_type: str, context: list[str], menu: list[str], ui: UiFile) -> UiItem | None:
        attrs = dict(el.attrib)
        kind = CONTROLS.get(name)
        classes = attrs.get("Classes", "")
        if name == "HeaderedContentControl":
            if "FormRow" in theme or "DialogRow" in theme:
                kind = "Field"
            else:
                return None
        elif name == "ContentControl" and attrs.get("Content", "").startswith("{"):
            kind = "Content"
        elif name == "ItemsControl" and attrs.get("ItemsSource"):
            kind = "Item list"
        elif name in ("TextBlock", "Run") and attrs.get("Text", "").startswith("{Binding"):
            kind = "Display"
        elif name == "TextBlock" and any(c in classes.split() for c in ("caption", "title", "error", "hint")) and attrs.get("Text"):
            kind = "Caption"
        elif name == "Ellipse" and ("Classes." in " ".join(attrs) or "state" in classes):
            kind = "Indicator"
        elif ":" in el.tag and "{https://github.com/avaloniaui}" not in el.tag and name not in ("Run",) and not name.startswith(("Grid", "StackPanel")):
            ns = el.tag.split("}")[0]
            if "StanfordController" in ns:
                kind = "Component"
        if kind is None:
            return None
        label = self._label(el, name, attrs)
        if name == "MenuItem":
            label = " ▸ ".join(menu + [label]) if menu else label
        description: list[str] = []
        tooltip = attrs.get("ToolTip.Tip", "")
        for k, v in attrs.items():
            lk = k.split("}")[-1]
            if lk in ("ToolTip.Tip", "AutomationProperties.HelpText", "PlaceholderText", "Watermark") and v and not v.startswith("{"):
                description.append(v)
            elif lk == "DisabledToolTip.Reason" and v and not v.startswith("{"):
                description.append(f"Unavailable when: {v}")
        if name == "Caption" or kind == "Caption":
            description = []

        item = UiItem("", kind, label, description, rel, el.sourceline, list(context), data_type, tooltip=tooltip)
        item.shortcut = attrs.get("InputGesture", "") or attrs.get("Gesture", "") or attrs.get("HotKey", "")

        for k, v in attrs.items():
            lk = k.split("}")[-1]
            if lk in ("Click", "Tapped", "PointerPressed", "KeyDown", "Checked"):
                item.handler_name = v
                if ui.code is not None:
                    item.handler = ui.code.member(v)
            elif v.startswith("{") and lk not in ("Theme", "Classes", "Margin", "Padding", "Style") and not v.startswith(("{StaticResource", "{DynamicResource", "{x:Null")):
                ref = self._binding(lk, v, data_type, ui)
                if ref is not None:
                    item.bindings.append(ref)
                    if lk == "Command" and ref.member is not None:
                        item.command = ref.member
                    if lk in ("Content", "Text", "IsChecked", "SelectedItem") and ref.member is not None and ref.member.parameter is not None:
                        item.parameter = ref.member
        if kind == "Field" and item.parameter is None:
            for ref in item.bindings:
                if ref.attribute == "Content" and ref.member is not None:
                    item.parameter = ref.member
        if kind == "Field" and not item.description:
            # A row holding its own controls: describe it by what they say about themselves.
            for child in el.iter():
                if child is el or not isinstance(child.tag, str):
                    continue
                for key in ("ToolTip.Tip", "PlaceholderText", "AutomationProperties.HelpText"):
                    v = child.get(key, "")
                    if v and not v.startswith("{") and v not in item.description:
                        item.description.append(v)
                if len(item.description) >= 2:
                    break
        if kind == "Field" and item.parameter is None and not any(r.attribute == "Content" for r in item.bindings):
            # The row's own control is bound to the property it shows: link the row to it as well.
            for child in el.iter():
                if child is el or not isinstance(child.tag, str):
                    continue
                for key in ("Text", "IsChecked", "SelectedItem", "SelectedValue", "Value"):
                    v = child.get(key, "")
                    if v.startswith("{Binding"):
                        ref = self._binding(key, v, data_type, ui)
                        if ref is not None and ref.member is not None:
                            item.bindings.append(ref)
                            break
                if any(r.attribute in ("Text", "IsChecked", "SelectedItem", "SelectedValue", "Value") for r in item.bindings):
                    break
        return item

    def _label(self, el, name: str, attrs: dict) -> str:
        if name == "Ellipse":
            states = [k.split(".", 1)[1] for k in attrs if k.startswith("Classes.")]
            return "Status light" + (f" ({', '.join(states)})" if states else "")
        for key in ("Header", "Content", "Text", "AutomationProperties.Name"):
            v = attrs.get(key, "")
            if v and not v.startswith("{"):
                return _clean_label(v)
        if name == "KeyBinding":
            return attrs.get("Gesture", "")
        formatted = re.match(r"^\{Binding\s+StringFormat='([^']*)'\}$", attrs.get("Text", ""))
        if formatted:
            return formatted.group(1).replace("{0}", "…")
        element_name = el.get(X + "Name") or el.get("Name")
        if element_name and not any(attrs.get(k, "").startswith("{") for k in ("Content", "Text")):
            return _clean_label(re.sub(r"(?<=[a-z])(?=[A-Z])", " ", element_name)).capitalize()
        for child in el.iter():
            if child is el or not isinstance(child.tag, str):
                continue
            t = child.get("Text", "")
            if t and not t.startswith("{"):
                return _clean_label(t)
        for key in ("Header", "Content", "Text", "AutomationProperties.Name", "Command", "ItemsSource", "IsChecked", "SelectedItem"):
            v = attrs.get(key, "")
            if v.startswith("{"):
                m = re.search(r"Binding\s+([^,}]+)", v)
                fallback = re.search(r"FallbackValue='([^']*)'|FallbackValue=([^,}]+)", v)
                if fallback and (fallback.group(1) or fallback.group(2) or "").strip() not in ("", "False", "True", "{x:Null"):
                    return _clean_label((fallback.group(1) or fallback.group(2)).strip())
                if m:
                    return "{" + m.group(1).strip().lstrip("!") + "}"
        for child in el.iter():
            if child is el or not isinstance(child.tag, str):
                continue
            t = child.get("Text", "")
            if t.startswith("{"):
                m = re.search(r"Binding\s+([^,}]+)", t)
                if m:
                    return "{" + m.group(1).strip() + "}"
        return _local(el.tag)

    # -- bindings

    def _binding(self, attribute: str, value: str, data_type: str, ui: UiFile) -> BindingRef | None:
        value = value.strip()
        static = re.match(r"^\{x:Static\s+(?:\w+:)?([\w.]+)\}$", value)
        if static:
            parts = static.group(1).split(".")
            t = self.code.by_name.get(parts[0])
            ref = BindingRef(attribute, value, static.group(1), False, static=static.group(1))
            if t is not None and len(parts) > 1:
                ref.member = t.member(parts[1])
            return ref
        m = _BINDING_RE.match(value)
        if not m:
            return None
        body = m.group(2).strip()
        path = re.split(r",(?![^{]*\})", body)[0].strip() if body else ""
        if path.startswith("Path="):
            path = path[5:]
        if "=" in path and not path.startswith("$"):
            path = ""
        negated = path.startswith("!")
        path = path.lstrip("!").strip()
        ref = BindingRef(attribute, value, path, negated)
        start = data_type
        segments = [s for s in re.split(r"\??\.", path) if s]
        if segments and segments[0].startswith("$parent["):
            target = re.match(r"\$parent\[(\w+)", segments[0]).group(1)
            start = "MainViewModel" if target == "Window" and ui.root != "Window" else ui.data_type
            segments = segments[1:]
            if segments and segments[0] == "DataContext":
                segments = segments[1:]
        elif segments and segments[0].startswith("#"):
            start = ui.named.get(segments[0][1:], "")
            segments = segments[1:]
        t = self.code.by_name.get(start)
        for seg in segments:
            seg = seg.split("[")[0]
            if t is None:
                break
            member = self._find(t, seg)
            if member is None:
                break
            ref.chain.append(member)
            t = self._type_of(member)
        if ref.chain:
            ref.member = ref.chain[-1]  # the last member that could be followed (Errors in Status.Errors.Count)
        return ref

    def _find(self, t: TypeInfo, name: str) -> Member | None:
        seen = set()
        while t is not None and t.full_name not in seen:
            seen.add(t.full_name)
            m = t.member(name)
            if m is not None:
                return m
            base = None
            for b in t.bases:
                bt = self.code.by_name.get(re.sub(r"<.*", "", b).split("(")[0].strip())
                if bt is not None and bt.kind != "interface":
                    base = bt
                    break
            t = base
        return None

    def _type_of(self, member: Member) -> TypeInfo | None:
        name = re.sub(r"[?]$", "", member.type.strip())
        generic = re.match(r"^(\w+)<(.+)>$", name)
        if generic and generic.group(1) in ("IReadOnlyList", "ObservableCollection", "List", "IEnumerable"):
            return None
        name = re.sub(r"<.*", "", name)
        return self.code.by_name.get(name)


def _header_text(header: str) -> str:
    """A section header; one bound to data, such as {Binding Instrument.Name}, is repeated per item: "(each instrument)"."""
    m = re.match(r"^\{Binding\s+([\w.]+)", header)
    if m:
        return f"(each {re.sub(r'(?<=[a-z])(?=[A-Z])', ' ', m.group(1).split('.')[0]).lower()})"
    return header


def _strip_prefix(value: str) -> str:
    value = value.strip()
    if value.startswith("{x:Type"):
        value = value[7:-1].strip()
    return value.split(":")[-1].split(".")[-1] if value else ""


def _inside_template_of_parameter(el) -> bool:
    parent = el.getparent()
    while parent is not None:
        if _local(parent.tag) == "DataTemplate":
            dt = parent.get("DataType", "")
            return "ParameterViewModel" in dt
        parent = parent.getparent()
    return False

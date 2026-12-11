"""The C# side of the reference: every type and member in the solution, read with tree-sitter.

For each member it keeps the signature, XML documentation, source line, modifiers, and what it can work out about
behaviour: the DG645 commands it sends, the methods it calls, and for view-model properties built from parameters or
commands, the label, hint, limits and handler.
"""

from __future__ import annotations

import html
import re
from dataclasses import dataclass, field
from pathlib import Path

import tree_sitter as ts
import tree_sitter_c_sharp as tscs

PARSER = ts.Parser(ts.Language(tscs.language()))

TYPE_NODES = {
    "class_declaration": "class",
    "record_declaration": "record",
    "record_struct_declaration": "record struct",
    "struct_declaration": "struct",
    "interface_declaration": "interface",
    "enum_declaration": "enum",
    "delegate_declaration": "delegate",
}

MEMBER_NODES = {
    "method_declaration": "method",
    "constructor_declaration": "constructor",
    "property_declaration": "property",
    "field_declaration": "field",
    "event_field_declaration": "event",
    "event_declaration": "event",
    "indexer_declaration": "indexer",
    "operator_declaration": "operator",
    "conversion_operator_declaration": "operator",
    "destructor_declaration": "destructor",
    "enum_member_declaration": "enum value",
}

PARAMETER_FACTORIES = {
    "Number": "number",
    "Integer": "whole number",
    "IpAddress": "IP address",
    "Text": "text",
}
PARAMETER_TYPES = {
    "ChoiceParameterViewModel": "choice",
    "ToggleParameterViewModel": "on/off",
    "EditableParameterViewModel": "text",
}
COMMAND_TYPES = {"RelayCommand", "AsyncRelayCommand"}


@dataclass
class Doc:
    summary: str = ""
    remarks: str = ""
    returns: str = ""
    value: str = ""
    params: dict[str, str] = field(default_factory=dict)
    type_params: dict[str, str] = field(default_factory=dict)
    exceptions: list[tuple[str, str]] = field(default_factory=list)
    note: str = ""  # a plain // comment, when there is no XML documentation

    @property
    def text(self) -> str:
        return self.summary or self.value or self.note


@dataclass
class ParameterInfo:
    factory: str  # number, choice, on/off ...
    label: str
    quantity: str = ""
    hint: str = ""
    minimum: str = ""
    maximum: str = ""
    read_calls: list[str] = field(default_factory=list)
    write_calls: list[str] = field(default_factory=list)


@dataclass
class CommandInfo:
    kind: str  # RelayCommand / AsyncRelayCommand
    handler_calls: list[str] = field(default_factory=list)
    reasons: list[str] = field(default_factory=list)


@dataclass
class Member:
    kind: str
    name: str
    signature: str
    type: str
    modifiers: list[str]
    attributes: list[str]
    doc: Doc
    file: Path
    line: int
    owner: "TypeInfo"
    body: str = ""
    calls: list[str] = field(default_factory=list)
    literals: list[str] = field(default_factory=list)
    value: str = ""
    accessors: str = ""
    parameter: ParameterInfo | None = None
    command: CommandInfo | None = None
    anchor: str = ""
    test_cases: int = 0

    @property
    def visibility(self) -> str:
        for word in ("public", "internal", "protected", "private"):
            if word in self.modifiers:
                if word == "protected" and "internal" in self.modifiers:
                    return "protected internal"
                if word == "private" and "protected" in self.modifiers:
                    return "private protected"
                return word
        if self.owner.kind == "interface" or self.kind == "enum value":
            return "public"
        return "private"

    @property
    def is_test(self) -> bool:
        return any(a in ("Fact", "Theory") for a in self.attributes)


@dataclass
class TypeInfo:
    kind: str
    name: str
    full_name: str
    namespace: str
    modifiers: list[str]
    attributes: list[str]
    type_params: str
    primary_params: str
    bases: list[str]
    doc: Doc
    locations: list[tuple[Path, int]]
    project: str
    members: list[Member] = field(default_factory=list)
    nested: list["TypeInfo"] = field(default_factory=list)
    outer: "TypeInfo | None" = None
    anchor: str = ""
    signature: str = ""

    @property
    def file(self) -> Path:
        return self.locations[0][0]

    @property
    def line(self) -> int:
        return self.locations[0][1]

    @property
    def visibility(self) -> str:
        for word in ("public", "internal", "protected", "private"):
            if word in self.modifiers:
                return word
        return "private" if self.outer else "internal"

    def member(self, name: str) -> Member | None:
        for m in self.members:
            if m.name == name:
                return m
        return None


# ---------------------------------------------------------------------------------------------------- XML docs

_TAG_RE = re.compile(r"<(\w+)([^>]*)/>|<(\w+)([^>]*)>(.*?)</\3>", re.S)


def _inline(text: str) -> str:
    """XML doc markup to Markdown."""

    def attr(attrs: str, name: str) -> str:
        m = re.search(name + r'\s*=\s*"([^"]*)"', attrs)
        return m.group(1) if m else ""

    def repl(m: re.Match) -> str:
        if m.group(1):  # self-closing
            tag, attrs = m.group(1), m.group(2)
            target = attr(attrs, "cref") or attr(attrs, "langword") or attr(attrs, "name") or attr(attrs, "href")
            target = re.sub(r"^[TMPFE]:", "", target)
            return f"`{target}`" if target else ""
        tag, attrs, inner = m.group(3), m.group(4), m.group(5)
        inner = _inline(inner)
        if tag == "c":
            return f"`{inner}`"
        if tag in ("para", "br"):
            return " " + inner + " "
        if tag in ("see", "seealso"):
            return inner
        if tag == "item":
            return " • " + inner
        if tag in ("description", "term", "list", "listheader"):
            return inner + " "
        if tag == "code":
            return f"`{inner.strip()}`"
        return inner

    previous = None
    while previous != text:
        previous = text
        text = _TAG_RE.sub(repl, text)
    text = html.unescape(text)
    return re.sub(r"\s+", " ", text).strip()


def parse_doc(raw: str) -> Doc:
    doc = Doc()
    if not raw.strip():
        return doc
    if "<" not in raw:
        doc.summary = _inline(raw)
        return doc
    for tag, attrs, inner in re.findall(r"<(summary|remarks|returns|value|param|typeparam|exception)([^>]*)>(.*?)</\1>", raw, re.S):
        text = _inline(inner)
        name = re.search(r'(?:name|cref)\s*=\s*"([^"]*)"', attrs)
        name = re.sub(r"^[TMPFE]:", "", name.group(1)) if name else ""
        if tag == "summary":
            doc.summary = text
        elif tag == "remarks":
            doc.remarks = text
        elif tag == "returns":
            doc.returns = text
        elif tag == "value":
            doc.value = text
        elif tag == "param":
            doc.params[name] = text
        elif tag == "typeparam":
            doc.type_params[name] = text
        elif tag == "exception":
            doc.exceptions.append((name, text))
    if "<inheritdoc" in raw and not doc.summary:
        doc.summary = "(Documentation inherited from the base type or interface.)"
    return doc


def _doc_before(node: ts.Node, src: bytes) -> Doc:
    """The /// comments directly above a declaration, or failing that the // comments."""
    xml: list[str] = []
    plain: list[str] = []
    sibling = node.prev_sibling
    expected_row = node.start_point[0]
    while sibling is not None and sibling.type == "comment" and sibling.end_point[0] >= expected_row - 1:
        text = src[sibling.start_byte:sibling.end_byte].decode("utf-8")
        if text.startswith("///"):
            xml.insert(0, text[3:].strip())
        elif text.startswith("//"):
            plain.insert(0, text[2:].strip())
        elif text.startswith("/*"):
            plain.insert(0, text[2:-2].strip(" *\n"))
        expected_row = sibling.start_point[0]
        sibling = sibling.prev_sibling
    doc = parse_doc("\n".join(xml))
    if not doc.text and plain:
        doc.note = re.sub(r"\s+", " ", " ".join(plain)).strip()
    return doc


# ---------------------------------------------------------------------------------------------------- helpers


def _text(node: ts.Node | None, src: bytes) -> str:
    return "" if node is None else src[node.start_byte:node.end_byte].decode("utf-8")


def _squash(text: str) -> str:
    return re.sub(r"\s+", " ", text).strip()


def _modifiers(node: ts.Node, src: bytes) -> list[str]:
    return [_text(c, src) for c in node.children if c.type == "modifier"]


def _attributes(node: ts.Node, src: bytes) -> list[str]:
    names: list[str] = []
    for c in node.children:
        if c.type == "attribute_list":
            for a in c.children:
                if a.type == "attribute":
                    names.append(_text(a.child_by_field_name("name"), src))
    return names


def _attribute_args(node: ts.Node, src: bytes, name: str) -> int:
    count = 0
    for c in node.children:
        if c.type == "attribute_list":
            for a in c.children:
                if a.type == "attribute" and _text(a.child_by_field_name("name"), src) == name:
                    count += 1
    return count


def _header(node: ts.Node, src: bytes, stop_types: tuple[str, ...]) -> str:
    """The declaration without attributes, comments or body."""
    start = None
    end = node.end_byte
    for c in node.children:
        if c.type in ("attribute_list", "comment"):
            continue
        if c.type in stop_types:
            end = c.start_byte
            break
        if start is None:
            start = c.start_byte
    if start is None:
        return ""
    return _squash(src[start:end].decode("utf-8")).rstrip(";").strip()


def _string_values(node: ts.Node, src: bytes) -> list[str]:
    """The text of every string literal under a node; interpolations become {…}."""
    values: list[str] = []

    def walk(n: ts.Node) -> None:
        if n.type in ("string_literal", "verbatim_string_literal", "raw_string_literal"):
            values.append(_literal_text(n, src))
            return
        if n.type == "interpolated_string_expression":
            parts = []
            for c in n.children:
                if c.type in ("string_content", "interpolated_string_text", "escape_sequence"):
                    parts.append(_text(c, src))
                elif c.type == "interpolation":
                    parts.append("{" + _text(c, src)[1:-1].split(":")[0].strip() + "}")
            values.append("".join(parts))
            return
        for c in n.children:
            walk(c)

    walk(node)
    return values


def _literal_text(n: ts.Node, src: bytes) -> str:
    raw = _text(n, src)
    if raw.startswith('@"'):
        return raw[2:-1].replace('""', '"')
    if raw.startswith('"""'):
        return raw.strip('"').strip()
    body = raw[1:-1]
    return bytes(body, "utf-8").decode("unicode_escape", errors="ignore") if "\\u" in body else body.replace('\\"', '"').replace("\\\\", "\\")


def _calls(node: ts.Node, src: bytes) -> list[str]:
    names: list[str] = []

    def walk(n: ts.Node) -> None:
        if n.type == "invocation_expression":
            fn = n.child_by_field_name("function")
            name = _callee_name(fn, src)
            if name:
                names.append(name)
        elif n.type in ("identifier",) and n.parent is not None and n.parent.type == "argument":
            # A method group passed as an argument, e.g. new AsyncRelayCommand(ExportAsync).
            names.append(_text(n, src))
        for c in n.children:
            walk(c)

    walk(node)
    return names


def _callee_name(fn: ts.Node | None, src: bytes) -> str:
    if fn is None:
        return ""
    if fn.type == "identifier":
        return _text(fn, src)
    if fn.type == "member_access_expression":
        return _text(fn.child_by_field_name("name"), src).split("<")[0]
    if fn.type == "generic_name":
        return _text(fn, src).split("<")[0]
    if fn.type == "conditional_access_expression":
        for c in reversed(fn.children):
            if c.type == "member_binding_expression":
                return _text(c.child_by_field_name("name"), src)
    return ""


def _arguments(node: ts.Node) -> list[ts.Node]:
    for c in node.children:
        if c.type == "argument_list":
            return [a for a in c.children if a.type == "argument"]
    return []


def _arg_name(arg: ts.Node, src: bytes) -> str:
    for c in arg.children:
        if c.type == "name_colon" or c.type == "name_colon_expression":
            return _text(c, src).rstrip(":").strip()
    first = arg.child_by_field_name("name")
    return _text(first, src) if first is not None else ""


def _arg_value(arg: ts.Node) -> ts.Node:
    return arg.children[-1]


# ---------------------------------------------------------------------------------------------------- model


class CodeModel:
    def __init__(self, root: Path):
        self.root = root
        self.types: list[TypeInfo] = []  # top-level and nested, in source order
        self.by_name: dict[str, TypeInfo] = {}
        self.catalog: list[dict] = []
        self._sources: dict[Path, bytes] = {}

    # -- loading

    def load(self, folders: list[str]) -> "CodeModel":
        for folder in folders:
            for path in sorted((self.root / folder).rglob("*.cs")):
                rel = path.relative_to(self.root)
                if {"obj", "bin"} & set(rel.parts):
                    continue
                self._load_file(rel)
        self._finish()
        return self

    def _project(self, rel: Path) -> str:
        if rel.parts[0] == "tests":
            return "Tests"
        return rel.parts[1].replace("StanfordController.", "")

    def _load_file(self, rel: Path) -> None:
        src = (self.root / rel).read_bytes()
        self._sources[rel] = src
        tree = PARSER.parse(src)
        namespace = ""
        for node in tree.root_node.children:
            if node.type == "file_scoped_namespace_declaration":
                namespace = _text(node.child_by_field_name("name"), src)
            elif node.type == "namespace_declaration":
                ns = _text(node.child_by_field_name("name"), src)
                body = node.child_by_field_name("body")
                for c in body.children if body else []:
                    if c.type in TYPE_NODES:
                        self._load_type(c, src, rel, ns, None)
        for node in tree.root_node.children:
            if node.type in TYPE_NODES:
                self._load_type(node, src, rel, namespace, None)

    def _load_type(self, node: ts.Node, src: bytes, rel: Path, namespace: str, outer: TypeInfo | None) -> TypeInfo:
        kind = TYPE_NODES[node.type]
        name = _text(node.child_by_field_name("name"), src)
        full = f"{outer.full_name}.{name}" if outer else name
        modifiers = _modifiers(node, src)
        type_params = ""
        primary = ""
        bases: list[str] = []
        for c in node.children:
            if c.type == "type_parameter_list":
                type_params = _squash(_text(c, src))
            elif c.type == "parameter_list" and kind != "delegate":
                primary = _squash(_text(c, src))
            elif c.type == "base_list":
                bases = [_squash(_text(b, src)) for b in c.children if b.type not in (":", ",")]
        existing = self.by_name.get(full) if "partial" in modifiers else None
        doc = _doc_before(node, src)
        if existing is not None:
            existing.locations.append((rel, node.start_point[0] + 1))
            existing.bases += [b for b in bases if b not in existing.bases]
            if not existing.doc.text and doc.text:
                existing.doc = doc
            info = existing
        else:
            info = TypeInfo(kind, name, full, namespace, modifiers, _attributes(node, src), type_params, primary, bases, doc,
                            [(rel, node.start_point[0] + 1)], self._project(rel), outer=outer)
            info.signature = _header(node, src, ("declaration_list", "enum_member_declaration_list", "base_list",
                                                 "type_parameter_constraints_clause", "{"))
            self.types.append(info)
            self.by_name.setdefault(full, info)
            if outer:
                outer.nested.append(info)

        if kind == "delegate":
            info.signature = _header(node, src, ())
            return info

        body = node.child_by_field_name("body")
        if body is None:
            for c in node.children:
                if c.type in ("declaration_list", "enum_member_declaration_list"):
                    body = c
        if kind in ("record", "record struct") and primary:
            self._record_parameters(info, node, src, rel, primary)
        if body is None:
            return info
        for c in body.children:
            if c.type in TYPE_NODES:
                self._load_type(c, src, rel, namespace, info)
            elif c.type in MEMBER_NODES:
                self._load_member(c, src, rel, info)
        return info

    def _record_parameters(self, info: TypeInfo, node: ts.Node, src: bytes, rel: Path, primary: str) -> None:
        for c in node.children:
            if c.type == "parameter_list":
                for p in c.children:
                    if p.type == "parameter":
                        pname = _text(p.child_by_field_name("name"), src)
                        ptype = _squash(_text(p.child_by_field_name("type"), src))
                        info.members.append(Member("property", pname, f"{ptype} {pname} {{ get; init; }}", ptype, ["public"], [],
                                                   Doc(summary=info.doc.params.get(pname, "")), rel, p.start_point[0] + 1, info))

    def _load_member(self, node: ts.Node, src: bytes, rel: Path, owner: TypeInfo) -> None:
        kind = MEMBER_NODES[node.type]
        doc = _doc_before(node, src)
        modifiers = _modifiers(node, src)
        attributes = _attributes(node, src)
        line = node.start_point[0] + 1

        def add(name: str, signature: str, mtype: str, value: str = "", body_node: ts.Node | None = None, accessors: str = "") -> Member:
            m = Member(kind, name, signature, mtype, modifiers, attributes, doc, rel, line, owner, value=value, accessors=accessors)
            scope = body_node if body_node is not None else node
            m.body = _text(scope, src)
            m.calls = _calls(scope, src)
            m.literals = _string_values(scope, src)
            if m.is_test:
                m.test_cases = max(1, _attribute_args(node, src, "InlineData"))
            owner.members.append(m)
            return m

        if kind in ("field", "event") and node.type != "event_declaration":
            decl = next((c for c in node.children if c.type == "variable_declaration"), None)
            if decl is None:
                return
            ftype = _squash(_text(decl.child_by_field_name("type"), src))
            for v in decl.children:
                if v.type != "variable_declarator":
                    continue
                vname = _text(v.child_by_field_name("name") or v.children[0], src)
                init = None
                for vc in v.children:
                    if vc.type == "equals_value_clause":
                        init = vc.children[-1]
                    elif vc.type not in ("identifier", "=", "bracketed_argument_list") and init is None and vc.prev_sibling is not None and vc.prev_sibling.type == "=":
                        init = vc
                value = _squash(_text(init, src)) if init is not None and ("const" in modifiers or "static" in modifiers) else ""
                sig = " ".join(modifiers + (["event"] if kind == "event" else []) + [ftype, vname])
                m = add(vname, sig, ftype, value)
                if init is not None:
                    self._describe_initializer(m, init, src)
            return

        if kind == "enum value":
            name = _text(node.child_by_field_name("name"), src)
            value_node = node.child_by_field_name("value")
            add(name, _squash(_text(node, src)), owner.name, _squash(_text(value_node, src)) if value_node else "")
            return

        if kind == "property":
            name = _text(node.child_by_field_name("name"), src)
            ptype = _squash(_text(node.child_by_field_name("type"), src))
            accessors_node = node.child_by_field_name("accessors")
            accessors = ""
            if accessors_node is not None:
                accessors = " ".join(_squash(re.sub(r"\{.*\}|=>.*?;", ";", _text(a, src), flags=re.S)).rstrip(";").strip() + ";"
                                     for a in accessors_node.children if a.type == "accessor_declaration")
            elif node.child_by_field_name("value") is not None and node.child_by_field_name("value").type == "arrow_expression_clause":
                accessors = "get;"
            sig = " ".join(modifiers + [ptype, name]) + (f" {{ {accessors} }}" if accessors else "")
            m = add(name, sig, ptype, accessors=accessors)
            value = node.child_by_field_name("value")
            if value is not None and value.type != "arrow_expression_clause":
                self._describe_initializer(m, value, src)
            return

        if kind == "event":
            name = _text(node.child_by_field_name("name"), src)
            etype = _squash(_text(node.child_by_field_name("type"), src))
            add(name, " ".join(modifiers + ["event", etype, name]), etype)
            return

        if kind == "indexer":
            add("this[]", _header(node, src, ("accessor_list", "arrow_expression_clause")), _squash(_text(node.child_by_field_name("type"), src)))
            return

        if kind == "operator":
            op = _text(node.child_by_field_name("operator"), src) or _squash(_text(node.child_by_field_name("type"), src))
            add(f"operator {op}", _header(node, src, ("block", "arrow_expression_clause")), _squash(_text(node.child_by_field_name("type"), src)))
            return

        name = _text(node.child_by_field_name("name"), src)
        if kind == "constructor":
            name = owner.name
        mtype = _squash(_text(node.child_by_field_name("returns") or node.child_by_field_name("type"), src))
        add(name, _header(node, src, ("block", "arrow_expression_clause", "constructor_initializer")), mtype)

    # -- what view-model properties are built from

    def _describe_initializer(self, member: Member, value: ts.Node, src: bytes) -> None:
        info = self._parameter_from(value, src)
        if info:
            member.parameter = info
            return
        command = self._command_from(value, src)
        if command:
            member.command = command

    def _parameter_from(self, value: ts.Node, src: bytes) -> ParameterInfo | None:
        factory = ""
        if value.type == "invocation_expression":
            fn = value.child_by_field_name("function")
            text = _text(fn, src)
            if text.startswith("Param."):
                factory = PARAMETER_FACTORIES.get(_callee_name(fn, src), "")
        elif value.type in ("object_creation_expression", "implicit_object_creation_expression"):
            tname = _text(value.child_by_field_name("type"), src).split("<")[0]
            factory = PARAMETER_TYPES.get(tname, "")
        if not factory:
            return None
        args = _arguments(value)
        positional = [a for a in args if not _arg_name(a, src)]
        named = {_arg_name(a, src): a for a in args if _arg_name(a, src)}
        label_values = _string_values(_arg_value(positional[1]), src) if len(positional) > 1 else []
        info = ParameterInfo(factory, label_values[0] if label_values else _squash(_text(_arg_value(positional[1]), src)) if len(positional) > 1 else "")
        lambdas = [a for a in positional if _arg_value(a).type in ("lambda_expression", "anonymous_method_expression")]
        for i, a in enumerate(positional):
            v = _arg_value(a)
            t = _text(v, src)
            if t.startswith("Quantity."):
                info.quantity = t.split(".", 1)[1]
        if lambdas:
            info.read_calls = _calls(_arg_value(lambdas[0]), src)
        if len(lambdas) > 1:
            info.write_calls = _calls(_arg_value(lambdas[1]), src)
        for c in value.children:
            if c.type == "initializer_expression":
                for e in c.children:
                    if e.type == "assignment_expression" and _text(e.child_by_field_name("left"), src) == "Hint":
                        info.hint = " ".join(_string_values(e.child_by_field_name("right"), src))
        for key, a in named.items():
            v = _arg_value(a)
            if key == "hint":
                info.hint = " ".join(_string_values(v, src))
            elif key == "min":
                info.minimum = _squash(_text(v, src))
            elif key == "max":
                info.maximum = _squash(_text(v, src))
        return info

    def _command_from(self, value: ts.Node, src: bytes) -> CommandInfo | None:
        if value.type not in ("object_creation_expression", "implicit_object_creation_expression"):
            return None
        tname = _text(value.child_by_field_name("type"), src).split("<")[0]
        if tname not in COMMAND_TYPES:
            return None
        args = _arguments(value)
        info = CommandInfo(tname)
        if args:
            first = _arg_value(args[0])
            info.handler_calls = [_text(first, src)] if first.type == "identifier" else _calls(first, src)
        for a in args[1:]:
            if _arg_name(a, src) in ("unavailableReason", "") and _arg_value(a).type in ("lambda_expression",):
                strings = [s for s in _string_values(_arg_value(a), src) if len(s) > 12]
                if _arg_name(a, src) == "unavailableReason" or (strings and a is args[-1]):
                    info.reasons += strings
        return info

    # -- assignments in constructors (Rate = Param.Number(...), SaveCommand = new AsyncRelayCommand(...))

    def _scan_assignments(self) -> None:
        for t in self.types:
            for loc_file, _ in t.locations:
                src = self._sources[loc_file]
                tree = PARSER.parse(src)
                for node in self._find_type_nodes(tree.root_node, t.name):
                    self._walk_assignments(node, src, t)

    def _find_type_nodes(self, root: ts.Node, name: str) -> list[ts.Node]:
        found: list[ts.Node] = []

        def walk(n: ts.Node) -> None:
            if n.type in TYPE_NODES and n.child_by_field_name("name") is not None and n.child_by_field_name("name").text.decode() == name:
                found.append(n)
                return
            for c in n.children:
                walk(c)

        walk(root)
        return found

    def _walk_assignments(self, type_node: ts.Node, src: bytes, owner: TypeInfo) -> None:
        def walk(n: ts.Node) -> None:
            if n.type in TYPE_NODES and n is not type_node:
                return
            if n.type == "assignment_expression":
                left = n.child_by_field_name("left")
                right = n.child_by_field_name("right")
                name = _text(left, src).replace("this.", "")
                target = owner.member(name)
                if target is not None and right is not None and target.parameter is None and target.command is None:
                    self._describe_initializer(target, right, src)
                    if target.parameter is None and right.type == "invocation_expression":
                        self._helper_parameter(target, right, src, owner)
            for c in n.children:
                walk(c)

        walk(type_node)

    def _helper_parameter(self, target: Member, call: ts.Node, src: bytes, owner: TypeInfo) -> None:
        """Rs232Enabled = Toggle(InterfaceSetting.Rs232Enable): a setting made by a helper method of the same class."""
        helper = owner.member(_callee_name(call.child_by_field_name("function"), src))
        if helper is None or helper.kind != "method" or "ParameterViewModel" not in helper.type:
            return
        kind = next((v for k, v in PARAMETER_TYPES.items() if k in helper.type), "text")
        if kind == "text" and "<string>" in helper.type and "Ip" in helper.name:
            kind = "IP address"
        args = _arguments(call)
        label = _squash(_text(_arg_value(args[0]), src)) if args else target.name
        info = ParameterInfo(kind, f"Dg645Names.Describe({label})" if re.fullmatch(r"\w+\.\w+", label) else label)
        info.read_calls = helper.calls
        info.write_calls = helper.calls
        for a in args[1:]:
            if _arg_name(a, src) in ("hint",):
                info.hint = " ".join(_string_values(_arg_value(a), src))
        target.parameter = info

    # -- after loading

    def _finish(self) -> None:
        self._scan_assignments()
        self._load_catalog()
        used: dict[str, int] = {}
        for t in self.types:
            base = "t-" + re.sub(r"[^a-z0-9]+", "-", f"{t.project}-{t.full_name}".lower()).strip("-")
            t.anchor = _unique(base, used)
            short = re.sub(r"[^a-z0-9]+", "-", t.full_name.lower()).strip("-")
            for m in t.members:
                m.anchor = _unique(f"m-{short}-{re.sub(r'[^a-z0-9]+', '-', m.name.lower()).strip('-') or 'op'}", used)

    def _load_catalog(self) -> None:
        catalog = self.by_name.get("CommandCatalog")
        if catalog is None:
            return
        src = self._sources[catalog.file]
        text = src.decode("utf-8")
        consts = {m.name: m.value.strip('"') for m in catalog.members if m.kind == "field" and m.value}
        for m in re.finditer(r'new\("([^"]+)",\s*(\w+),\s*"((?:[^"\\]|\\.)*)",\s*"([^"]+)"(,\s*CrossChecked:\s*false)?\)', text):
            syntax, category, description, example, unchecked = m.groups()
            mnemonic = re.split(r"[ (?]", syntax)[0]
            self.catalog.append({
                "mnemonic": mnemonic,
                "syntax": syntax,
                "category": consts.get(category, category),
                "description": description.replace('\\"', '"'),
                "example": example,
                "cross_checked": not unchecked,
                "line": text[: m.start()].count("\n") + 1,
            })

    # -- queries

    def mnemonics(self) -> set[str]:
        return {c["mnemonic"] for c in self.catalog}

    def all_members(self):
        for t in self.types:
            for m in t.members:
                yield m

    def source_line(self, rel: Path, line: int) -> str:
        return self._sources[rel].decode("utf-8").splitlines()[line - 1]


def _unique(base: str, used: dict[str, int]) -> str:
    n = used.get(base, 0)
    used[base] = n + 1
    return base if n == 0 else f"{base}-{n}"


_MNEMONIC_RE = re.compile(r"^\s*(\*?[A-Za-z]{3,4})(?=$|[?\s,;{0-9])")


def mnemonics_in(literals: list[str], known: set[str]) -> list[str]:
    found: list[str] = []
    for literal in literals:
        for part in literal.split(";"):
            m = _MNEMONIC_RE.match(part)
            if m and m.group(1) in known and m.group(1) not in found:
                found.append(m.group(1))
    return found

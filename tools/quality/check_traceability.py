#!/usr/bin/env python3
"""Check the requirements traceability of Tempo, and write the verification record for a release.

ISO 9001:2015 clauses 8.3.4 and 8.5.2 ask for each requirement to be verified and for that to be traceable. Tempo
keeps the link in docs/quality/REQUIREMENTS.md: every requirement row names what verifies it. This script makes
sure the link cannot rot:

  check_traceability.py
      Static check, run on every build. Fails if a requirement ID is repeated, a requirement names nothing that
      verifies it, a named test does not exist, a CI step or site validation step does not exist, or a risk in
      docs/quality/RISK-REGISTER.md names a requirement that does not exist.

  check_traceability.py --trx TestResults/**/*.trx --out Tempo-Verification-Record.md --version 1.0.N --commit SHA
      As above, then reads the test results and fails unless every test that verifies a requirement ran and
      passed. Writes the verification record: each requirement, what verified it and the result.

Verification references, in backticks in the "Verified by" column:
  `ClassName.MethodName`   an automated test in tests/StanfordController.Tests
  `CI:Step name`           a step of .github/workflows/build-and-release.yml (for example `CI:UI smoke test`)
  `SITE:OQ-03`             a step of the site validation protocol, docs/quality/SITE-VALIDATION.md

Only the Python standard library is used.
"""

from __future__ import annotations

import argparse
import glob
import re
import sys
import xml.etree.ElementTree as ET
from collections import defaultdict
from dataclasses import dataclass, field
from datetime import datetime, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
REQUIREMENTS = ROOT / "docs/quality/REQUIREMENTS.md"
RISKS = ROOT / "docs/quality/RISK-REGISTER.md"
SITE = ROOT / "docs/quality/SITE-VALIDATION.md"
WORKFLOW = ROOT / ".github/workflows/build-and-release.yml"
TESTS = ROOT / "tests/StanfordController.Tests"

REQ_ID = re.compile(r"\bREQ-[A-Z]+-\d{2}\b")
ROW = re.compile(r"^\|\s*(REQ-[A-Z]+-\d{2})\s*\|(.*)\|\s*$")
RISK_ROW = re.compile(r"^\|\s*(RSK-\d{2})\s*\|(.*)\|\s*$")
REFERENCE = re.compile(r"`([^`]+)`")
TEST_REF = re.compile(r"^([A-Z]\w*)\.([A-Z]\w*)$")
SITE_STEP = re.compile(r"^\|\s*((?:IQ|OQ|PQ)-\d{2})\s*\|", re.MULTILINE)
CLASS = re.compile(r"\bclass\s+(\w+)")
METHOD = re.compile(r"\[(?:Fact|Theory)[^\]]*\][^{;]*?\bpublic\s+(?:async\s+)?(?:Task|void|ValueTask)\s+(\w+)\s*\(", re.DOTALL)
RAW_STRING = re.compile(r'"""[\s\S]*?"""')
VERBATIM_STRING = re.compile(r'(?:\$@|@\$?)"(?:""|[^"])*"')
STRING = re.compile(r'"(?:\\.|[^"\\\n])*"')
COMMENT = re.compile(r"//[^\n]*|/\*.*?\*/", re.DOTALL)
STEP_NAME = re.compile(r"^\s*-\s*name:\s*(.+?)\s*$", re.MULTILINE)
TRX = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"


@dataclass
class Requirement:
    id: str
    text: str
    line: int
    references: list[str] = field(default_factory=list)


def cells(row: str) -> list[str]:
    return [cell.strip() for cell in row.strip().strip("|").split("|")]


def read_requirements() -> list[Requirement]:
    requirements = []
    for number, line in enumerate(REQUIREMENTS.read_text(encoding="utf-8").splitlines(), start=1):
        match = ROW.match(line)
        if not match:
            continue
        columns = cells(line)
        if len(columns) < 3:
            raise SystemExit(f"{REQUIREMENTS.name}:{number}: a requirement row needs ID | requirement | verified by")
        requirements.append(Requirement(columns[0], columns[1], number, REFERENCE.findall(columns[-1])))
    return requirements


def read_tests() -> dict[str, set[str]]:
    """Test methods by class name. A file can hold several classes; methods go to the class declared before them."""
    tests: dict[str, set[str]] = defaultdict(set)
    for path in sorted(TESTS.glob("*.cs")):
        # Blank out string literals first: an [InlineData("A;B")] would otherwise end the attribute early.
        source = path.read_text(encoding="utf-8")
        for literal in (RAW_STRING, VERBATIM_STRING, STRING):
            source = literal.sub('""', source)
        source = COMMENT.sub(lambda m: " " * len(m.group(0)), source)
        classes = [(start, end, name) for name, start, end in class_bodies(source)]
        for method in METHOD.finditer(source):
            # The innermost class whose body holds the method owns it (a helper class can be nested in a test class).
            owners = [(start, name) for start, end, name in classes if start < method.start() < end]
            if owners:
                tests[max(owners)[1]].add(method.group(1))
    return tests


def class_bodies(source: str):
    """(name, start of body, end of body) for each class, matching braces."""
    for match in CLASS.finditer(source):
        start = source.find("{", match.end())
        if start < 0:
            continue
        depth = 0
        for position in range(start, len(source)):
            if source[position] == "{":
                depth += 1
            elif source[position] == "}":
                depth -= 1
                if depth == 0:
                    yield match.group(1), start, position
                    break


def check(requirements: list[Requirement]) -> list[str]:
    problems = []
    tests = read_tests()
    steps = set(STEP_NAME.findall(WORKFLOW.read_text(encoding="utf-8")))
    site_steps = set(SITE_STEP.findall(SITE.read_text(encoding="utf-8")))

    seen: dict[str, int] = {}
    for req in requirements:
        where = f"{REQUIREMENTS.name}:{req.line} {req.id}"
        if req.id in seen:
            problems.append(f"{where}: repeats the ID on line {seen[req.id]}")
        seen[req.id] = req.line
        if not req.references:
            problems.append(f"{where}: names nothing that verifies it")
        for ref in req.references:
            if ref.startswith("CI:"):
                if ref[3:] not in steps:
                    problems.append(f"{where}: no step named '{ref[3:]}' in {WORKFLOW.relative_to(ROOT)}")
            elif ref.startswith("SITE:"):
                if ref[5:] not in site_steps:
                    problems.append(f"{where}: no step {ref[5:]} in {SITE.name}")
            elif match := TEST_REF.match(ref):
                cls, method = match.groups()
                if cls not in tests:
                    problems.append(f"{where}: no test class {cls}")
                elif method not in tests[cls]:
                    problems.append(f"{where}: no test {cls}.{method}")
            else:
                problems.append(f"{where}: '{ref}' is not a test, CI: step or SITE: step")

    for number, line in enumerate(RISKS.read_text(encoding="utf-8").splitlines(), start=1):
        if match := RISK_ROW.match(line):
            named = REQ_ID.findall(line)
            if not named:
                problems.append(f"{RISKS.name}:{number} {match.group(1)}: names no requirement that controls it")
            for req_id in named:
                if req_id not in seen:
                    problems.append(f"{RISKS.name}:{number} {match.group(1)}: {req_id} is not in {REQUIREMENTS.name}")
    return problems


def read_results(patterns: list[str]) -> tuple[dict[tuple[str, str], list[str]], list[str]]:
    """Outcomes by (class, method) from TRX files, and the files read. A theory gives one outcome per case."""
    outcomes: dict[tuple[str, str], list[str]] = defaultdict(list)
    files = sorted({path for pattern in patterns for path in glob.glob(pattern, recursive=True)})
    for path in files:
        root = ET.parse(path).getroot()
        methods = {}
        for test in root.iter(f"{TRX}UnitTest"):
            method = test.find(f"{TRX}TestMethod")
            if method is not None:
                class_name = method.get("className", "").split(",")[0].split(".")[-1].split("+")[-1]
                methods[test.get("id")] = (class_name, method.get("name", ""))
        for result in root.iter(f"{TRX}UnitTestResult"):
            key = methods.get(result.get("testId"))
            if key is None:
                # Fall back on the display name: Namespace.Class.Method(arguments)
                parts = result.get("testName", "").split("(")[0].split(".")
                key = (parts[-2], parts[-1]) if len(parts) >= 2 else None
            if key:
                outcomes[key].append(result.get("outcome", "Unknown"))
    return outcomes, files


def verdict(outcomes: list[str]) -> str:
    if not outcomes:
        return "Not run"
    if all(o == "Passed" for o in outcomes):
        return "Passed" if len(outcomes) == 1 else f"Passed ({len(outcomes)} runs)"
    return "FAILED"


def record(requirements, outcomes, files, version, commit) -> tuple[str, list[str]]:
    problems = []
    total = sum(len(v) for v in outcomes.values())
    passed = sum(o == "Passed" for v in outcomes.values() for o in v)
    lines = [
        f"# Tempo {version} verification record",
        "",
        f"Commit `{commit}`, recorded {datetime.now(timezone.utc):%Y-%m-%d %H:%M} UTC by the release build.",
        "",
        "This is the documented evidence of verification (ISO 9001:2015 clause 8.3.4) and release (clause 8.6) for this",
        "release. Each requirement of docs/quality/REQUIREMENTS.md is listed with the automated tests that verify it and",
        "their results in this build. `CI:` items are build steps that had to pass before this release could be published.",
        "`SITE:` items are steps of the site validation protocol, which each site carries out on its own instrument.",
        "",
        f"Test results read: {', '.join(Path(f).name for f in files) or 'none'}. "
        f"Tests run: {total}, passed: {passed}, other: {total - passed}.",
        "",
        "| Requirement | Verified by | Result |",
        "| --- | --- | --- |",
    ]
    for req in requirements:
        for i, ref in enumerate(req.references):
            if ref.startswith("CI:"):
                result = "Passed (release gate)"
            elif ref.startswith("SITE:"):
                result = "At each site"
            else:
                result = verdict(outcomes.get(tuple(ref.split(".")), []))
                if result in ("Not run", "FAILED"):
                    problems.append(f"{req.id}: {ref} {result.lower()}")
            label = f"**{req.id}** {req.text}" if i == 0 else ""
            lines.append(f"| {label} | `{ref}` | {result} |")
    lines += ["", f"Result: {'all requirements verified' if not problems else 'NOT VERIFIED: ' + '; '.join(problems)}.", ""]
    return "\n".join(lines), problems


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("--trx", nargs="*", default=[], help="test result files or glob patterns")
    parser.add_argument("--out", type=Path, help="where to write the verification record (needs --trx)")
    parser.add_argument("--version", default="(local build)")
    parser.add_argument("--commit", default="(unknown)")
    args = parser.parse_args()

    requirements = read_requirements()
    problems = check(requirements)
    for problem in problems:
        print(f"::error::{problem}")
    if problems:
        print(f"Traceability check failed: {len(problems)} problem(s).")
        return 1
    tests = sum(1 for r in requirements for ref in r.references if TEST_REF.match(ref))
    print(f"Traceability: {len(requirements)} requirements, {tests} test references, all found.")

    if args.trx:
        outcomes, files = read_results(args.trx)
        if not files:
            print("::error::No test result files matched " + " ".join(args.trx))
            return 1
        text, failures = record(requirements, outcomes, files, args.version, args.commit)
        if args.out:
            args.out.parent.mkdir(parents=True, exist_ok=True)
            args.out.write_text(text, encoding="utf-8")
            print(f"Wrote {args.out}")
        for failure in failures:
            print(f"::error::{failure}")
        if failures:
            return 1
        print("Every requirement's tests ran and passed.")
    return 0


if __name__ == "__main__":
    sys.exit(main())

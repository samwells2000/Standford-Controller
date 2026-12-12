#!/usr/bin/env python3
"""List Tempo's third-party components and fail on a known vulnerability of high or critical severity.

ISO 9001:2015 clause 8.4 asks for control of externally provided products. Run after `dotnet restore`:

  dotnet list StanfordController.sln package --include-transitive --format json > packages.json
  dotnet list StanfordController.sln package --include-transitive --vulnerable --format json > vulnerable.json
  check_dependencies.py --packages packages.json --vulnerable vulnerable.json --out Tempo-Dependencies.md

Writes the inventory (every NuGet package, direct and transitive, per project, with the SDK and the reference
generator's Python packages) and exits 1 if any package has a vulnerability at or above --fail-on (default High).
Lower severities are listed and reported as warnings. Only the Python standard library is used.
"""

from __future__ import annotations

import argparse
import json
import sys
from datetime import datetime, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SEVERITIES = ["Low", "Moderate", "High", "Critical"]


def read(path: Path) -> dict:
    text = path.read_text(encoding="utf-8-sig")
    # `dotnet list package` can print a line or two before the JSON; start at the first brace.
    return json.loads(text[text.index("{"):])


def packages(report: dict):
    """(project, framework, kind, package) for every package in a `dotnet list package --format json` report."""
    for project in report.get("projects", []):
        name = Path(project.get("path", "")).stem
        for framework in project.get("frameworks", []) or []:
            for kind, key in (("direct", "topLevelPackages"), ("transitive", "transitivePackages")):
                for package in framework.get(key, []) or []:
                    yield name, framework.get("framework", ""), kind, package


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("--packages", type=Path, required=True)
    parser.add_argument("--vulnerable", type=Path, required=True)
    parser.add_argument("--out", type=Path)
    parser.add_argument("--fail-on", choices=SEVERITIES, default="High")
    parser.add_argument("--version", default="(local build)")
    args = parser.parse_args()

    inventory = read(args.packages)
    vulnerable = read(args.vulnerable)
    threshold = SEVERITIES.index(args.fail_on)

    findings = []  # (severity, package, version, project, advisory)
    for project, _, _, package in packages(vulnerable):
        for vulnerability in package.get("vulnerabilities", []) or []:
            findings.append((vulnerability.get("severity", "Unknown"), package["id"], package.get("resolvedVersion", ""),
                             project, vulnerability.get("advisoryurl", "")))
    # An unknown severity blocks too: it cannot be shown to be below the threshold.
    blocking = [f for f in findings if f[0] not in SEVERITIES or SEVERITIES.index(f[0]) >= threshold]

    rows = {}
    for project, framework, kind, package in packages(inventory):
        key = (package["id"], package.get("resolvedVersion", ""))
        entry = rows.setdefault(key, {"kind": set(), "projects": set()})
        entry["kind"].add(kind)
        entry["projects"].add(project)

    sdk = json.loads((ROOT / "global.json").read_text(encoding="utf-8"))["sdk"]["version"]
    python = [line.strip() for line in (ROOT / "tools/reference/requirements.txt").read_text(encoding="utf-8").splitlines()
              if line.strip() and not line.startswith("#")]

    lines = [
        f"# Tempo {args.version} third-party components",
        "",
        f"Recorded {datetime.now(timezone.utc):%Y-%m-%d %H:%M} UTC by the build (ISO 9001:2015 clause 8.4).",
        "",
        f"* .NET SDK {sdk} (global.json); the published programs contain the matching .NET runtime.",
        f"* Reference generator (build only, not in the programs): {', '.join(python) or 'none'}.",
        "",
        "## Known vulnerabilities",
        "",
    ]
    if findings:
        lines += ["| Severity | Package | Version | Project | Advisory |", "| --- | --- | --- | --- | --- |"]
        lines += [f"| {s} | {p} | {v} | {proj} | {a} |" for s, p, v, proj, a in sorted(findings)]
    else:
        lines.append("None known to the package sources at the time of the build.")
    lines += ["", "## NuGet packages", "", "| Package | Version | Use | Projects |", "| --- | --- | --- | --- |"]
    for (package, version), entry in sorted(rows.items(), key=lambda item: item[0][0].lower()):
        use = "direct" if "direct" in entry["kind"] else "transitive"
        lines.append(f"| {package} | {version} | {use} | {', '.join(sorted(entry['projects']))} |")
    lines.append("")

    if args.out:
        args.out.parent.mkdir(parents=True, exist_ok=True)
        args.out.write_text("\n".join(lines), encoding="utf-8")
        print(f"Wrote {args.out}")

    print(f"{len(rows)} packages; {len(findings)} known vulnerabilities; {len(blocking)} at or above {args.fail_on}.")
    for severity, package, version, project, advisory in findings:
        level = "error" if (severity, package, version, project, advisory) in blocking else "warning"
        print(f"::{level}::{package} {version} ({project}) has a {severity} vulnerability: {advisory}")
    return 1 if blocking else 0


if __name__ == "__main__":
    sys.exit(main())

#!/usr/bin/env python3
"""Publish a Tempo release on Gitea, used by .gitea/workflows/build-and-release.yml.

  gitea_release.py check   --tag v1.0.77 --sha <commit>
      Decides whether the commit still needs a release and writes build=true|false to $GITHUB_OUTPUT.
  gitea_release.py publish --tag v1.0.77 --sha <commit> --title "Tempo 1.0.77" --notes notes.md FILE...
      Creates the release as a draft, uploads every FILE, then publishes it. Readers therefore never see a
      release with half of its files, and a failed run leaves nothing behind that the next run cannot clean up.

Two runs can build the same commit at once (the push that brought it and the hourly check, say). Whichever
creates the draft first publishes; the other stops without touching it, so the files and SHA256SUMS.txt in a
release always come from the same build. A draft left by a run that died is replaced after STALE_MINUTES.

Environment: GITEA_TOKEN (required); GITEA_URL and GITEA_REPO default to GITHUB_SERVER_URL and
GITHUB_REPOSITORY, which Gitea Actions sets. Only the Python standard library is used.
"""

from __future__ import annotations

import argparse
import json
import os
import sys
import urllib.error
import urllib.parse
import urllib.request
import uuid
from datetime import datetime, timezone
from pathlib import Path

STALE_MINUTES = 90
CHUNK = 1024 * 1024

GITEA_URL = (os.environ.get("GITEA_URL") or os.environ.get("GITHUB_SERVER_URL") or "").rstrip("/")
GITEA_REPO = os.environ.get("GITEA_REPO") or os.environ.get("GITHUB_REPOSITORY") or ""
GITEA_TOKEN = os.environ.get("GITEA_TOKEN") or ""


class HttpError(Exception):
    def __init__(self, status: int, url: str, body: str):
        super().__init__(f"HTTP {status} from {url}: {body[:500]}")
        self.status = status


def log(message: str) -> None:
    print(message, flush=True)


def api_url(path: str) -> str:
    owner, name = GITEA_REPO.split("/", 1)
    return f"{GITEA_URL}/api/v1/repos/{urllib.parse.quote(owner)}/{urllib.parse.quote(name)}{path}"


def call(method: str, path: str, payload=None, *, data=None, headers=None, length=None):
    headers = {"Accept": "application/json", **(headers or {})}
    if payload is not None:
        data = json.dumps(payload).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(api_url(path), data=data, method=method)
    for key, value in headers.items():
        req.add_header(key, value)
    if length is not None:
        req.add_header("Content-Length", str(length))
    req.add_unredirected_header("Authorization", f"token {GITEA_TOKEN}")
    try:
        with urllib.request.urlopen(req, timeout=900) as response:
            raw = response.read()
    except urllib.error.HTTPError as error:
        raise HttpError(error.code, req.full_url, error.read().decode("utf-8", "replace")) from None
    return json.loads(raw) if raw else None


def find_release(tag: str) -> dict | None:
    """The release (published or draft) for a tag, or None. Tag-only entries are not releases."""
    for page in range(1, 6):
        batch = call("GET", f"/releases?limit=50&page={page}") or []
        for release in batch:
            if release.get("tag_name") == tag:
                return release
        if len(batch) < 50:
            break
    return None


def tag_commit(tag: str) -> str | None:
    try:
        info = call("GET", f"/tags/{urllib.parse.quote(tag, safe='')}")
    except HttpError as error:
        if error.status == 404:
            return None
        raise
    return (info.get("commit") or {}).get("sha")


def age_minutes(release: dict) -> float:
    created = datetime.fromisoformat(release["created_at"].replace("Z", "+00:00"))
    return (datetime.now(timezone.utc) - created).total_seconds() / 60


def check_tag(tag: str, sha: str) -> None:
    existing = tag_commit(tag)
    if existing and existing != sha:
        raise SystemExit(f"::error::Tag {tag} already points at {existing}, not {sha}. Was main's history rewritten?")


def state(tag: str) -> tuple[str, dict | None]:
    """published, building (a fresh draft from another run), stale (an abandoned draft) or missing."""
    release = find_release(tag)
    if release is None:
        return "missing", None
    if not release.get("draft"):
        return "published", release
    return ("building" if age_minutes(release) < STALE_MINUTES else "stale"), release


class MultipartFile:
    """Streams a file as multipart/form-data so the ~50 MB programs are not held in memory."""

    def __init__(self, path: Path):
        boundary = uuid.uuid4().hex
        self.content_type = f"multipart/form-data; boundary={boundary}"
        self.head = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"attachment\"; "
                     f"filename=\"{path.name}\"\r\nContent-Type: application/octet-stream\r\n\r\n").encode()
        self.tail = f"\r\n--{boundary}--\r\n".encode()
        self.path = path
        self.length = len(self.head) + path.stat().st_size + len(self.tail)

    def __iter__(self):
        yield self.head
        with open(self.path, "rb") as source:
            while chunk := source.read(CHUNK):
                yield chunk
        yield self.tail


def cmd_check(args) -> int:
    check_tag(args.tag, args.sha)
    status, _ = state(args.tag)
    build = status in ("missing", "stale")
    reason = {
        "missing": f"{args.tag} has no release on Gitea yet; building it",
        "stale": f"{args.tag} has an abandoned draft release; building it again",
        "published": f"{args.tag} is already released on Gitea; nothing to do",
        "building": f"another run is publishing {args.tag} right now; nothing to do",
    }[status]
    log(reason)
    output = os.environ.get("GITHUB_OUTPUT")
    if output:
        with open(output, "a") as handle:
            handle.write(f"build={'true' if build else 'false'}\n")
    return 0


def cmd_publish(args) -> int:
    files = [Path(f) for f in args.files]
    missing = [str(f) for f in files if not f.is_file()]
    if missing:
        log(f"::error::Missing release files: {', '.join(missing)}")
        return 1
    check_tag(args.tag, args.sha)

    status, release = state(args.tag)
    if status in ("published", "building"):
        log(f"{args.tag} was {'released' if status == 'published' else 'claimed'} by another run meanwhile; "
            "leaving it as it is.")
        return 0
    if status == "stale":
        log(f"Removing the abandoned draft of {args.tag} (id {release['id']})")
        call("DELETE", f"/releases/{release['id']}")

    try:
        draft = call("POST", "/releases", {
            "tag_name": args.tag,
            "target_commitish": args.sha,
            "name": args.title,
            "body": Path(args.notes).read_text(),
            "draft": True,
            "prerelease": False,
        })
    except HttpError as error:
        if error.status == 409:
            log(f"Another run created {args.tag} a moment ago; leaving it to that run.")
            return 0
        raise
    log(f"Created draft release {args.tag} (id {draft['id']})")

    try:
        for path in files:
            body = MultipartFile(path)
            log(f"  uploading {path.name} ({path.stat().st_size / 1e6:.1f} MB)")
            call("POST", f"/releases/{draft['id']}/assets?name={urllib.parse.quote(path.name)}", data=body,
                 length=body.length, headers={"Content-Type": body.content_type})
        call("PATCH", f"/releases/{draft['id']}", {"draft": False})
    except Exception:
        log(f"::error::Publishing {args.tag} failed; removing the draft so the next run can try again.")
        try:
            call("DELETE", f"/releases/{draft['id']}")
        except Exception as cleanup:  # the stale-draft rule will catch it instead
            log(f"Could not remove the draft: {cleanup}")
        raise

    log(f"Published {GITEA_URL}/{GITEA_REPO}/releases/tag/{urllib.parse.quote(args.tag)}")
    return 0


def main() -> int:
    if not (GITEA_URL and GITEA_REPO and GITEA_TOKEN):
        log("::error::GITEA_TOKEN, and the Gitea URL and repository, are required")
        return 2
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = parser.add_subparsers(dest="command", required=True)
    for name in ("check", "publish"):
        p = sub.add_parser(name)
        p.add_argument("--tag", required=True)
        p.add_argument("--sha", required=True)
        if name == "publish":
            p.add_argument("--title", required=True)
            p.add_argument("--notes", required=True)
            p.add_argument("files", nargs="+")
    args = parser.parse_args()
    return cmd_check(args) if args.command == "check" else cmd_publish(args)


if __name__ == "__main__":
    sys.exit(main())

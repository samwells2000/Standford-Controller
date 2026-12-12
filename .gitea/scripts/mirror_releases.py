#!/usr/bin/env python3
"""Copy GitHub releases of Tempo, with all their files, to this Gitea mirror.

The Gitea repository is a pull mirror of GitHub, so it already receives every commit and every v1.0.N tag.
This script gives those tags the same releases they have on GitHub: the same title, notes and downloads. It
does not build anything, so the files on Gitea are byte-for-byte the ones that were tested on GitHub (each
download is checked against the SHA-256 that GitHub records for it).

It is safe to run again and again. A release that is already complete on Gitea is left alone, a missing or
half-uploaded file is (re)uploaded, and a release whose tag has not reached the mirror yet is skipped until a
later run.

Only the Python standard library is used, so it runs on any runner image that has python3.

Environment:
  GITEA_URL       Gitea base URL                     (default: GITHUB_SERVER_URL, set by Gitea Actions)
  GITEA_REPO      owner/name on Gitea                (default: GITHUB_REPOSITORY, set by Gitea Actions)
  GITEA_TOKEN     token allowed to write releases    (required)
  UPSTREAM_REPO   owner/name on GitHub               (default: samwells2000/Standford-Controller)
  UPSTREAM_TOKEN  GitHub token                       (optional; only needed if the GitHub repo becomes private)
  TAG             mirror only this tag, e.g. v1.0.70 (optional)
  LIMIT           how many of the newest GitHub releases to check when TAG is empty (default: 5)
"""

from __future__ import annotations

import hashlib
import json
import os
import sys
import tempfile
import urllib.error
import urllib.parse
import urllib.request
import uuid
from pathlib import Path

GITHUB_API = "https://api.github.com"
CHUNK = 1024 * 1024


def env(name: str, default: str = "") -> str:
    return (os.environ.get(name) or default).strip()


GITEA_URL = env("GITEA_URL", env("GITHUB_SERVER_URL")).rstrip("/")
GITEA_REPO = env("GITEA_REPO", env("GITHUB_REPOSITORY"))
GITEA_TOKEN = env("GITEA_TOKEN")
UPSTREAM_REPO = env("UPSTREAM_REPO", "samwells2000/Standford-Controller")
UPSTREAM_TOKEN = env("UPSTREAM_TOKEN")
TAG = env("TAG")
LIMIT = int(env("LIMIT", "5") or "5")


class HttpError(Exception):
    def __init__(self, status: int, url: str, body: str):
        super().__init__(f"HTTP {status} from {url}: {body[:500]}")
        self.status = status


def log(message: str) -> None:
    print(message, flush=True)


def request(method: str, url: str, *, token: str = "", scheme: str = "token", data=None,
            headers: dict | None = None, length: int | None = None):
    req = urllib.request.Request(url, data=data, method=method)
    req.add_header("User-Agent", "tempo-gitea-release-mirror")
    for key, value in (headers or {}).items():
        req.add_header(key, value)
    if length is not None:
        req.add_header("Content-Length", str(length))
    if token:
        # Unredirected, so the token is never forwarded to the storage host a download redirects to.
        req.add_unredirected_header("Authorization", f"{scheme} {token}")
    try:
        return urllib.request.urlopen(req, timeout=600)
    except urllib.error.HTTPError as error:
        body = error.read().decode("utf-8", "replace")
        raise HttpError(error.code, url, body) from None


def json_call(method: str, url: str, *, token: str = "", scheme: str = "token", payload=None, headers=None):
    data = None
    headers = dict(headers or {})
    headers.setdefault("Accept", "application/json")
    if payload is not None:
        data = json.dumps(payload).encode()
        headers["Content-Type"] = "application/json"
    with request(method, url, token=token, scheme=scheme, data=data, headers=headers) as response:
        raw = response.read()
    return json.loads(raw) if raw else None


# ---------------------------------------------------------------- GitHub (source)

def github(path: str):
    return json_call("GET", f"{GITHUB_API}{path}", token=UPSTREAM_TOKEN, scheme="Bearer",
                     headers={"Accept": "application/vnd.github+json", "X-GitHub-Api-Version": "2022-11-28"})


def github_releases() -> list[dict]:
    repo = UPSTREAM_REPO
    if TAG:
        return [github(f"/repos/{repo}/releases/tags/{urllib.parse.quote(TAG, safe='')}")]
    releases: list[dict] = []
    page = 1
    while len(releases) < LIMIT:
        batch = github(f"/repos/{repo}/releases?per_page={min(100, LIMIT)}&page={page}")
        if not batch:
            break
        releases.extend(r for r in batch if not r.get("draft"))
        page += 1
    return releases[:LIMIT]


def download(asset: dict, folder: Path) -> Path:
    target = folder / asset["name"]
    if UPSTREAM_TOKEN:
        url, headers = asset["url"], {"Accept": "application/octet-stream"}
    else:
        url, headers = asset["browser_download_url"], {}
    digest = hashlib.sha256()
    with request("GET", url, token=UPSTREAM_TOKEN, scheme="Bearer", headers=headers) as response, \
            open(target, "wb") as out:
        while chunk := response.read(CHUNK):
            digest.update(chunk)
            out.write(chunk)
    size = target.stat().st_size
    if size != asset["size"]:
        raise RuntimeError(f"{asset['name']}: downloaded {size} bytes, GitHub says {asset['size']}")
    expected = (asset.get("digest") or "").removeprefix("sha256:")
    if expected and digest.hexdigest() != expected:
        raise RuntimeError(f"{asset['name']}: SHA-256 {digest.hexdigest()} does not match GitHub's {expected}")
    return target


# ---------------------------------------------------------------- Gitea (destination)

def gitea_url(path: str) -> str:
    owner, name = GITEA_REPO.split("/", 1)
    return f"{GITEA_URL}/api/v1/repos/{urllib.parse.quote(owner)}/{urllib.parse.quote(name)}{path}"


def gitea(method: str, path: str, payload=None):
    return json_call(method, gitea_url(path), token=GITEA_TOKEN, payload=payload)


def gitea_or_none(method: str, path: str):
    try:
        return gitea(method, path)
    except HttpError as error:
        if error.status == 404:
            return None
        raise


class MultipartFile:
    """Streams a file as multipart/form-data so large programs are not held in memory."""

    def __init__(self, path: Path, field: str = "attachment"):
        boundary = uuid.uuid4().hex
        self.content_type = f"multipart/form-data; boundary={boundary}"
        filename = path.name.replace('"', "")
        self.head = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"{field}\"; filename=\"{filename}\"\r\n"
                     "Content-Type: application/octet-stream\r\n\r\n").encode()
        self.tail = f"\r\n--{boundary}--\r\n".encode()
        self.path = path
        self.length = len(self.head) + path.stat().st_size + len(self.tail)

    def __iter__(self):
        yield self.head
        with open(self.path, "rb") as source:
            while chunk := source.read(CHUNK):
                yield chunk
        yield self.tail


def upload(release_id: int, path: Path) -> None:
    body = MultipartFile(path)
    url = gitea_url(f"/releases/{release_id}/assets?name={urllib.parse.quote(path.name)}")
    with request("POST", url, token=GITEA_TOKEN, data=body, length=body.length,
                 headers={"Content-Type": body.content_type, "Accept": "application/json"}) as response:
        response.read()


# ---------------------------------------------------------------- mirroring

def mirror(release: dict, scratch: Path) -> str:
    tag = release["tag_name"]
    quoted = urllib.parse.quote(tag, safe="")

    if gitea_or_none("GET", f"/tags/{quoted}") is None:
        # Creating the release now would make Gitea create the tag itself, which the next mirror sync would fight
        # with. The next run picks it up once the mirror has fetched the tag.
        log(f"{tag}: the tag has not reached the mirror yet; skipped (a later run will copy it)")
        return "waiting"

    existing = gitea_or_none("GET", f"/releases/tags/{quoted}")
    if existing is None:
        note = f"\n\n---\nMirrored from GitHub: {release['html_url']}"
        try:
            existing = gitea("POST", "/releases", {
                "tag_name": tag,
                "name": release.get("name") or tag,
                "body": (release.get("body") or "") + note,
                "draft": False,
                "prerelease": bool(release.get("prerelease")),
            })
            log(f"{tag}: created the release on Gitea")
        except HttpError as error:
            if error.status != 409:  # 409: another run created it a moment ago
                raise
            existing = gitea("GET", f"/releases/tags/{quoted}")

    have = {a["name"]: a for a in gitea("GET", f"/releases/{existing['id']}/assets") or []}
    changed = 0
    for asset in release.get("assets", []):
        name = asset["name"]
        current = have.get(name)
        if current and current.get("size") == asset["size"]:
            continue
        if current:
            log(f"{tag}: {name} is {current.get('size')} bytes on Gitea, {asset['size']} on GitHub; replacing it")
            gitea("DELETE", f"/releases/{existing['id']}/assets/{current['id']}")
        log(f"{tag}: copying {name} ({asset['size'] / 1e6:.1f} MB)")
        path = download(asset, scratch)
        try:
            upload(existing["id"], path)
        finally:
            path.unlink(missing_ok=True)
        changed += 1

    if changed:
        log(f"{tag}: uploaded {changed} file(s)")
        return "updated"
    log(f"{tag}: already complete on Gitea")
    return "complete"


def main() -> int:
    missing = [name for name, value in (("GITEA_URL", GITEA_URL), ("GITEA_REPO", GITEA_REPO),
                                        ("GITEA_TOKEN", GITEA_TOKEN)) if not value]
    if missing:
        log(f"::error::Missing {', '.join(missing)}")
        return 2

    log(f"Mirroring releases of github.com/{UPSTREAM_REPO} to {GITEA_URL}/{GITEA_REPO}"
        + (f" (tag {TAG})" if TAG else f" (newest {LIMIT})"))
    releases = github_releases()
    if not releases:
        log("GitHub has no releases to mirror.")
        return 0

    failures = 0
    results: dict[str, str] = {}
    with tempfile.TemporaryDirectory(prefix="tempo-release-") as scratch:
        # Oldest first, so on Gitea the newest GitHub release is also the newest (latest) one.
        for release in reversed(releases):
            try:
                results[release["tag_name"]] = mirror(release, Path(scratch))
            except Exception as error:  # keep going so one bad release does not block the others
                failures += 1
                results[release["tag_name"]] = "failed"
                log(f"::error::{release['tag_name']}: {error}")

    log("")
    for tag, result in results.items():
        log(f"  {tag:<12} {result}")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())

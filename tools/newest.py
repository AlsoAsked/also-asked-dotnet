#!/usr/bin/env python3
"""Test the library against the newest allowed versions of its runtime dependencies (plan section 4.7).

Works on a throwaway copy of the repo: it raises each runtime dependency in Directory.Packages.props to the newest
stable version of the same major that nuget.org published at least 7 days ago, restores without lock files and runs
the whole suite. The repo itself is not changed.
"""

from __future__ import annotations

import datetime as dt
import gzip
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
RUNTIME_DEPENDENCIES = ("Microsoft.Bcl.AsyncInterfaces", "System.Text.Json")
COOLDOWN = dt.timedelta(days=7)
SKIPPED = shutil.ignore_patterns("bin", "obj", "artifacts", ".surface", ".cache")


def fetch(url: str) -> dict:
    """Return a JSON document from nuget.org, whether or not it is gzipped."""
    with urllib.request.urlopen(url, timeout=60) as response:  # noqa: S310 (a fixed https URL)
        data = response.read()
    if data[:2] == b"\x1f\x8b":
        data = gzip.decompress(data)
    return json.loads(data)


def releases(package: str) -> list[tuple[tuple[int, ...], str, dt.datetime]]:
    """Return the listed stable versions of a package with their publish times."""
    index = fetch(f"https://api.nuget.org/v3/registration5-gz-semver2/{package.lower()}/index.json")
    found = []
    for page in index["items"]:
        items = page.get("items") or fetch(page["@id"])["items"]
        for item in items:
            entry = item["catalogEntry"]
            version = entry["version"]
            if "-" in version or not entry.get("listed", True):
                continue
            published = dt.datetime.fromisoformat(entry["published"].replace("Z", "+00:00"))
            found.append((tuple(int(part) for part in version.split(".")), version, published))
    return found


def newest_allowed(package: str, current: str) -> str:
    """Return the newest stable version of the current major that is older than the cooldown."""
    major = int(current.split(".")[0])
    now = dt.datetime.now(dt.timezone.utc)
    allowed = [
        (numbers, version)
        for numbers, version, published in releases(package)
        if numbers[0] == major and now - published >= COOLDOWN
    ]
    # The pin itself is always allowed, even when it is newer than anything past the cooldown.
    allowed.append((tuple(int(part) for part in current.split(".")), current))
    return max(allowed)[1]


def main() -> int:
    with tempfile.TemporaryDirectory() as scratch:
        copy = Path(scratch) / "repo"
        shutil.copytree(ROOT, copy, ignore=SKIPPED, symlinks=True)
        props = copy / "Directory.Packages.props"
        text = props.read_text(encoding="utf-8")
        for package in RUNTIME_DEPENDENCIES:
            pattern = re.compile(rf'(<PackageVersion Include="{re.escape(package)}" Version=")([^"]+)(")')
            match = pattern.search(text)
            if match is None:
                print(f"{package} isn't in Directory.Packages.props", file=sys.stderr)
                return 1
            newest = newest_allowed(package, match.group(2))
            print(f"{package}: {match.group(2)} -> {newest}")
            text = pattern.sub(rf"\g<1>{newest}\g<3>", text)
        props.write_text(text, encoding="utf-8")
        for lock in copy.rglob("packages.lock.json"):
            lock.unlink()
        # Without CI=true the restore isn't locked and warnings aren't errors, as this leg wants.
        env = {key: value for key, value in os.environ.items() if key != "CI"}
        return subprocess.run(
            ["dotnet", "test", "--solution", "AlsoAsked.slnx", "-c", "Release"],
            cwd=copy,
            env=env,
            check=False,
        ).returncode


if __name__ == "__main__":
    sys.exit(main())

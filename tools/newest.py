#!/usr/bin/env python3
"""Test the library against the newest allowed versions of its runtime dependencies (plan section 4.7).

With --examples it raises every pin of examples/Directory.Packages.props the same way and runs the examples and the
over-limit delivery instead of the suite.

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


PIN = re.compile(r'(<PackageVersion Include=")([^"]+)(" Version=")([^"]+)(")')


def raise_pins(props: Path, only: tuple[str, ...] | None) -> int:
    """Raise the pins of a props file (all of them, or those named) to the newest allowed; return 1 on a miss."""
    text = props.read_text(encoding="utf-8")

    def raised(match: re.Match[str]) -> str:
        package, current = match.group(2), match.group(4)
        if only is not None and package not in only:
            return match.group(0)
        newest = newest_allowed(package, current)
        print(f"{package}: {current} -> {newest}")
        return f"{match.group(1)}{package}{match.group(3)}{newest}{match.group(5)}"

    if only is not None and (missing := [name for name in only if f'Include="{name}"' not in text]):
        print(f"{', '.join(missing)} isn't in {props.name}", file=sys.stderr)
        return 1
    props.write_text(PIN.sub(raised, text), encoding="utf-8")
    return 0


def main() -> int:
    examples = "--examples" in sys.argv[1:]
    with tempfile.TemporaryDirectory() as scratch:
        copy = Path(scratch) / "repo"
        shutil.copytree(ROOT, copy, ignore=SKIPPED, symlinks=True)
        # The examples' pins are the framework and job libraries; the library's runtime dependencies come with them.
        if raise_pins(copy / "Directory.Packages.props", RUNTIME_DEPENDENCIES):
            return 1
        if examples and raise_pins(copy / "examples" / "Directory.Packages.props", None):
            return 1
        for lock in copy.rglob("packages.lock.json"):
            lock.unlink()
        # Without CI=true the restore isn't locked and warnings aren't errors, as this leg wants.
        env = {key: value for key, value in os.environ.items() if key != "CI"}
        commands = (
            [["python3", "tools/run_examples.py"], ["python3", "tools/run_examples.py", "--overlimit"]]
            if examples
            else [["dotnet", "test", "--solution", "AlsoAsked.slnx", "-c", "Release"]]
        )
        for command in commands:
            if subprocess.run(command, cwd=copy, env=env, check=False).returncode != 0:  # noqa: S603
                return 1
        return 0


if __name__ == "__main__":
    sys.exit(main())

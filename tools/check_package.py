"""Check the packed .nupkg: both assets, their XML docs and the README (plan section 3, R3-172).

Usage:
    python3 tools/check_package.py artifacts/package

Standard library only.
"""

from __future__ import annotations

import sys
import zipfile
from pathlib import Path

REQUIRED = [
    "lib/net10.0/AlsoAsked.dll",
    "lib/net10.0/AlsoAsked.xml",
    "lib/netstandard2.0/AlsoAsked.dll",
    "lib/netstandard2.0/AlsoAsked.xml",
    "README.md",
    "AlsoAsked.nuspec",
]


def main(argv: list[str]) -> int:
    """Run the command line."""
    if len(argv) != 1:
        print(__doc__, file=sys.stderr)  # noqa: T201
        return 2
    packages = sorted(Path(argv[0]).glob("AlsoAsked.*.nupkg"))
    if len(packages) != 1:
        print(f"expected one AlsoAsked .nupkg in {argv[0]}, found {len(packages)}", file=sys.stderr)  # noqa: T201
        return 1
    with zipfile.ZipFile(packages[0]) as package:
        names = set(package.namelist())
        nuspec = package.read("AlsoAsked.nuspec").decode("utf-8")
    problems = [f"{packages[0].name} lacks {name}" for name in REQUIRED if name not in names]
    problems += [
        f"{packages[0].name}: the nuspec lacks {text}"
        for text in ("<license type=\"expression\">MIT</license>", "<readme>README.md</readme>")
        if text not in nuspec
    ]
    for problem in problems:
        print(problem, file=sys.stderr)  # noqa: T201
    print(f"{packages[0].name}: {len(problems)} problems")  # noqa: T201
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

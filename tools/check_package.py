"""Check the packed .nupkg: both assets, their XML docs and the README (plan section 3, R3-172).

Usage:
    python3 tools/check_package.py artifacts/package [--version 1.0.0-beta.1]

With --version the package (and a symbols package beside it) must be that version. The assembly version stays
1.0.0.0 whatever the package version is.

Standard library only.
"""

from __future__ import annotations

import argparse
import re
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
# The files of the Open Packaging Conventions every .nupkg carries besides its own content.
OPC = re.compile(
    r"_rels/\.rels|\[Content_Types\]\.xml|package/services/metadata/core-properties/[0-9a-f]+\.psmdcp"
)


def main(argv: list[str]) -> int:
    """Run the command line."""
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("directory")
    parser.add_argument("--version", help="the version the package must have, such as 1.0.0-beta.1")
    options = parser.parse_args(argv)
    packages = sorted(Path(options.directory).glob("AlsoAsked.*.nupkg"))
    if len(packages) != 1:
        print(f"expected one AlsoAsked .nupkg in {options.directory}, found {len(packages)}", file=sys.stderr)  # noqa: T201
        return 1
    with zipfile.ZipFile(packages[0]) as package:
        names = set(package.namelist())
        nuspec = package.read("AlsoAsked.nuspec").decode("utf-8")
    problems = [f"{packages[0].name} lacks {name}" for name in REQUIRED if name not in names]
    problems += [
        f"{packages[0].name} holds {name}, which isn't in the package allow-list"
        for name in sorted(names)
        if name not in REQUIRED and not OPC.fullmatch(name)
    ]
    problems += [
        f"{packages[0].name}: the nuspec lacks {text}"
        for text in ("<license type=\"expression\">MIT</license>", "<readme>README.md</readme>")
        if text not in nuspec
    ]
    if options.version is not None:
        expected = f"AlsoAsked.{options.version}"
        if packages[0].name != f"{expected}.nupkg":
            problems.append(f"the package is {packages[0].name}, expected {expected}.nupkg")
        if f"<version>{options.version}</version>" not in nuspec:
            problems.append(f"the nuspec's version isn't {options.version}")
        symbols = sorted(Path(options.directory).glob("AlsoAsked.*.snupkg"))
        if any(symbol.name != f"{expected}.snupkg" for symbol in symbols):
            problems.append(f"a symbols package isn't {expected}.snupkg: {[symbol.name for symbol in symbols]}")
    for problem in problems:
        print(problem, file=sys.stderr)  # noqa: T201
    print(f"{packages[0].name}: {len(problems)} problems")  # noqa: T201
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

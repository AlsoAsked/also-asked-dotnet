"""Check line coverage of the shipped library code from Cobertura reports.

Usage:
    python3 tools/check_coverage.py artifacts/coverage/net10.0.cobertura.xml artifacts/coverage/netstandard2.0.cobertura.xml

Lines of src/AlsoAsked count as covered when any report covers them (each report is one build: net10.0 or
netstandard2.0). Every report must contain coverable library lines, so an empty report from a failed mapping is an
error rather than silently ignored. The floors: 90% of the library's lines overall, and 100% of the lines of the
webhook, retry and error files. An exclusion is a line in EXCLUDED_LINES with a one-line reason; a whole file is left
out of the library by EXCLUDED_FILES.

Standard library only.
"""

from __future__ import annotations

import fnmatch
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
LIBRARY = "src/AlsoAsked/"
OVERALL_FLOOR = 90.0

# Files that aren't shipped logic, each with the reason.
EXCLUDED_FILES = {
    "src/AlsoAsked/Constants/Locales.cs": "generated constants (tools/generate_locales.py)",
    "src/AlsoAsked/Internal/IsExternalInit.cs": "a compiler shim for the netstandard2.0 build with no executable lines",
}

# Files held to 100% of their lines.
STRICT_PATTERNS = [
    "src/AlsoAsked/Webhooks.cs",
    "src/AlsoAsked/Testing/WebhookSigner.cs",
    "src/AlsoAsked/Internal/WebhookEvents/*",
    "src/AlsoAsked/Internal/Requests/RetryLoop.cs",
    "src/AlsoAsked/Internal/Requests/Policy.cs",
    "src/AlsoAsked/Errors/*",
    "src/AlsoAsked/Internal/Errors/*",
]

# Lines left out of the floors: file -> {text of the source line: reason}. Keep each reason to one line.
EXCLUDED_LINES: dict[str, dict[str, str]] = {
    "src/AlsoAsked/Internal/WebhookEvents/Signing.cs": {
        "return false;": "netstandard2.0 compare's length guard; both inputs are always 48-byte SHA-384 values",
    },
}


def read_reports(paths: list[str]) -> tuple[dict[str, dict[int, bool]], list[str]]:
    """Return per-file covered lines and the paths of reports with no library lines."""
    files: dict[str, dict[int, bool]] = {}
    empty_reports: list[str] = []
    for path in paths:
        report_lines = 0
        for cls in ET.parse(path).getroot().iter("class"):
            name = cls.get("filename", "")
            try:
                relative = Path(name).resolve().relative_to(ROOT).as_posix()
            except ValueError:
                continue
            if not relative.startswith(LIBRARY) or "/obj/" in relative or "/bin/" in relative:
                continue
            if relative in EXCLUDED_FILES:
                continue
            lines = files.setdefault(relative, {})
            for line in cls.iter("line"):
                report_lines += 1
                number = int(line.get("number", "0"))
                lines[number] = lines.get(number, False) or int(line.get("hits", "0")) > 0
        if report_lines == 0:
            empty_reports.append(path)
    return files, empty_reports


def excluded_numbers(relative: str) -> set[int]:
    """Return the line numbers of a file whose source text an exclusion names."""
    snippets = EXCLUDED_LINES.get(relative, {})
    if not snippets:
        return set()
    source = (ROOT / relative).read_text(encoding="utf-8").splitlines()
    return {
        number
        for number, text in enumerate(source, start=1)
        if any(snippet in text for snippet in snippets)
    }


def percent(covered: int, valid: int) -> float:
    """Return a percentage; an empty file is fully covered."""
    return 100.0 if valid == 0 else 100.0 * covered / valid


def main(argv: list[str]) -> int:
    """Run the command line."""
    if not argv:
        print(__doc__, file=sys.stderr)  # noqa: T201
        return 2
    files, empty_reports = read_reports(argv)
    problems: list[str] = [
        f"{path}: report has no coverable library lines" for path in empty_reports
    ]
    covered_total = valid_total = 0
    for relative, lines in sorted(files.items()):
        skipped = excluded_numbers(relative)
        counted = {number: hit for number, hit in lines.items() if number not in skipped}
        covered = sum(counted.values())
        covered_total += covered
        valid_total += len(counted)
        strict = any(fnmatch.fnmatch(relative, pattern) for pattern in STRICT_PATTERNS)
        missed = sorted(number for number, hit in counted.items() if not hit)
        if strict and missed:
            problems.append(f"{relative}: {percent(covered, len(counted)):.1f}% (needs 100%), lines {missed}")
        elif missed:
            print(f"  {relative}: {percent(covered, len(counted)):.1f}%, lines {missed}")  # noqa: T201
    overall = percent(covered_total, valid_total)
    print(f"library line coverage: {overall:.1f}% ({covered_total}/{valid_total})")  # noqa: T201
    if overall < OVERALL_FLOOR:
        problems.append(f"overall {overall:.1f}% is below {OVERALL_FLOOR:.0f}%")
    for problem in problems:
        print(f"FAIL {problem}", file=sys.stderr)  # noqa: T201
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

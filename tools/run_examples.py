"""Run every runnable example against its mock session, and deliver mock webhooks to the handler.

Usage: python3 tools/run_examples.py [--write] [--no-build] [--overlimit] [<name>...]

Each example runs with `dotnet run --no-build` against an `example` session of the conformance mock server, with
ALSOASKED_BASE_URL set to the session's base URL. The check is exit code 0 plus standard output equal to
examples/expected/<name>.txt; --write records the output as the expected files instead. The handler's own tests
(examples/webhooks/aspnetcore-minimal-api.Tests, signing with WebhookSigner) run next. The ASP.NET Core handler
then runs on a loopback port and the mock server delivers a valid, a tampered, a stale, an empty and an
other-environment body. --overlimit runs only the delivery of a body above Kestrel's 30,000,000 byte default
(weekly, through `mise run health:examples`, not on every push). Needs Python 3.11 or later and the .NET SDK of global.json; standard library only.
"""

from __future__ import annotations

import argparse
import json
import os
import re
import shutil
import signal
import socket
import subprocess
import sys
import tempfile
import threading
import time
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
EXAMPLES = ROOT / "examples"
EXPECTED = EXAMPLES / "expected"
SERVER = ROOT / "conformance" / "mock" / "server.py"
# The placeholder sandbox key and a signing key of the right shape (CONTRACT.md, "Placeholders").
SANDBOX_KEY = "aa-sandbox-conformance" + "0" * 28
SIGNING_KEY = "0" * 96
HANDLER = "webhooks/aspnetcore-minimal-api/AspNetCoreMinimalApi.csproj"
HANDLER_TESTS = "examples/webhooks/aspnetcore-minimal-api.Tests"
OVER_LIMIT_BYTES = 31_000_000
QUEUED = re.compile(r"Queued search (\S+)")

# Example name (the conformance example scenario) -> its project under examples/.
RUNNABLE = {
    "quickstart": "core/Quickstart/Quickstart.csproj",
    "get_account": "core/GetAccount/GetAccount.csproj",
    "perform_search": "core/PerformSearch/PerformSearch.csproj",
    "search_options": "core/SearchOptions/SearchOptions.csproj",
    "start_and_wait": "core/StartAndWait/StartAndWait.csproj",
    "get_search": "core/GetSearch/GetSearch.csproj",
    "delete_search": "core/DeleteSearch/DeleteSearch.csproj",
    "list_searches": "core/ListSearches/ListSearches.csproj",
    "iterate_searches": "core/IterateSearches/IterateSearches.csproj",
    "idempotency_key": "core/IdempotencyKey/IdempotencyKey.csproj",
    "custom_http_client": "core/CustomHttpClient/CustomHttpClient.csproj",
    "configuration": "core/Configuration/Configuration.csproj",
    "handle_errors": "core/HandleErrors/HandleErrors.csproj",
    "catch_errors": "core/CatchErrors/CatchErrors.csproj",
    "safe_resend": "core/SafeResend/SafeResend.csproj",
    "retry_loop": "core/RetryLoop/RetryLoop.csproj",
    "rate_limits": "core/RateLimits/RateLimits.csproj",
    "timeouts_and_cancellation": "core/TimeoutsAndCancellation/TimeoutsAndCancellation.csproj",
    "wait_timeout": "core/WaitTimeout/WaitTimeout.csproj",
    "bulk_search": "core/BulkSearch/BulkSearch.csproj",
    "queue_job": "jobs/background-service/QueueJob.csproj",
    "serverless": "serverless/lambda/Lambda.csproj",
    "verify_webhook": "core/VerifyWebhook/VerifyWebhook.csproj",
    "sign_webhook": "core/SignWebhook/SignWebhook.csproj",
    "testing": "core/Testing/Testing.csproj",
}
# These need no server: they sign and verify in process, or fake the transport.
NO_SESSION = {"verify_webhook", "sign_webhook", "testing"}
# Delivery kind -> whether the handler's answer is right.
DELIVERIES = {
    "valid": lambda status: 200 <= status < 300,
    "tampered": lambda status: status == 401,
    "stale": lambda status: status == 401,
    "empty": lambda status: 200 <= status < 300,
    "other-environment": lambda status: 200 <= status < 300,
}


def missing_from_contract() -> list[str]:
    """Return the runnable example names of the conformance tools that RUNNABLE lacks."""
    text = (ROOT / "conformance" / "tools" / "examples.py").read_text(encoding="utf-8")
    block = re.search(r"RUNNABLE = \((.*?)\n\)", text, re.DOTALL)
    names = re.findall(r'"([a-z_]+)"', block.group(1)) if block else []
    return [name for name in names if name not in RUNNABLE]


def start_mock(directory: Path) -> tuple[subprocess.Popen[bytes], str]:
    """Start the conformance mock server on a free loopback port and return it with its base URL."""
    port_file = directory / "port"
    process = subprocess.Popen(  # noqa: S603 - fixed arguments
        [sys.executable, "-I", "-S", str(SERVER), "--port", "0", "--port-file", str(port_file)],
        stdout=subprocess.DEVNULL,
        stderr=subprocess.DEVNULL,
    )
    for _ in range(750):
        if port_file.exists() and port_file.read_text(encoding="utf-8").strip():
            return process, f"http://127.0.0.1:{port_file.read_text(encoding='utf-8').strip()}"
        time.sleep(0.02)
    process.kill()
    message = "the mock server didn't write its port"
    raise RuntimeError(message)


def post_json(url: str, body: dict[str, object], timeout: float) -> dict[str, object]:
    """POST a JSON body and return the JSON answer."""
    request = urllib.request.Request(  # noqa: S310 - loopback URL
        url, data=json.dumps(body).encode(), headers={"Content-Type": "application/json"}, method="POST"
    )
    with urllib.request.urlopen(request, timeout=timeout) as response:  # noqa: S310
        return json.load(response)


def open_session(mock: str, name: str) -> str:
    """Open an example session, at a hundredth of real time for the server's own sleeps, and return its base URL."""
    return str(post_json(f"{mock}/_mock/sessions", {"example": name, "timeScale": 0.01}, 10)["baseUrl"])


def dotnet(*args: str, env: dict[str, str] | None = None) -> subprocess.CompletedProcess[str]:
    """Run the dotnet CLI in the repo and capture its output."""
    return subprocess.run(  # noqa: S603, S607 - fixed arguments
        ["dotnet", *args],
        cwd=ROOT,
        capture_output=True,
        text=True,
        timeout=600,
        check=False,
        env={**os.environ, "DOTNET_NOLOGO": "1", "DOTNET_CLI_TELEMETRY_OPTOUT": "1", **(env or {})},
    )


def run_examples(mock: str, names: list[str], *, write: bool) -> int:
    """Run the examples and return the number that failed."""
    failures = 0
    for name in names:
        project = RUNNABLE[name]
        env = {"ALSOASKED_API_KEY": SANDBOX_KEY, "ALSOASKED_WEBHOOK_SIGNING_KEY": SIGNING_KEY}
        if name not in NO_SESSION:
            env["ALSOASKED_BASE_URL"] = open_session(mock, name)
        try:
            completed = dotnet(
                "run", "--project", f"examples/{project}", "-c", "Release", "--no-build", env=env
            )
        except subprocess.TimeoutExpired:
            failures += 1
            sys.stderr.write(f"FAIL {project}: timed out\n")
            continue
        expected = EXPECTED / f"{name}.txt"
        if completed.returncode != 0:
            failures += 1
            sys.stderr.write(f"FAIL {project}: exit {completed.returncode}\n{completed.stdout}{completed.stderr}\n")
        elif write:
            EXPECTED.mkdir(exist_ok=True)
            expected.write_text(completed.stdout, encoding="utf-8")
            sys.stdout.write(f"wrote {expected.relative_to(ROOT)}\n")
        elif not expected.exists() or expected.read_text(encoding="utf-8") != completed.stdout:
            failures += 1
            sys.stderr.write(f"FAIL {project}: output differs from {expected.relative_to(ROOT)}\n{completed.stdout}\n")
        else:
            sys.stdout.write(f"ok {project}\n")
    return failures


def free_port() -> int:
    """Return a free loopback port."""
    with socket.socket() as probe:
        probe.bind(("127.0.0.1", 0))
        return int(probe.getsockname()[1])


def run_handler_tests() -> int:
    """Run the handler's own tests, which sign events with WebhookSigner; return the number of failures."""
    result = dotnet("test", "--project", HANDLER_TESTS, "-c", "Release", "--no-build")
    if result.returncode != 0:
        sys.stderr.write(f"FAIL handler tests\n{result.stdout}{result.stderr}\n")
        return 1
    sys.stdout.write("ok handler tests\n")
    return 0


def run_handler(mock: str, *, overlimit: bool) -> int:
    """Start the ASP.NET Core handler, have the mock server deliver to it, and return the number of failures."""
    port = free_port()
    env = {
        **os.environ,
        "DOTNET_NOLOGO": "1",
        "DOTNET_CLI_TELEMETRY_OPTOUT": "1",
        "ASPNETCORE_URLS": f"http://127.0.0.1:{port}",
        "ALSOASKED_API_KEY": SANDBOX_KEY,
        "ALSOASKED_WEBHOOK_SIGNING_KEY": SIGNING_KEY,
    }
    process = subprocess.Popen(  # noqa: S603, S607 - fixed arguments
        ["dotnet", "run", "--project", f"examples/{HANDLER}", "-c", "Release", "--no-build", "--no-launch-profile"],
        cwd=ROOT,
        env=env,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        text=True,
        start_new_session=True,
    )
    queued: list[str] = []

    def read_output() -> None:
        assert process.stdout is not None  # noqa: S101
        for line in process.stdout:
            found = QUEUED.search(line)
            if found:
                queued.append(found.group(1))

    threading.Thread(target=read_output, daemon=True).start()
    failures = 0
    try:
        for _ in range(600):
            if process.poll() is not None:
                sys.stderr.write(f"FAIL handler: exited with {process.returncode}\n")
                return 1
            try:
                socket.create_connection(("127.0.0.1", port), timeout=0.2).close()
                break
            except OSError:
                time.sleep(0.1)
        else:
            sys.stderr.write("FAIL handler: nothing listened on its port\n")
            return 1
        kinds = {"large": lambda status: 200 <= status < 300} if overlimit else DELIVERIES
        for kind, accepts in kinds.items():
            spec: dict[str, object] = {
                "url": f"http://127.0.0.1:{port}/webhooks/alsoasked",
                "signingKey": SIGNING_KEY,
                "kind": kind,
                "environment": "sandbox",
                "timeout": 300,
            }
            if kind == "large":
                spec["bytes"] = OVER_LIMIT_BYTES
            status = int(post_json(f"{mock}/_mock/deliver", spec, 330)["status"])  # type: ignore[call-overload]
            if accepts(status):
                sys.stdout.write(f"ok handler {kind}: {status}\n")
            else:
                failures += 1
                sys.stderr.write(f"FAIL handler {kind}: answered {status}\n")
        # The log line follows the answer, so give it time, and any extra one (the other environment) time to show.
        deadline = time.monotonic() + 5
        while len(queued) < 1 and time.monotonic() < deadline:
            time.sleep(0.05)
        time.sleep(0.3)
        if len(queued) == 1:
            sys.stdout.write("ok handler queued 1 search\n")
        else:
            failures += 1
            sys.stderr.write(f"FAIL handler: queued {len(queued)} searches, expected 1 (the valid event only)\n")
    finally:
        os.killpg(process.pid, signal.SIGTERM)
        process.wait(timeout=30)
    return failures


def main() -> int:
    """Build, run and compare; return the process exit code."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("names", nargs="*", help="example names (default: every example)")
    parser.add_argument("--write", action="store_true", help="record the output as the expected files")
    parser.add_argument("--no-build", action="store_true", help="skip the build of examples/Examples.slnx")
    parser.add_argument("--overlimit", action="store_true", help="only deliver a body above Kestrel's default limit")
    arguments = parser.parse_args()
    if missing := missing_from_contract():
        sys.stderr.write(f"RUNNABLE lacks the contract's examples: {', '.join(missing)}\n")
        return 2
    unknown = [name for name in arguments.names if name not in RUNNABLE]
    if unknown:
        sys.stderr.write(f"no example called {', '.join(unknown)}\n")
        return 2
    if not arguments.no_build:
        built = dotnet("build", "examples/Examples.slnx", "-c", "Release")
        if built.returncode != 0:
            sys.stderr.write(f"FAIL build\n{built.stdout}{built.stderr}\n")
            return 1
    directory = Path(tempfile.mkdtemp(prefix="alsoasked-examples-"))
    server, mock = start_mock(directory)
    failures = 0
    ran = 0
    try:
        if arguments.overlimit:
            failures += run_handler(mock, overlimit=True)
        else:
            names = arguments.names or list(RUNNABLE)
            failures += run_examples(mock, names, write=arguments.write)
            ran = len(names)
            if not arguments.names and not arguments.write:
                failures += run_handler_tests()
                failures += run_handler(mock, overlimit=False)
    finally:
        server.terminate()
        shutil.rmtree(directory, ignore_errors=True)
    sys.stdout.write(f"{ran} examples run, {failures} failures\n")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())

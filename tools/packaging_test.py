"""Install the built AlsoAsked package into a clean consumer project and run the quickstart against a mock session.

Usage:
    python3 tools/packaging_test.py artifacts/package                    # the built .nupkg, from a local feed
    python3 tools/packaging_test.py --from-registry 1.0.0-beta.1         # the published package, from nuget.org

The consumer is a throwaway console project outside the repository (net10.0; with --framework net481, on Windows, a
.NET Framework 4.8.1 one that loads the package's netstandard2.0 asset). It has NuGet audit on, no repository props, no
lock file, no central package management, its own package folder so a cached copy never stands in for the file under
test). Its Program.cs is examples/core/Quickstart/Program.cs. The conformance mock server runs in `example` mode on
loopback and the consumer reaches it through ALSOASKED_BASE_URL; its output must equal examples/expected/quickstart.txt.
With --native-aot it is then published with Native AOT (warnings as errors) and the binary must print the same.
Also checks that both strong-named assemblies of a local package carry the public key token of AlsoAsked.snk.
The package's other contents are tools/check_package.py's. Needs Python 3.11 or later and the .NET SDK of global.json;
standard library only.
"""

from __future__ import annotations

import argparse
import hashlib
import os
import platform
import shutil
import subprocess
import sys
import tempfile
import time
import zipfile
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

import run_examples  # noqa: E402 - the mock server helpers

ROOT = run_examples.ROOT
REGISTRY_ATTEMPTS = 4
REGISTRY_WAIT_SECONDS = 10

PROJECT = """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>{framework}</TargetFramework>
    <LangVersion>latest</LangVersion>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <NuGetAudit>true</NuGetAudit>
    <NuGetAuditMode>all</NuGetAuditMode>
    <NuGetAuditLevel>low</NuGetAuditLevel>
    <WarningsAsErrors>$(WarningsAsErrors);NU1901;NU1902;NU1903;NU1904</WarningsAsErrors>
    <RestorePackagesPath>{packages}</RestorePackagesPath>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="AlsoAsked" Version="{version}" />
  </ItemGroup>
</Project>
"""

NUGET_CONFIG = """<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    {sources}
  </packageSources>
  <packageSourceMapping>
    {mapping}
  </packageSourceMapping>
</configuration>
"""

# AlsoAsked maps to the one source under test, everything else to nuget.org, so a lookalike can't stand in for it.
LOCAL_SOURCE = '<add key="under-test" value="{feed}" />\n    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />'
LOCAL_MAPPING = """<packageSource key="under-test">
      <package pattern="AlsoAsked" />
    </packageSource>
    <packageSource key="nuget.org">
      <package pattern="*" />
    </packageSource>"""

# From the registry the source under test is nuget.org itself. A second source with the same URL would be merged into
# the first, leaving the `*` mapping without a source, so the Native AOT toolchain packages couldn't restore.
REGISTRY_SOURCE = '<add key="nuget.org" value="https://api.nuget.org/v3/index.json" />'
REGISTRY_MAPPING = """<packageSource key="nuget.org">
      <package pattern="*" />
    </packageSource>"""


def public_key_token() -> str:
    """Return the public key token of AlsoAsked.snk: the last 8 bytes of the SHA-1 of the public key, reversed."""
    pair = (ROOT / "AlsoAsked.snk").read_bytes()
    # The key pair file is a CAPI PRIVATEKEYBLOB (an 8-byte blob header, "RSA2", the bit length, the exponent, the
    # modulus, then the private parts). The public key is the 12-byte strong-name header (RSA signature algorithm,
    # SHA-1, a 148-byte blob) and the public part of it: the PUBLICKEYBLOB header, "RSA1", bit length, exponent, modulus.
    header = bytes.fromhex("002400000480000094000000")
    public_blob = bytes.fromhex("0602000000240000") + b"RSA1" + pair[12 : 12 + 4 + 4 + 128]
    return hashlib.sha1(header + public_blob).digest()[-8:][::-1].hex()  # noqa: S324 - the strong-name algorithm


def check_tokens(nupkg: Path, work: Path) -> list[str]:
    """Return the problems with the strong-name tokens of the package's assemblies, read by a .NET tool."""
    expected = public_key_token()
    problems: list[str] = []
    inspect = work / "inspect"
    inspect.mkdir()
    (inspect / "inspect.csproj").write_text(
        '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType>'
        "<TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup></Project>\n",
        encoding="utf-8",
    )
    (inspect / "Program.cs").write_text(
        "using System.Reflection;\n"
        "foreach (var path in args)\n"
        "{\n"
        "    var name = AssemblyName.GetAssemblyName(path);\n"
        '    Console.WriteLine(path + " " + Convert.ToHexStringLower(name.GetPublicKeyToken() ?? []) + " " + name.Version);\n'
        "}\n",
        encoding="utf-8",
    )
    paths = []
    with zipfile.ZipFile(nupkg) as package:
        for asset in ("net10.0", "netstandard2.0"):
            target = work / asset / "AlsoAsked.dll"
            target.parent.mkdir()
            target.write_bytes(package.read(f"lib/{asset}/AlsoAsked.dll"))
            paths.append(str(target))
    completed = subprocess.run(  # noqa: S603, S607 - fixed arguments
        ["dotnet", "run", "--project", str(inspect), "-c", "Release", "--", *paths],
        capture_output=True,
        text=True,
        timeout=600,
        check=False,
        env=dotnet_env(),
    )
    if completed.returncode != 0:
        return [f"reading the assemblies failed:\n{completed.stdout}{completed.stderr}"]
    for line in completed.stdout.splitlines():
        path, token, version = line.split()
        asset = Path(path).parent.name
        if token != expected:
            problems.append(f"lib/{asset}/AlsoAsked.dll has public key token {token}, expected {expected}")
        if version != "1.0.0.0":
            problems.append(f"lib/{asset}/AlsoAsked.dll has assembly version {version}, expected 1.0.0.0")
    return problems


def dotnet_env(extra: dict[str, str] | None = None) -> dict[str, str]:
    """Return the environment for the dotnet CLI in the throwaway projects."""
    return {**os.environ, "DOTNET_NOLOGO": "1", "DOTNET_CLI_TELEMETRY_OPTOUT": "1", **(extra or {})}


def restore_consumer(consumer: Path, *, from_registry: bool) -> subprocess.CompletedProcess[str]:
    """Restore the consumer, retrying a few times for a registry that hasn't indexed the package yet."""
    attempts = REGISTRY_ATTEMPTS if from_registry else 1
    completed = None
    for attempt in range(attempts):
        completed = subprocess.run(  # noqa: S603, S607 - fixed arguments
            ["dotnet", "restore", str(consumer), "--force-evaluate"],
            capture_output=True,
            text=True,
            timeout=600,
            check=False,
            env=dotnet_env(),
        )
        if completed.returncode == 0:
            break
        if attempt + 1 < attempts:
            sys.stderr.write(f"restore failed, retrying in {REGISTRY_WAIT_SECONDS} s\n")
            time.sleep(REGISTRY_WAIT_SECONDS)
    assert completed is not None  # noqa: S101
    return completed


def runtime_identifier() -> str:
    """Return the .NET runtime identifier of this machine, for a Native AOT publish."""
    machine = platform.machine().lower()
    arch = "arm64" if machine in {"arm64", "aarch64"} else "x64"
    system = {"linux": "linux", "darwin": "osx", "win32": "win"}.get(sys.platform, "linux")
    return f"{system}-{arch}"


def publish_native(consumer: Path, url: str, expected: str) -> list[str]:
    """Publish the consumer with Native AOT, warnings as errors, then run it against a mock session."""
    rid = runtime_identifier()
    published = subprocess.run(  # noqa: S603, S607 - fixed arguments
        [
            "dotnet",
            "publish",
            str(consumer),
            "-c",
            "Release",
            "-r",
            rid,
            "-p:PublishAot=true",
            "-p:TreatWarningsAsErrors=true",
        ],
        capture_output=True,
        text=True,
        timeout=1200,
        check=False,
        env=dotnet_env(),
    )
    if published.returncode != 0:
        return [f"the Native AOT publish failed:\n{published.stdout}{published.stderr}"]
    suffix = ".exe" if rid.startswith("win") else ""
    binary = consumer / "bin" / "Release" / "net10.0" / rid / "publish" / f"consumer{suffix}"
    base = run_examples.open_session(url, "quickstart")
    completed = subprocess.run(  # noqa: S603 - the binary just published
        [str(binary)],
        capture_output=True,
        text=True,
        timeout=120,
        check=False,
        env=dotnet_env({"ALSOASKED_API_KEY": run_examples.SANDBOX_KEY, "ALSOASKED_BASE_URL": base}),
    )
    if completed.returncode != 0:
        return [f"the Native AOT binary exited {completed.returncode}:\n{completed.stdout}{completed.stderr}"]
    if completed.stdout != expected:
        return [f"the Native AOT binary's output differs from examples/expected/quickstart.txt:\n{completed.stdout}"]
    return []


def main(argv: list[str]) -> int:
    """Run the command line."""
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("directory", nargs="?", help="the directory holding the built AlsoAsked.<version>.nupkg")
    parser.add_argument(
        "--framework",
        default="net10.0",
        choices=["net10.0", "net481"],
        help="the consumer's target framework; net481 runs on Windows and gets the netstandard2.0 asset",
    )
    parser.add_argument("--from-registry", metavar="VERSION", help="restore this version from nuget.org instead")
    parser.add_argument(
        "--native-aot",
        action="store_true",
        help="also publish the net10.0 consumer with Native AOT and run it",
    )
    options = parser.parse_args(argv)
    if (options.directory is None) == (options.from_registry is None):
        parser.error("give a package directory or --from-registry VERSION, not both and not neither")
    nupkg: Path | None = None
    if options.directory is not None:
        found = sorted(Path(options.directory).resolve().glob("AlsoAsked.*.nupkg"))
        if len(found) != 1:
            sys.stderr.write(f"expected one AlsoAsked .nupkg in {options.directory}, found {len(found)}\n")
            return 1
        nupkg = found[0]
        version = nupkg.name[len("AlsoAsked.") : -len(".nupkg")]
    else:
        version = options.from_registry
    with tempfile.TemporaryDirectory(prefix="alsoasked-package-") as directory:
        work = Path(directory)
        problems = check_tokens(nupkg, work) if nupkg is not None and options.framework == "net10.0" else []
        consumer = work / "consumer"
        consumer.mkdir()
        (consumer / "consumer.csproj").write_text(
            PROJECT.format(
                version=version, packages=(work / "packages").as_posix(), framework=options.framework
            ), encoding="utf-8"
        )
        if nupkg is None:
            sources, mapping = REGISTRY_SOURCE, REGISTRY_MAPPING
        else:
            sources, mapping = LOCAL_SOURCE.format(feed=nupkg.parent.as_posix()), LOCAL_MAPPING
        (consumer / "nuget.config").write_text(
            NUGET_CONFIG.format(sources=sources, mapping=mapping), encoding="utf-8"
        )
        shutil.copy(ROOT / "global.json", work / "global.json")
        shutil.copy(ROOT / "examples" / "core" / "Quickstart" / "Program.cs", consumer / "Program.cs")
        restored = restore_consumer(consumer, from_registry=nupkg is None)
        if restored.returncode != 0:
            sys.stderr.write(f"restoring AlsoAsked {version} failed:\n{restored.stdout}{restored.stderr}\n")
            return 1
        mock, base = None, ""
        try:
            mock, url = run_examples.start_mock(work)
            base = run_examples.open_session(url, "quickstart")
            completed = subprocess.run(  # noqa: S603, S607 - fixed arguments
                ["dotnet", "run", "--project", str(consumer), "-c", "Release", "--no-restore"],
                capture_output=True,
                text=True,
                timeout=600,
                check=False,
                env=dotnet_env(
                    {
                        "ALSOASKED_API_KEY": run_examples.SANDBOX_KEY,
                        "ALSOASKED_BASE_URL": base,
                    }
                ),
            )
            expected = (ROOT / "examples" / "expected" / "quickstart.txt").read_text(encoding="utf-8")
            if (
                options.native_aot
                and options.framework == "net10.0"
                and completed.returncode == 0
                and completed.stdout == expected
            ):
                problems.extend(publish_native(consumer, url, expected))
        finally:
            if mock is not None:
                mock.kill()
                mock.wait()
        expected = (ROOT / "examples" / "expected" / "quickstart.txt").read_text(encoding="utf-8")
        if completed.returncode != 0:
            problems.append(f"the consumer exited {completed.returncode}:\n{completed.stdout}{completed.stderr}")
        elif completed.stdout != expected:
            problems.append(f"the consumer's output differs from examples/expected/quickstart.txt:\n{completed.stdout}")
    for problem in problems:
        sys.stderr.write(f"{problem}\n")
    sys.stdout.write(f"AlsoAsked {version}: {len(problems)} problems\n")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

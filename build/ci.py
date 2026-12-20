"""Build one universal ZIP and exercise those exact bytes in isolated desktop hosts."""
from __future__ import annotations

import argparse
import json
import os
from pathlib import Path
import platform
import subprocess
import sys
from tempfile import TemporaryDirectory
import zipfile

from .catalog import verify_catalog
from .package import DIST, PROJECT, archive_name, read_version, sha256, stage_archive, verify_assets

HOST_VERSION = '1.0.0-canary.20261220.43'
# Official Sylinko/Everywhere release digests. Verify before unpacking or loading the SDK references.
HOSTS = {
    'linux-x64': ('Linux-x64', 'tar.zst', '99fa4de6438bc69c39bd9d8938f8aa5ffbc3a008eb69a6ed196b383be120b17b'),
    'osx-arm64': ('macOS-arm64', 'pkg', 'eea21eaf3d4925c5e75d7ad6e82c4f250f52449fbae21b3db82078dee95465da'),
    'win-x64': ('Windows-x64', 'zip', 'a42055b09f98bc69479b06d668d5be83e71c06d7a6d1b9bec703b891052a34a8'),
}
PROOF = Path('tests/ContextInsight.Proof')


def runtime() -> str:
    os_name = {'darwin': 'osx', 'linux': 'linux', 'win32': 'win'}[sys.platform]
    arch = {'arm64': 'arm64', 'aarch64': 'arm64', 'x86_64': 'x64', 'amd64': 'x64'}[platform.machine().lower()]
    return f'{os_name}-{arch}'


def unpack_host(folder: Path, rid: str, archive: Path | None = None) -> Path:
    label, suffix, expected = HOSTS[rid]
    if archive is None:
        name = f'Everywhere-{label}-v{HOST_VERSION}.{suffix}'
        archive = folder / name
        url = f'https://github.com/Sylinko/Everywhere/releases/download/v{HOST_VERSION}/{name}'
        subprocess.run(['curl', '--proto', '=https', '--fail', '--location', '--silent', '--show-error',
                        '--retry', '3', '--retry-all-errors', '--connect-timeout', '20', '--max-time', '480',
                        '--output', str(archive), url], check=True)
    if sha256(archive) != expected:
        raise ValueError(f'Everywhere {rid} host archive checksum mismatch')
    root = folder / 'host'
    if suffix == 'pkg':
        subprocess.run(['pkgutil', '--expand-full', archive, root], check=True)
    elif suffix == 'zip':
        with zipfile.ZipFile(archive) as file:
            file.extractall(root)
    else:
        root.mkdir()
        subprocess.run(['tar', '--zstd', '-xf', archive, '-C', root], check=True)
    descriptor, = root.rglob('mod-host.json')
    info = json.loads(descriptor.read_bytes())
    if info['hostVersion'] != HOST_VERSION or info['runtimeIdentifier'] != rid:
        raise ValueError('Unexpected Everywhere host version or platform')
    return descriptor.parent


def local_host_version(host: Path) -> str:
    info = json.loads((host / 'mod-host.json').read_bytes())
    if info['runtimeIdentifier'] != runtime():
        raise ValueError('Everywhere host does not match the current platform')
    return info['hostVersion']


def run(host: Path, candidate: str | None) -> None:
    host_version = local_host_version(host)
    version = read_version()
    folder = DIST / version
    revision = subprocess.check_output(['git', 'rev-parse', 'HEAD'], text=True).strip()
    if os.getenv('GITHUB_SHA', revision) != revision:
        raise ValueError('Checkout does not match this workflow run')
    args = [f'-p:EverywhereHost={host.resolve()}', '-warnaserror', '--nologo']
    proof = PROOF / 'ContextInsight.Proof.csproj'
    subprocess.run(['dotnet', 'restore', proof, '--configfile', 'NuGet.Config', *args], check=True)
    if candidate is None:
        subprocess.run(['dotnet', 'build', PROJECT, '--no-restore', '-c', 'Release', '-t:EverywherePack', *args], check=True)
        path = Path('bin/Release/net11.0') / archive_name(version)
        timestamp = int(subprocess.check_output(['git', 'show', '-s', '--format=%ct', revision]))
        candidate = stage_archive(path, folder, version, revision, timestamp)
    package, _ = verify_assets(folder, version, revision, candidate)
    verify_catalog(package, version)
    subprocess.run(['dotnet', 'build', proof, '--no-restore', '-c', 'Debug', *args], check=True)
    env = dict(os.environ, CONTEXT_INSIGHT_PROOF_PACKAGE=str(package.resolve()))
    # Automation uses only synthetic conversations, never a developer's local data or optional mod overrides.
    for key in list(env):
        if key.startswith('CONTEXT_INSIGHT_') and key != 'CONTEXT_INSIGHT_PROOF_PACKAGE':
            del env[key]
    switches = ['--dashboard', '--integration', '--bundle']
    if sys.platform == 'win32':
        switches.append('--english')
    subprocess.run(['dotnet', PROOF / 'bin/Debug/net11.0/ContextInsight.Proof.dll', 'proof-out', *switches],
                   env=env, check=True)
    verify_assets(folder, version, revision, candidate)
    print(f'Verified {package.name} on {runtime()} with Everywhere {host_version} (SHA-256 {candidate})')
    if 'GITHUB_OUTPUT' in os.environ:
        with open(os.environ['GITHUB_OUTPUT'], 'a', encoding='utf-8') as output:
            print(f'digest={candidate}', file=output)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    source = parser.add_mutually_exclusive_group()
    source.add_argument('--host', type=Path, help='Use an existing host for local testing')
    source.add_argument('--archive', type=Path, help='Use an already downloaded official host archive')
    parser.add_argument('--verify', metavar='SHA256', help='Test the downloaded release candidate without repacking it')
    options = parser.parse_args()
    if options.host:
        run(options.host, options.verify)
        return
    with TemporaryDirectory(prefix='everywhere-') as folder:
        run(unpack_host(Path(folder), runtime(), options.archive), options.verify)


if __name__ == '__main__':
    main()

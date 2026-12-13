"""Validate the project identity and the exact files sent to GitHub Releases."""
from __future__ import annotations

from datetime import datetime, timezone
import hashlib
import json
from pathlib import Path
import re
import stat
import xml.etree.ElementTree as ET
from zipfile import ZIP_DEFLATED, ZIP_STORED, ZipFile, ZipInfo

PROJECT = Path('ContextInsight.csproj')
DIST = Path('artifacts/release')
MOD_ID = 'posyra.context-insight'
REPO = 'Posyra/context-insight'
VERSION = r'(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)'


def numbers(value: str) -> tuple[int, ...]:
    if not re.fullmatch(VERSION, value) or any(int(n) > 65534 for n in value.split('.')):
        raise ValueError(f'Expected a stable major.minor.patch version, got {value!r}')
    return tuple(map(int, value.split('.')))


def read_version(xml: bytes | None = None) -> str:
    project = ET.fromstring(PROJECT.read_bytes() if xml is None else xml)
    versions = project.findall('./PropertyGroup/Version')
    if len(versions) != 1 or project.findtext('./PropertyGroup/EverywhereModId') != MOD_ID:
        raise ValueError('Expected one project version and the registered mod ID')
    version = versions[0].text or ''
    numbers(version)
    return version


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open('rb') as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b''):
            digest.update(block)
    return digest.hexdigest()


def archive_name(version: str) -> str:
    numbers(version)
    return f'{MOD_ID}-{version}.zip'


def inspect_archive(path: Path, version: str, revision: str) -> str:
    """Reject wrappers, unexpected payloads, corrupt entries and stale build output."""
    if path.name != archive_name(version) or not re.fullmatch('[0-9a-f]{40}', revision):
        raise ValueError('Unexpected ZIP name or source revision')
    resources = {'Assets/Icon.svg', 'LICENSE', 'README.md', 'README.zh-Hans.md',
                 'docs/images/intro.png', 'docs/images/intro-dark.png'}
    resources.update(f'docs/images/{name}{locale}.png' for name in ('home', 'chat', 'requests', 'activity')
                     for locale in ('', '.zh-Hans'))
    assemblies = {'ContextInsight.dll', 'zh-Hans/ContextInsight.resources.dll'}
    expected = resources | assemblies | {'mod.json', 'ContextInsight.deps.json'}
    with ZipFile(path) as archive:
        entries = archive.infolist()
        if len(entries) != len(expected) or set(archive.namelist()) != expected:
            raise ValueError('Unexpected, missing or duplicate mod ZIP entries')
        if any(not 0 < item.file_size <= 16 * 1024 * 1024 or stat.S_ISLNK(item.external_attr >> 16)
               for item in entries) or archive.testzip() is not None:
            raise ValueError('Empty, oversized, linked or damaged mod ZIP entry')
        manifest = json.loads(archive.read('mod.json'))
        entry = manifest['entry']
        if (manifest['id'] != MOD_ID or manifest['version'] != version or manifest['author'] != 'Posyra'
                or entry['$type'] != 'universal' or entry['assembly'] != 'ContextInsight.dll'
                or entry['type'] != 'Posyra.ContextInsight.ContextInsightMod'
                or set(entry['assemblies']) != assemblies or entry['framework'] != 'net11.0'
                or manifest['repository']['url'] != f'https://github.com/{REPO}'):
            raise ValueError('Manifest identity, version or entry point mismatch')
        for name in assemblies:
            if f'{version}+{revision}'.encode() not in archive.read(name):
                raise ValueError(f'Assembly version or source revision mismatch in {name}')
    return sha256(path)


def stage_archive(source: Path, folder: Path, version: str, revision: str, timestamp: int) -> str:
    """Remove checkout timestamps and filesystem ordering before the candidate is tested."""
    inspect_archive(source, version, revision)
    folder.mkdir(exist_ok=True, parents=True)
    package = folder / source.name
    stamp = datetime.fromtimestamp(timestamp, timezone.utc).timetuple()[:6]
    with ZipFile(source) as original, ZipFile(package, 'w') as output:
        for name in sorted(original.namelist()):
            info = ZipInfo(name, stamp)
            info.create_system = 3
            info.external_attr = (stat.S_IFREG | 0o644) << 16
            method = ZIP_STORED if name.endswith('.png') else ZIP_DEFLATED
            output.writestr(info, original.read(name), compress_type=method, compresslevel=9)
    digest = sha256(package)
    package.with_suffix('.zip.sha256').write_bytes(checksum_line(package, digest))
    return digest


def verify_assets(folder: Path, version: str, revision: str, digest: str) -> tuple[Path, Path]:
    package = folder / archive_name(version)
    checksum = package.with_suffix('.zip.sha256')
    if set(folder.iterdir()) != {package, checksum} or any(p.is_symlink() for p in (package, checksum)):
        raise ValueError('Release directory must contain only the ZIP and its checksum')
    if inspect_archive(package, version, revision) != digest or checksum.read_bytes() != checksum_line(package, digest):
        raise ValueError('Release files differ from the tested build')
    return package, checksum


def checksum_line(path: Path, digest: str) -> bytes:
    return f'{digest}  {path.name}\n'.encode('ascii')

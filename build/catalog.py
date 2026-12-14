"""Exercise the SDK's real format-2 index writer on the final, normalized release ZIP."""
from __future__ import annotations

import json
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory
import xml.etree.ElementTree as ET
from zipfile import ZipFile

from .package import MOD_ID, PROJECT, sha256


def sdk_tool() -> Path:
    name, version = ET.parse(PROJECT).getroot().attrib['Sdk'].split('/')
    roots = json.loads(Path('obj/project.assets.json').read_bytes())['packageFolders']
    for root in roots:
        path = Path(root) / name.lower() / version / 'tools' / 'net11.0' / f'{name}.dll'
        if path.is_file():
            return path
    raise FileNotFoundError(f'Restore {name}/{version} before indexing')


def check_index(path: Path, package: Path, version: str, host_range: str) -> None:
    catalog = json.loads(path.read_bytes())
    mod, = catalog['mods']
    item, = mod['versions']
    if (catalog['format'] != 2 or mod['id'] != MOD_ID or mod['channels']['stable'] != version
            or item['version'] != version or item['entry']['hostVersion'] != host_range
            or not host_range.endswith(',2.0.0)') or item['artifact']['sha256'] != sha256(package)
            or item['artifact']['size'] != package.stat().st_size):
        raise ValueError('Format-2 catalog does not identify the tested release')
    if mod['icon'] != f'icons/{MOD_ID}.svg':
        raise ValueError('Missing external registry icon')
    icon = (path.parent / mod['icon']).read_bytes()
    with ZipFile(package) as bundle:
        if len(icon) > 32 * 1024 or icon != bundle.read('Assets/Icon.svg'):
            raise ValueError('Unexpected registry icon')
        for locale, file in [('en', 'README.md'), ('zh-hans', 'README.zh-Hans.md')]:
            if not mod['description'][locale].strip() or (path.parent / item['readme'][locale]).read_bytes() != bundle.read(file):
                raise ValueError(f'Missing or changed {locale} registry documentation')


def verify_catalog(package: Path, version: str) -> None:
    # This is a disposable compatibility probe, never a published or trusted source.
    with TemporaryDirectory(prefix='everywhere-index-') as temp:
        root = Path(temp)
        spec, index = root / 'spec.json', root / 'index.json'
        spec.write_text(json.dumps({'format': 2, 'id': 'posyra.validation', 'title': {'en': 'Compatibility check'},
                                    'packages': [{'path': str(package.resolve()), 'channels': ['stable']}]}), encoding='utf-8')
        subprocess.run(['dotnet', sdk_tool(), 'build-index', spec, index], check=True)
        check_index(index, package, version, ET.parse(PROJECT).findtext('./PropertyGroup/EverywhereHostVersion') or '')

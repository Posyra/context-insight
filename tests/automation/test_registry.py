import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from zipfile import ZipFile

from build.catalog import check_index
from build.package import MOD_ID, sha256


class RegistryTests(unittest.TestCase):
    def test_only_packager_signs_the_promoted_archive(self):
        workflow = Path('.github/workflows/release.yml').read_text(encoding='utf-8')
        build, later = workflow.split('\n  verify:\n', 1)
        for permission in ('contents: read', 'id-token: write', 'attestations: write'):
            self.assertIn(permission, build)
        for permission in ('id-token: write', 'attestations: write'):
            self.assertNotIn(permission, later)
        self.assertNotIn('uses: actions/attest', later)
        self.assertEqual(build.count('uses: actions/attest-build-provenance@'), 1)
        self.assertLess(build.index('python3 -m build.ci'), build.index('uses: actions/attest'))
        self.assertLess(build.index('uses: actions/attest'), build.index('uses: actions/upload-artifact'))
        self.assertIn('subject-path: artifacts/release/${{ steps.version.outputs.version }}/' + MOD_ID +
                      '-${{ steps.version.outputs.version }}.zip', build)
        self.assertIn('attestations: read', later)
        self.assertIn('--source-digest "$GITHUB_SHA"', later)
        self.assertIn('--deny-self-hosted-runners', later)

    def test_format_two_rejects_wrong_compatibility_or_replaced_bytes(self):
        with TemporaryDirectory() as temp:
            root = Path(temp)
            package = root / 'mod.zip'
            (root / 'icons').mkdir()
            icon = f'icons/{MOD_ID}.svg'
            (root / icon).write_bytes(b'icon')
            texts = {'en': 'README.md', 'zh-hans': 'README.zh-Hans.md'}
            with ZipFile(package, 'w') as bundle:
                bundle.writestr('Assets/Icon.svg', b'icon')
                for name in texts.values():
                    bundle.writestr(name, name.encode())
                    (root / name).write_bytes(name.encode())
            version, hosts = '1.2.3', '[1.0.0,2.0.0)'
            item = {'version': version, 'readme': texts, 'entry': {'hostVersion': hosts},
                    'artifact': {'size': package.stat().st_size, 'sha256': sha256(package)}}
            mod = {'id': MOD_ID, 'icon': icon, 'channels': {'stable': version}, 'versions': [item], 'description': texts}
            index = root / 'index.json'
            index.write_text(json.dumps({'format': 2, 'mods': [mod]}))
            check_index(index, package, version, hosts)
            with self.assertRaises(ValueError):
                check_index(index, package, version, '[1.0.0,2.0.0]')
            (root / icon).write_bytes(b'changed')
            with self.assertRaises(ValueError):
                check_index(index, package, version, hosts)
            package.write_bytes(b'changed')
            with self.assertRaises(ValueError):
                check_index(index, package, version, hosts)

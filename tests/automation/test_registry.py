import json
import re
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from zipfile import ZipFile

from build.catalog import check_index
from build.package import MOD_ID, sha256


class RegistryTests(unittest.TestCase):
    def test_local_host_reports_its_own_version(self):
        from build.ci import local_host_version, runtime
        with TemporaryDirectory() as folder:
            root = Path(folder)
            descriptor = root / 'mod-host.json'
            descriptor.write_text(json.dumps(dict(hostVersion='1.0.0-canary.20261214.40', runtimeIdentifier=runtime())))
            self.assertEqual(local_host_version(root), '1.0.0-canary.20261214.40')
            descriptor.write_text(json.dumps(dict(hostVersion='1.0.0', runtimeIdentifier='other-platform')))
            with self.assertRaises(ValueError):
                local_host_version(root)

    def test_workflow_actions_are_pinned_to_full_commits(self):
        workflow = Path('.github/workflows/release.yml').read_text(encoding='utf-8')
        actions = re.findall(r'^\s*(?:-\s*)?uses:\s+(\S+)', workflow, re.MULTILINE)
        self.assertTrue(actions)
        for action in actions:
            with self.subTest(action=action):
                self.assertRegex(action, r'^actions/[a-z0-9-]+@[0-9a-f]{40}$')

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
        self.assertIn('create-storage-record: false', build)
        self.assertIn('BUNDLE: ${{ steps.provenance.outputs.bundle-path }}', build)
        self.assertNotIn('artifact-metadata: write', workflow)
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

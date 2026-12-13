import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
from zipfile import ZipFile

from build.ci import unpack_host
from build.package import (MOD_ID, REPO, archive_name, checksum_line, inspect_archive,
                           numbers, read_version, sha256, stage_archive, verify_assets)


class PackageTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.folder = Path(folder.name)
        self.revision = 'a' * 40
        self.version = '2.10.4'
        self.path = self.folder / archive_name(self.version)
        assemblies = ['ContextInsight.dll', 'zh-Hans/ContextInsight.resources.dll']
        self.manifest = {
            'id': MOD_ID, 'author': 'Posyra', 'version': self.version,
            'repository': {'url': f'https://github.com/{REPO}'},
            'entry': {'$type': 'universal', 'assembly': assemblies[0], 'assemblies': assemblies,
                      'type': 'Posyra.ContextInsight.ContextInsightMod', 'framework': 'net11.0'},
        }
        self.files = {name: f'{self.version}+{self.revision}' for name in assemblies}
        self.files.update({name: 'content' for name in [
            'LICENSE', 'ContextInsight.deps.json', 'Assets/Icon.svg', 'README.md', 'README.zh-Hans.md',
            'docs/images/intro.png', 'docs/images/intro-dark.png',
        ]})
        for image in ('home', 'chat', 'activity', 'requests'):
            self.files[f'docs/images/{image}.png'] = 'en'
            self.files[f'docs/images/{image}.zh-Hans.png'] = 'zh'

    def stage(self):
        with ZipFile(self.path, 'w') as archive:
            archive.writestr('mod.json', json.dumps(self.manifest))
            for name, data in self.files.items():
                archive.writestr(name, data)
        digest = sha256(self.path)
        self.path.with_suffix('.zip.sha256').write_bytes(checksum_line(self.path, digest))
        return digest

    def test_release_pair(self):
        digest = self.stage()
        package, checksum = verify_assets(self.folder, self.version, self.revision, digest)
        self.assertEqual(package, self.path)
        self.assertEqual(checksum.read_text(), f'{digest}  posyra.context-insight-2.10.4.zip\n')
        checksum.write_text('unexpected content')
        with self.assertRaisesRegex(ValueError, 'differ'):
            verify_assets(self.folder, self.version, self.revision, digest)

    def test_reproducible_archive_preserves_every_member(self):
        self.stage()
        folder = self.folder / 'candidate'
        first = stage_archive(self.path, folder, self.version, self.revision, 1700000000)
        self.files = dict(reversed(self.files.items()))
        self.stage()
        second = stage_archive(self.path, folder, self.version, self.revision, 1700000000)
        self.assertEqual(first, second)
        package, _ = verify_assets(folder, self.version, self.revision, first)
        with ZipFile(self.path) as original, ZipFile(package) as candidate:
            self.assertEqual(sorted(original.namelist()), candidate.namelist())
            for name in original.namelist():
                self.assertEqual(original.read(name), candidate.read(name))

    def test_replaced_archive_cannot_rewrite_its_own_hash(self):
        digest = self.stage()
        self.files['LICENSE'] = 'different data'
        self.stage()
        with self.assertRaisesRegex(ValueError, 'differ'):
            verify_assets(self.folder, self.version, self.revision, digest)

    def test_reject_extra_or_missing_files(self):
        self.files['../settings.json'] = 'extra'
        self.stage()
        with self.assertRaisesRegex(ValueError, 'entries'):
            inspect_archive(self.path, self.version, self.revision)
        del self.files['../settings.json'], self.files['docs/images/chat.zh-Hans.png']
        self.stage()
        with self.assertRaisesRegex(ValueError, 'entries'):
            inspect_archive(self.path, self.version, self.revision)

    def test_reject_stale_revision_or_version(self):
        self.stage()
        with self.assertRaisesRegex(ValueError, 'revision mismatch'):
            inspect_archive(self.path, self.version, 'b' * 40)
        self.manifest['version'] = '2.10.3'
        self.stage()
        with self.assertRaisesRegex(ValueError, 'Manifest'):
            inspect_archive(self.path, self.version, self.revision)

    def test_untrusted_download_not_extracted(self):
        self.path.write_bytes(b'invalid')
        with patch('build.ci.subprocess.run') as process, self.assertRaisesRegex(ValueError, 'checksum'):
            unpack_host(self.folder, 'linux-x64', self.path)
        process.assert_not_called()

    def test_versions_are_stable_and_unambiguous(self):
        self.assertGreater(numbers('2.10.0'), numbers('2.9.9'))
        for text in ('2', '1.2.3.4', '0.2.0-rc.1', '01.2.3', '2.0.0+foo', '2.0.0\n', '1.65535.0'):
            with self.subTest(text=text), self.assertRaises(ValueError):
                numbers(text)
        xml = (f'<Project><PropertyGroup><EverywhereModId>{MOD_ID}</EverywhereModId>'
               '<Version>1.0.0</Version><Version>1.0.1</Version></PropertyGroup></Project>')
        with self.assertRaisesRegex(ValueError, 'one project version'):
            read_version(xml.encode())

from copy import deepcopy
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from build.package import archive_name, checksum_line, sha256
from build.publish import publish, release_notes


class PublishTests(unittest.TestCase):
    """An in-memory GitHub draft lets us test failures without creating tags or sending data."""

    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.version = '1.2.3'
        self.sha = 'a' * 40
        package = Path(tmp.name) / archive_name(self.version)
        package.write_bytes(b'proof')
        self.digest = sha256(package)
        checksum = package.with_suffix('.zip.sha256')
        checksum.write_bytes(checksum_line(package, self.digest))
        self.files = package, checksum
        self.operations = []
        self.release = self.ref = self.latest = None
        self.interrupt = False
        self.remote_mismatch = False
        self.edit_on_upload = False
        for name, replacement in [('api', self.api), ('previous_tag', lambda _: 'v1.2.2'),
                                  ('CHANGELOG', Path(tmp.name) / 'CHANGELOG.md'),
                                  ('release_changes', lambda _: '### 修复\n\n- 处理跨平台换行。')]:
            stub = patch('build.publish.' + name, replacement)
            stub.start()
            self.addCleanup(stub.stop)

    def api(self, method, endpoint, data=None, *, optional=False):
        if method != 'GET':
            self.operations.append((method, endpoint))
        if endpoint.startswith('git/ref/tags/'):
            self.assertTrue(optional or self.ref is not None)
            return None if self.ref is None else {'object': {'type': 'commit', 'sha': self.ref}}
        if endpoint == 'releases/latest':
            return self.latest
        if endpoint.startswith('releases?'):
            return [deepcopy(self.release)] if self.release else []
        if endpoint == 'releases':
            self.assertTrue(data['draft'])
            self.release = dict(data, id=101, author={'login': 'github-actions[bot]'}, assets=[],
                                html_url='https://github.com/Posyra/context-insight/releases/tag/v1.2.3')
        elif endpoint.startswith('releases/101/assets?name='):
            self.assertTrue(self.release['draft'])
            self.assertTrue(endpoint.endswith(data.name))
            if self.edit_on_upload:
                self.release['body'] = 'Modified after staging'
            if self.interrupt and data == self.files[1]:
                raise OSError('Simulated interrupted upload')
            self.release['assets'].append({'name': data.name, 'size': data.stat().st_size, 'state': 'uploaded',
                                           'digest': 'sha256:' + ('0' * 64 if self.remote_mismatch else sha256(data))})
        elif method == 'DELETE' and endpoint == 'releases/assets/22':
            self.release['assets'] = [a for a in self.release['assets'] if a.get('id') != 22]
        elif method == 'PATCH' and endpoint == 'releases/101':
            self.assertTrue(self.release['draft'])
            self.assertEqual(len(self.release['assets']), 2)
            self.assertEqual(data, {'draft': False, 'prerelease': False, 'make_latest': 'true'})
            self.ref = self.sha
            self.release.update(data)
        elif method != 'GET' or endpoint != 'releases/101':
            self.fail(f'Unexpected API call: {method} {endpoint}')
        return deepcopy(self.release)

    def publish(self):
        return publish(self.version, self.sha, self.digest, self.files)

    def test_draft_then_verified_assets_then_publication(self):
        self.assertTrue(self.publish().endswith('/tag/v1.2.3'))
        self.assertEqual([m for m, _ in self.operations], ['POST', 'POST', 'POST', 'PATCH'])
        self.assertEqual(self.release['target_commitish'], self.sha)
        self.assertIn('v1.2.2...v1.2.3', self.release['body'])
        self.assertIn('/download/v1.2.3/posyra.context-insight-1.2.3.zip', self.release['body'])
        self.assertIn(self.digest, self.release['body'])
        self.assertIn(f'--source-ref refs/heads/main --source-digest {self.sha}', self.release['body'])
        self.assertIn('--deny-self-hosted-runners', self.release['body'])
        self.operations.clear()
        self.publish()
        self.assertFalse(self.operations)

    def test_mismatched_digest_keeps_draft_private(self):
        self.remote_mismatch = True
        with self.assertRaisesRegex(ValueError, 'differs'):
            self.publish()
        self.assertTrue(self.release['draft'])
        self.assertIsNone(self.ref)

    def test_interrupted_upload_resumes_owned_draft_only(self):
        self.interrupt = True
        with self.assertRaises(OSError):
            self.publish()
        self.interrupt = False
        self.release['assets'].append({'state': 'starter', 'size': 0, 'id': 22, 'name': self.files[1].name})
        self.operations.clear()
        self.release['author']['login'] = 'maintainer'
        with self.assertRaisesRegex(ValueError, 'different draft'):
            self.publish()
        self.assertFalse(self.operations)
        self.release['author']['login'] = 'github-actions[bot]'
        self.publish()
        self.assertEqual([m for m, _ in self.operations], ['DELETE', 'POST', 'PATCH'])

    def test_edited_draft_is_not_published(self):
        self.edit_on_upload = True
        with self.assertRaisesRegex(ValueError, 'different draft'):
            self.publish()
        self.assertTrue(self.release['draft'])
        self.assertIsNone(self.ref)

    def test_foreign_tag_and_newer_release_are_never_replaced(self):
        self.ref = 'b' * 40
        with self.assertRaisesRegex(ValueError, 'existing tag'):
            self.publish()
        self.ref = None
        self.latest = {'tag_name': 'v1.10.0'}
        with self.assertRaisesRegex(ValueError, 'older release'):
            self.publish()
        self.assertFalse(self.operations)

    def test_first_release_uses_only_its_own_notes(self):
        with patch('build.publish.changelog_section', return_value='### 新增功能\n\n- 主页。'):
            notes = release_notes(self.version, self.sha, self.digest, None)
        self.assertIn('主页。', notes)
        self.assertNotIn('跨平台换行', notes)
        self.assertIn('/commits/v1.2.3', notes)
        self.assertNotIn('/compare/', notes)

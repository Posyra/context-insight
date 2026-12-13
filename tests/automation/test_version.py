from contextlib import redirect_stdout
import io
import os
from pathlib import Path
import tempfile
import unittest

from build.package import MOD_ID, PROJECT, REPO, read_version
from build.version import (CHANGELOG, bump, changelog_section, git, next_version,
                           previous_tag, release_changes, should_publish)


class VersionTests(unittest.TestCase):
    def setUp(self):
        workspace = tempfile.TemporaryDirectory()
        self.addCleanup(workspace.cleanup)
        self.addCleanup(os.chdir, Path.cwd())
        os.chdir(workspace.name)
        git('init', '-q', '-b', 'main')
        git('config', 'user.name', 'Posyra')
        git('config', 'user.email', 'test@example.com')
        git('config', 'commit.gpgsign', 'false')
        PROJECT.write_text(f'<Project><PropertyGroup><EverywhereModId>{MOD_ID}</EverywhereModId>'
                           '<Version>1.9.3</Version></PropertyGroup></Project>\n', encoding='utf-8')
        self.commit('✨ feat(home): 旧版主页')
        git('tag', 'v1.9.3')
        self.base = git('rev-parse', 'HEAD')

    def commit(self, subject):
        git('add', '--', str(PROJECT))
        if CHANGELOG.exists():
            git('add', '--', str(CHANGELOG))
        git('commit', '-q', '--allow-empty', '-m', subject)

    def test_bump_and_group_changes_since_last_release(self):
        self.commit('🐛 fix(chat): 处理附件与图片')
        self.commit('✨ feat(chart): 新增工具筛选')
        self.commit('🔒 security(ui): 隐藏内容 <tag> @example [link](url)')
        self.commit('✨ feat(api)!: 更改读取接口')
        with redirect_stdout(io.StringIO()):
            bump('minor', None)
        self.assertEqual(read_version(), '1.10.0')
        changes = changelog_section(CHANGELOG.read_text(encoding='utf-8'), '1.10.0')
        self.assertNotIn('旧版主页', changes)
        self.assertNotIn('@example', changes)
        self.assertNotIn('[link]', changes)
        self.assertIn('&lt;tag&gt;', changes)
        self.assertIn('### 安全与隐私', changes)
        self.assertIn('### 问题修复', changes)
        self.assertTrue(changes.startswith('### 不兼容变更'))
        self.assertEqual(changes.count('/commit/'), 4)
        with self.assertRaisesRegex(ValueError, 'pending edits'):
            bump('patch', None)
        self.commit('🚀 deploy(release): 发布 v1.10.0')
        git('tag', 'v1.10.0')
        self.commit('⚡ perf(stats): 合并读取')
        self.assertEqual(previous_tag('2.0.0'), 'v1.10.0')
        with redirect_stdout(io.StringIO()):
            bump('major', None)
        log = CHANGELOG.read_text(encoding='utf-8')
        self.assertEqual(changelog_section(log, '1.10.0'), changes)
        self.assertIn('合并读取', changelog_section(log, '2.0.0'))
        self.assertNotIn('处理附件', changelog_section(log, '2.0.0'))

    def test_curated_notes_and_version_atomicity(self):
        notes = Path('notes.md')
        notes.write_text('### 首个版本\n\n- 演示。', encoding='utf-8')
        with redirect_stdout(io.StringIO()):
            bump('1.9.9', notes)
        self.assertEqual(read_version(), '1.9.9')
        self.assertEqual(changelog_section(CHANGELOG.read_text(encoding='utf-8'), '1.9.9'), notes.read_text(encoding='utf-8'))
        self.assertEqual(next_version('1.9.9', 'patch'), '1.9.10')
        with self.assertRaises(ValueError):
            next_version('1.10.0', '1.9.9')

    def test_skips_non_release_events(self):
        for event, ref, repo, body in [
            ('pull_request', 'refs/heads/main', REPO, {}),
            ('push', 'refs/heads/main', REPO, {'forced': True}),
            ('push', 'refs/heads/main', REPO, {'created': True}),
            ('push', 'refs/heads/review', REPO, {}),
            ('push', 'refs/heads/main', 'fork/context-insight', {}),
            ('workflow_dispatch', 'refs/heads/main', REPO, {'inputs': {'publish': 'false'}}),
            ('workflow_dispatch', 'refs/tags/v1.9.4', REPO, {'inputs': {'publish': 'true'}}),
        ]:
            with self.subTest(event=event, ref=ref, body=body):
                self.assertFalse(should_publish('1.9.4', event, ref, repo, body))
        self.assertTrue(should_publish('1.9.4', 'workflow_dispatch', 'refs/heads/main', REPO, {'inputs': {'publish': 'true'}}))

    def test_uses_pre_push_tree_across_multiple_commits(self):
        def eligible(version):
            return should_publish(version, 'push', 'refs/heads/main', REPO, {'before': self.base})
        self.assertFalse(eligible('1.9.3'))
        with self.assertRaises(ValueError):
            eligible('1.9.1')
        with redirect_stdout(io.StringIO()):
            bump('patch', None)
        self.commit('🚀 deploy(release): 发布 v1.9.4')
        self.commit('📝 docs(readme): 更新下载链接')
        self.assertTrue(eligible(read_version()))
        self.assertNotIn('发布 v1.9.4', release_changes('v1.9.3'))

    def test_reject_missing_or_invalid_base_and_duplicate_entries(self):
        for before in ['0' * 40, '--help']:
            with self.assertRaises(ValueError):
                should_publish('1.9.4', 'push', 'refs/heads/main', REPO, {'before': before})
        with self.assertRaises(ValueError):
            changelog_section('## [1.9.3] - 2026-12-14\n' * 2, '1.9.3')

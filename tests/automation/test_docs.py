"""The two public guides and the offline gallery must ship coherent, local assets."""
from pathlib import Path
import re
import unittest
import xml.etree.ElementTree as ET

from build.ci import HOST_VERSION
from build.examples import ROOT, scenes, size


class DocumentationTests(unittest.TestCase):
    def test_production_and_proof_target_the_same_host_and_chat_api(self):
        for path in ('ContextInsight.csproj', 'tests/ContextInsight.Proof/ContextInsight.Proof.csproj'):
            with self.subTest(path=path):
                project = ET.parse(ROOT / path)
                self.assertEqual(project.findtext('.//EverywhereHostVersion'), f'[{HOST_VERSION},2.0.0)')
                api, = project.findall('.//EverywhereModDependency[@Include="everywhere.api"]')
                self.assertEqual(api.get('Version'), '[1.2.0,2.0.0-0)')
                self.assertNotEqual(api.get('Optional', 'false').lower(), 'true')

    def test_api_rollout(self):
        for folder in (ROOT, ROOT / 'docs/mod'):
            for suffix in ('', '.zh-Hans'):
                guide = (folder / f'README{suffix}.md').read_text(encoding='utf-8')
                for term in ('1.0.0-canary.20261231.46', '`everywhere.api` 1.2', 'Canary 42', 'Canary 44',
                             '1.5.0', '1.6.0', '1.8.0', '1.4.0', '草稿' if suffix else 'draft'):
                    self.assertIn(term, guide)

    def test_companion_docs(self):
        for suffix in ('', '.zh-Hans'):
            public = (ROOT / f'README{suffix}.md').read_text(encoding='utf-8')
            bundled = (ROOT / f'docs/mod/README{suffix}.md').read_text(encoding='utf-8')
            image = f'docs/examples/chatlet{suffix}.png'
            self.assertIn(image, public)
            attachment = f'docs/examples/usage-attachment{suffix}.png'
            self.assertIn(attachment, public)
            self.assertGreater(min(size(ROOT / attachment)), 480)
            self.assertIn('https://github.com/Posyra/chatlet', public)
            for guide in (public, bundled):
                for term in ('1.2', '1.5', 'everywhere.api', '1.0.0-canary.20261231.46', '`+`'):
                    self.assertIn(term, guide)
            self.assertIn('遥测' if suffix else 'telemetry', bundled)
            self.assertGreater(min(size(ROOT / image)), 480)

    def test_activity_references(self):
        for suffix, route in (('', 'Activity → References'), ('.zh-Hans', '活动 → 引用')):
            for folder in (ROOT, ROOT / 'docs/mod'):
                guide = (folder / f'README{suffix}.md').read_text(encoding='utf-8')
                self.assertIn(route, guide)
                self.assertIn('MCP', guide)
            self.assertIn('SKILL.md', (ROOT / f'README{suffix}.md').read_text(encoding='utf-8'))

    def test_language_pairs_and_covers(self):
        day = size(ROOT / 'docs/images/intro.png')
        self.assertEqual(day, size(ROOT / 'docs/images/intro-dark.png'))
        self.assertEqual(day[0], day[1] * 3)
        self.assertIn('Everywhere', ET.parse(ROOT / 'Assets/Icon.svg').getroot().get('aria-label'))
        self.assertEqual(len({dest for _, dest in scenes()}), 25)
        for _, dest in scenes():
            name = f'docs/{dest}.png'
            with self.subTest(asset=name):
                zh = '.zh-Hans' in dest
                doc = 'README.zh-Hans.md' if zh else 'README.md'
                self.assertIn(name, (ROOT / doc).read_text(encoding='utf-8'))
                self.assertGreaterEqual(min(size(ROOT / name)), 420)

    def test_local_references_and_compatibility(self):
        project = ET.parse(ROOT / 'ContextInsight.csproj')
        versions = project.findtext('.//EverywhereHostVersion')
        self.assertTrue(versions.endswith(',2.0.0)'))
        for filename in ['README.md', 'README.zh-Hans.md', 'docs/artwork.md', 'docs/releasing.md']:
            path = ROOT / filename
            doc = path.read_text(encoding='utf-8')
            self.assertNotIn('Every' + 'Where', doc)
            if filename.startswith('README'):
                self.assertIn('>=' + versions[1:].split(',')[0], doc)
                self.assertIn('<2.0.0', doc)
                self.assertIn('Everywhere', doc)
                self.assertIn('describe_context', doc)
            for link in re.findall(r'\]\(([^)]+)\)', doc) + re.findall('src(?:set)?="(.*?)"', doc):
                if link.startswith(('https://', '#')):
                    continue
                with self.subTest(file=filename, link=link):
                    name = (path.parent / link.split('#')[0]).resolve()
                    self.assertTrue(name.is_relative_to(ROOT) and name.is_file())

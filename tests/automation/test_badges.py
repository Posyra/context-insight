"""The public launch pages must resolve this package in both GitHub color schemes."""
import html
from pathlib import Path
import re
import unittest
from urllib.parse import parse_qs, urlsplit
import xml.etree.ElementTree as ET


class LaunchPages(unittest.TestCase):
    def test_official_launch_pages(self):
        project = ET.parse(next(Path('.').glob('*.csproj')))
        mod = project.findtext('.//EverywhereModId')
        source = 'https://raw.githubusercontent.com/Posyra/chatlet/mod-source/index.json'
        self.assertIn(project.findtext('.//EverywhereModCategory'), {'utilities', 'tools'})
        self.assertLessEqual(Path(project.findtext('.//EverywhereModIcon')).stat().st_size, 32 * 1024)
        for suffix, lang in [('', 'en'), ('.zh-Hans', 'zh')]:
            doc = html.unescape(Path('README' + suffix + '.md').read_text(encoding='utf-8'))
            links = [urlsplit(link) for link in re.findall(r'https://everywhere\.sylinko\.com/[^\s"<>\)]+', doc)]
            badge = re.search(r'<a href="(https://everywhere\.sylinko\.com/mods/install/[^"<>]+)">', doc)
            self.assertIsNotNone(badge)
            self.assertEqual(badge.group(1), f'https://everywhere.sylinko.com/mods/install/{mod}')
            self.assertTrue(any(l.path == '/mods/open/' + mod and not l.query for l in links))
            for action in ('open', 'install'):
                page = '/mods/' + action + '/' + mod
                self.assertTrue(any(l.path == page and parse_qs(l.query) == {'sourceUrl': [source]} for l in links))
            self.assertTrue(any(l.path == '/mods/add-source' and parse_qs(l.query) == {'url': [source], 'id': ['posyra.mods']} for l in links))
            self.assertTrue(any(l.path == '/mods/install/' + mod and not l.query for l in links))
            for name in ('mod', 'source'):
                for theme in ('dark', 'light'):
                    self.assertTrue(any(l.path == f'/badges/{name}.svg' and parse_qs(l.query) == {'theme': [theme], 'lang': [lang]} for l in links))
            self.assertNotIn('sylinko-everywhere://', doc)

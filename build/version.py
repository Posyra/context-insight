"""Prepare a single version commit and derive the release decision from the pushed tree."""
from __future__ import annotations

import argparse
from datetime import datetime, timedelta, timezone
import html
import json
import os
from pathlib import Path
import re
import subprocess

from .package import PROJECT, REPO, VERSION, numbers, read_version

CHANGELOG = Path('CHANGELOG.md')
CATEGORIES = {
    'feat': '新增功能', 'fix': '问题修复', 'security': '安全与隐私', 'perf': '性能优化',
    'style': '界面与体验', 'docs': '文档', 'refactor': '内部改进', 'test': '测试',
    'build': '构建与发布', 'ci': '构建与发布', 'deploy': '构建与发布', 'chore': '维护',
}
COMMIT = re.compile(r'^(?:[^\w\s]+\s+)?([a-z]+)(?:\(([^()]+)\))?(!?):\s*(.+)$')
HEADER = re.compile(rf'^## \[?v?({VERSION})\]? - \d{{4}}-\d{{2}}-\d{{2}}$', re.M)


def git(*args: str) -> str:
    return subprocess.check_output(['git', *args], encoding='utf-8').strip()


def next_version(current: str, requested: str) -> str:
    previous = numbers(current)
    if requested in ('major', 'minor', 'patch'):
        index = ('major', 'minor', 'patch').index(requested)
        requested = '.'.join(map(str, previous[:index] + (previous[index] + 1,) + (0,) * (2 - index)))
    if numbers(requested) <= previous:
        raise ValueError('A production version must increase')
    return requested


def previous_tag(version: str) -> str | None:
    tags = git('tag', '--merged', 'HEAD', '--list', 'v*').splitlines()
    eligible = [tag for tag in tags if re.fullmatch('v' + VERSION, tag) and numbers(tag[1:]) < numbers(version)]
    return max(eligible, key=lambda tag: numbers(tag[1:]), default=None)


def release_changes(previous: str | None) -> str:
    """Turn commit subjects into grouped Markdown without copying arbitrary commit bodies."""
    history = git('log', '--no-merges', '--reverse', '--format=%H%x09%s',
                  f'{previous}..HEAD' if previous else 'HEAD')
    groups: dict[str, list[str]] = {}
    for line in history.split('\n'):
        revision, _, subject = line.partition('\t')
        if not subject:
            continue
        match = COMMIT.fullmatch(subject)
        if match:
            kind, scope, breaking, subject = match.groups()
            if scope == 'release' and kind in ('deploy', 'chore'):
                continue
            category = '不兼容变更' if breaking else CATEGORIES.get(kind, '其他变更')
        else:
            category = '其他变更'
        text = html.escape(subject, quote=False).replace('@', '@\u200b')
        text = re.sub(r'([\\`*_\[\]~])', r'\\\1', text)
        link = f'[`{revision[:7]}`](https://github.com/{REPO}/commit/{revision})'
        groups.setdefault(category, []).append(f'- {text} {link}')
    sections = []
    for heading in dict.fromkeys(['不兼容变更', *CATEGORIES.values(), '其他变更']):
        if heading in groups:
            sections.append(f'### {heading}\n\n' + '\n'.join(groups[heading]))
    return '\n\n'.join(sections) or '### 维护\n\n- 更新发布版本和安装包。'


def changelog_section(text: str, version: str) -> str | None:
    matches = [m for m in HEADER.finditer(text) if m[1] == version]
    if not matches:
        return None
    if len(matches) != 1:
        raise ValueError('Duplicate version in CHANGELOG.md')
    section = re.split(r'^## ', text[matches[0].end():], maxsplit=1, flags=re.M)[0].strip()
    if not section:
        raise ValueError('Empty changelog entry')
    return section


def bump(requested: str, notes: Path | None) -> None:
    if git('status', '--porcelain', '--', str(PROJECT), str(CHANGELOG)):
        raise ValueError('Commit or set aside pending edits to the version and changelog first')
    current = read_version()
    version = next_version(current, requested)
    if git('tag', '--list', f'v{version}'):
        raise ValueError('A tag already exists for this version')
    content = CHANGELOG.read_text(encoding='utf-8') if CHANGELOG.exists() else '# 更新日志 / Changelog\n'
    if changelog_section(content, version) is not None:
        raise ValueError('Version is already documented')
    entries = notes.read_text(encoding='utf-8').strip() if notes else release_changes(previous_tag(version))
    if not entries or re.search('^#{1,2} ', entries, re.M):
        raise ValueError('Use a nonempty release summary with level-three headings or plain text')
    date = datetime.now(timezone(timedelta(hours=8))).date().isoformat()
    first = HEADER.search(content)
    index = first.start() if first else len(content)
    updated = (f'{content[:index].rstrip()}\n\n## [{version}] - {date}\n\n{entries}\n\n'
               + content[index:]).rstrip() + '\n'
    xml = PROJECT.read_bytes().replace(f'<Version>{current}</Version>'.encode(), f'<Version>{version}</Version>'.encode())
    if read_version(xml) != version or changelog_section(updated, version) != entries:
        raise ValueError('Version or changelog could not be updated unambiguously')
    CHANGELOG.write_text(updated, encoding='utf-8', newline='\n')
    PROJECT.write_bytes(xml)
    print(f'{current} -> {version}. Review and commit {PROJECT} and {CHANGELOG} together.')


def should_publish(version: str, event: str, ref: str, repository: str, payload: dict) -> bool:
    if repository != REPO or ref != 'refs/heads/main':
        return False
    if event == 'workflow_dispatch':
        return payload.get('inputs', {}).get('publish') == 'true'
    if event != 'push' or payload.get('forced') or payload.get('created') or payload.get('deleted'):
        return False
    before = payload['before']
    if not re.fullmatch('[a-f0-9]{40}', before) or before == '0' * 40:
        raise ValueError('A valid previous main revision is required')
    previous = read_version(subprocess.check_output(['git', 'show', f'{before}:{PROJECT}']))
    if previous == version:
        return False
    next_version(previous, version)
    return True


def plan() -> None:
    version = read_version()
    event = json.loads(Path(os.environ['GITHUB_EVENT_PATH']).read_bytes())
    publish = should_publish(version, os.environ['GITHUB_EVENT_NAME'], os.environ['GITHUB_REF'],
                             os.environ['GITHUB_REPOSITORY'], event)
    with open(os.environ['GITHUB_OUTPUT'], 'a', encoding='utf-8') as output:
        print(f'version={version}\npublish={str(publish).lower()}', file=output)
    print(f'v{version}: ' + ('test and publish' if publish else 'test only'))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest='command', required=True)
    commands.add_parser('plan', help='Determine release eligibility in GitHub Actions')
    prepare = commands.add_parser('bump', help='Update project and changelog together')
    prepare.add_argument('version', help='major, minor, patch or a higher X.Y.Z')
    prepare.add_argument('--notes', type=Path, help='Optional curated Markdown instead of grouped commit subjects')
    arguments = parser.parse_args()
    if arguments.command == 'plan':
        plan()
    else:
        bump(arguments.version, arguments.notes)

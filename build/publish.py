"""Publish only a verified main-branch build. Never replace a public release or move a tag."""
from __future__ import annotations

import argparse
from http.client import HTTPSConnection
import json
import os
from pathlib import Path
import re
import time
from urllib.parse import quote
import xml.etree.ElementTree as ET

from .ci import HOST_VERSION
from .package import DIST, PROJECT, REPO, VERSION, archive_name, numbers, read_version, sha256, verify_assets
from .version import CHANGELOG, changelog_section, git, previous_tag, release_changes, should_publish

WEB = f'https://github.com/{REPO}'


def release_notes(version: str, revision: str, digest: str, previous: str | None) -> str:
    log = CHANGELOG.read_text(encoding='utf-8') if CHANGELOG.exists() else ''
    changes = changelog_section(log, version) or release_changes(previous)
    host_range = ET.parse(PROJECT).findtext('./PropertyGroup/EverywhereHostVersion')
    tag = f'v{version}'
    package = archive_name(version)
    download = f'{WEB}/releases/download/{tag}/{package}'
    history = f'[完整变更]({WEB}/compare/{previous}...{tag})' if previous else f'[提交记录]({WEB}/commits/{tag})'
    return f'''[**下载通用安装包 / Download ZIP**]({download})　|　[中文指南]({WEB}/blob/{tag}/README.zh-Hans.md)　|　[English]({WEB}/blob/{tag}/README.md)

在 Everywhere 的 **模组 → 更多操作 → 导入模组包 (.zip)** 中直接选择 `{package}`，无需解压。请保留 `.zip` 后缀，跳过 GitHub 自动提供的 Source code 压缩包。

In **Mods → More → Import package (.zip)**, select the downloaded mod ZIP without extracting it.

{changes}

### 兼容性与校验 / Compatibility and verification

- Everywhere `{host_range}`。使用 `{HOST_VERSION}` 在 Linux x64、Windows x64 和 macOS arm64 上验证同一份安装包。
- [SHA-256 校验文件]({download}.sha256)　|　[源码提交]({WEB}/commit/{revision})　|　{history}

```text
{digest}  {package}
```

```sh
gh attestation verify {package} --repo {REPO} --signer-workflow {REPO}/.github/workflows/release.yml --source-ref refs/heads/main --source-digest {revision} --deny-self-hosted-runners
```
'''


def api(method: str, endpoint: str, data: dict | Path | None = None, *, optional: bool = False):
    """Use the ephemeral job token only for the two fixed GitHub API hosts. Never follow redirects."""
    upload = isinstance(data, Path)
    headers = {'Authorization': f'Bearer {os.environ["GITHUB_TOKEN"]}',
               'User-Agent': 'Posyra-Context-Insight-Release', 'Accept': 'application/vnd.github+json'}
    if upload:
        payload = data.read_bytes()
        headers['Content-Type'] = 'application/zip' if data.suffix == '.zip' else 'text/plain'
    else:
        payload = json.dumps(data).encode() if data is not None else None
        headers['Content-Type'] = 'application/json'
    # Do not automatically repeat writes after a connection failure. A rerun reconciles the draft first.
    for attempt in range(3):
        connection = HTTPSConnection('uploads.github.com' if upload else 'api.github.com', timeout=90)
        try:
            connection.request(method, f'/repos/{REPO}/{endpoint}', payload, headers)
            response = connection.getresponse()
            raw = response.read()
            if optional and response.status == 404:
                return None
            if 200 <= response.status < 300:
                return json.loads(raw) if raw else None
            if method != 'GET' or response.status < 500 or attempt == 2:
                raise RuntimeError(f'GitHub {method} {endpoint} returned HTTP {response.status}: {raw[:350]!r}')
        except OSError:
            if method != 'GET' or attempt == 2:
                raise
        finally:
            connection.close()
        time.sleep(2 ** attempt)


def existing_release(tag: str) -> dict | None:
    # Drafts are visible to this token through the list endpoint, even before GitHub creates the tag.
    page = 1
    while True:
        entries = api('GET', f'releases?per_page=100&page={page}')
        for item in entries:
            if item['tag_name'] == tag:
                return item
        if len(entries) < 100:
            return None
        page += 1


def check_assets(release: dict, assets: dict[str, Path], *, partial: bool = False) -> set[str]:
    uploaded = set()
    for asset in release['assets']:
        name = asset['name']
        if name not in assets or name in uploaded:
            raise ValueError('Unexpected or duplicate release asset')
        if partial and asset['state'] == 'starter' and asset['size'] == 0:
            # GitHub can leave an empty placeholder after an interrupted asset upload.
            api('DELETE', f'releases/assets/{asset["id"]}')
            continue
        path = assets[name]
        if (asset['state'] != 'uploaded' or asset['size'] != path.stat().st_size
                or asset.get('digest') != 'sha256:' + sha256(path)):
            raise ValueError(f'GitHub asset differs from the tested file: {name}')
        uploaded.add(name)
    if not partial and uploaded != set(assets):
        raise ValueError('Missing release asset')
    return uploaded


def check_tag(tag: str, revision: str, *, required: bool) -> None:
    ref = api('GET', f'git/ref/tags/{tag}', optional=not required)
    if ref is not None and (ref['object']['type'] != 'commit' or ref['object']['sha'] != revision):
        raise ValueError(f'Refusing to move or reuse the existing tag {tag}')


def check_draft(draft: dict, tag: str, revision: str, title: str, notes: str) -> None:
    if (not draft['draft'] or draft['prerelease'] or draft['tag_name'] != tag
            or draft['author']['login'] != 'github-actions[bot]' or draft['target_commitish'] != revision
            or draft['name'] != title or (draft.get('body') or '').replace('\r\n', '\n').strip() != notes.strip()):
        raise ValueError('A different draft already exists. Review it before continuing.')


def publish(version: str, revision: str, digest: str, files: tuple[Path, Path]) -> str:
    tag = f'v{version}'
    assets = {file.name: file for file in files}
    check_tag(tag, revision, required=False)
    current = existing_release(tag)
    if current and not current['draft']:
        if current['prerelease']:
            raise ValueError('A prerelease already uses this tag')
        check_tag(tag, revision, required=True)
        check_assets(current, assets)
        print(f'{tag} already published and verified. No changes made.')
        return current['html_url']

    latest = api('GET', 'releases/latest', optional=True)
    if latest and re.fullmatch('v' + VERSION, latest['tag_name']) and numbers(latest['tag_name'][1:]) >= numbers(version):
        raise ValueError('Refusing to make an older release the latest version')
    previous = previous_tag(version)
    title = f'上下文洞察 / Context Insight {tag}'
    notes = release_notes(version, revision, digest, previous)
    if current is None:
        current = api('POST', 'releases', {'tag_name': tag, 'target_commitish': revision,
                                          'name': title, 'body': notes, 'draft': True, 'prerelease': False})
    check_draft(current, tag, revision, title, notes)
    endpoint = f'releases/{current["id"]}'
    uploaded = check_assets(current, assets, partial=True)
    for name, file in assets.items():
        if name not in uploaded:
            api('POST', f'{endpoint}/assets?name={quote(name)}', file)
    staged = api('GET', endpoint)
    check_draft(staged, tag, revision, title, notes)
    check_assets(staged, assets)
    check_tag(tag, revision, required=False)
    result = api('PATCH', endpoint, {'draft': False, 'prerelease': False, 'make_latest': 'true'})
    if result['draft'] or result['prerelease'] or result['tag_name'] != tag:
        raise ValueError('GitHub did not publish a stable release')
    check_tag(tag, revision, required=True)
    check_assets(result, assets)
    return result['html_url']


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--publish', action='store_true', help='Publish from the protected workflow job only')
    args = parser.parse_args()
    version = read_version()
    revision = git('rev-parse', 'HEAD')
    folder = DIST / version
    digest = os.getenv('EXPECTED_DIGEST') or sha256(folder / archive_name(version))
    files = verify_assets(folder, version, revision, digest)
    if not args.publish:
        print(release_notes(version, revision, digest, previous_tag(version)))
        return
    if os.environ.get('GITHUB_ACTIONS') != 'true' or revision != os.environ.get('GITHUB_SHA'):
        raise ValueError('Publishing requires the tested GitHub Actions revision')
    event = json.loads(Path(os.environ['GITHUB_EVENT_PATH']).read_bytes())
    if not should_publish(version, os.environ['GITHUB_EVENT_NAME'], os.environ['GITHUB_REF'],
                          os.environ['GITHUB_REPOSITORY'], event) or digest != os.environ.get('EXPECTED_DIGEST'):
        raise ValueError('This workflow run is not eligible to publish')
    url = publish(version, revision, digest, files)
    print(f'Published and verified {url}')
    with open(os.environ['GITHUB_STEP_SUMMARY'], 'a', encoding='utf-8') as summary:
        print(f'### [Context Insight v{version}]({url})\n\n`{digest}  {files[0].name}`', file=summary)


if __name__ == '__main__':
    main()

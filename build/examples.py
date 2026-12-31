"""Stage only synthetic views from the isolated proof host, with no image processing."""
from pathlib import Path
import shutil
import struct

ROOT = Path(__file__).resolve().parents[1]


def scenes():
    for language, tag in (('en', ''), ('zh-Hans', '.zh-Hans')):
        yield f'home-light-{language}', f'images/home{tag}'
        yield f'home-dark-{language}', f'examples/home-dark{tag}'
        yield f'home-compact-{language}', f'examples/home-compact{tag}'
        yield 'chat-expanded-en' if language == 'en' else 'chat-expanded', f'images/chat{tag}'
        yield f'chat-compact-{language}', f'examples/chat-compact{tag}'
        for pane in ('history', 'insights'):
            yield f'shared-{pane}-{language}', f'examples/shared-{pane}{tag}'
        for scene in ('agents', 'agent-detail', 'agent-launchers'):
            yield f'chat-{scene}-{language}', f'examples/{scene}{tag}'
        for name in ('requests', 'activity'):
            yield f'{name}-{language}', f'images/{name}{tag}'
    yield 'dashboard-groups', 'images/groups.zh-Hans'


def size(path):
    with path.open('rb') as image:
        header = image.read(24)
    if not header.startswith(b'\x89PNG\r\n\x1a\n') or header[12:16] != b'IHDR':
        raise ValueError(f'Not a PNG: {path.name}')
    return struct.unpack('>II', header[16:24])


def main():
    files = [(ROOT / 'proof-out' / (name + '.png'), ROOT / 'docs' / (dest + '.png')) for name, dest in scenes()]
    for src, _ in files:
        if not src.is_file() or min(size(src)) < 420 or src.stat().st_size < 10_000:
            raise SystemExit(f'Missing or incomplete example: {src.name}. Run both example commands in docs/artwork.md.')
    for src, dest in files:
        dest.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(src, dest)
    print(f'Staged {len(files)} synthetic examples.')


if __name__ == '__main__':
    main()

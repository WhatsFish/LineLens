"""Check a coordinated draft before the Mac publisher makes it public."""
import argparse
import hashlib
import json
import plistlib
import subprocess
import tempfile
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
REPO = 'WhatsFish/LineLens'


def gh(*args):
    return subprocess.check_output(['gh', 'release', *args, '-R', REPO], text=True).strip()


def check_assets(folder, version, suffix, mac):
    prefix = f'LineLens-{version}'
    windows = prefix + (f'-{suffix}' if suffix else '') + '-win-x64'
    packages = {f'{prefix}-arm64.dmg', windows + '.zip'}
    names = {path.name for path in folder.iterdir()}
    installers = names & {windows + '-setup.exe', windows + '-unsigned-setup.exe'}
    if len(installers) > 1:
        raise SystemExit('Choose one Windows installer')
    packages.update(installers)
    expected = packages | {name + '.sha256' for name in packages}
    if names != expected:
        raise SystemExit(f'Missing or unexpected assets: {sorted(names ^ expected)}')
    for name in sorted(packages):
        path = folder / name
        if not path.stat().st_size:
            raise SystemExit(f'Empty asset: {name}')
        digest = hashlib.sha256()
        with path.open('rb') as stream:
            for chunk in iter(lambda: stream.read(1024 * 1024), b''):
                digest.update(chunk)
        record = digest.hexdigest() + '  ' + name
        if (folder / (name + '.sha256')).read_text().rstrip() != record:
            raise SystemExit(f'Checksum mismatch: {name}')
        if name.endswith('.dmg') and (mac / (name + '.sha256')).read_text().rstrip() != record:
            raise SystemExit('Draft does not match the locally notarized DMG')
        print(record)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--publish', action='store_true', help='Publish the verified draft')
    args = parser.parse_args()
    version = plistlib.loads((ROOT / 'Info.plist').read_bytes())['CFBundleShortVersionString']
    project = ET.parse(ROOT / 'windows/LineLens/LineLens.csproj')
    if project.findtext('.//VersionPrefix') != version:
        raise SystemExit('Windows VersionPrefix and macOS product version must match')
    suffix = project.findtext('.//VersionSuffix') or ''
    tag = 'stable-' + version
    mac = ROOT / '.build/stable'
    commit = (mac / 'commit').read_text().strip()
    head = subprocess.check_output(['git', 'rev-parse', 'HEAD'], cwd=ROOT, text=True).strip()
    if head != commit:
        raise SystemExit('Check out the notarized release commit')
    fields = 'databaseId,isDraft,isPrerelease,targetCommitish,assets,body'

    def metadata():
        data = json.loads(gh('view', tag, '--json', fields))
        # A download changes counters. Compare identity and contents only.
        data['assets'] = sorted((item['name'], item['apiUrl'], item['size']) for item in data['assets'])
        return data

    release = metadata()
    if release['targetCommitish'] != commit or release['isPrerelease']:
        raise SystemExit('Expected a stable release targeting the full release SHA')
    refs = subprocess.check_output(['git', 'ls-remote', 'origin', f'refs/tags/{tag}', f'refs/tags/{tag}^{{}}'],
                                   cwd=ROOT, text=True).splitlines()
    if refs and refs[-1].split()[0] != commit:
        raise SystemExit('Remote tag points at a different commit')
    if not all(platform in (release['body'] or '') for platform in ('macOS', 'Windows')):
        raise SystemExit('Include macOS and Windows in the release notes')
    with tempfile.TemporaryDirectory() as folder:
        for name, url, size in release['assets']:
            if Path(name).name != name or not size or not url.startswith(f'https://api.github.com/repos/{REPO}/releases/assets/'):
                raise SystemExit(f'Unexpected release asset: {name}')
            with (Path(folder) / name).open('xb') as output:
                subprocess.run(['gh', 'api', url, '-H', 'Accept: application/octet-stream'], stdout=output, check=True)
        check_assets(Path(folder), version, suffix, mac)
    if args.publish and release['isDraft']:
        if metadata() != release:
            raise SystemExit('Release changed during verification. Check it again.')
        gh('edit', tag, '--draft=false', '--latest')
    print(tag, commit)


if __name__ == '__main__':
    main()

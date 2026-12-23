"""Build a one-release Sparkle feed from the final stapled disk image."""
import argparse
import plistlib
import subprocess
import xml.etree.ElementTree as ET
from pathlib import Path

root = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser()
parser.add_argument('folder', type=Path)
args = parser.parse_args()
info = plistlib.loads((root / 'Info.plist').read_bytes())
version = info['CFBundleShortVersionString']
build = info['CFBundleVersion']
archive = args.folder / f'LineLens-{version}-arm64.dmg'
sdk = Path(subprocess.check_output(['bash', 'scripts/sparkle.sh'], cwd=root, text=True).strip())
account = ['--account', info['CFBundleIdentifier']]
public = subprocess.check_output([sdk / 'bin/generate_keys', *account, '-p'], text=True).strip()
if public != info['SUPublicEDKey']:
    raise SystemExit('Sparkle key does not match Info.plist')
sign = [sdk / 'bin/sign_update', *account]
signature = subprocess.check_output([*sign, '-p', archive], text=True).strip()
subprocess.run([*sign, '--verify', archive, signature], check=True)
namespace = 'http://www.andymatuschak.org/xml-namespaces/sparkle'
ET.register_namespace('sparkle', namespace)
feed = ET.parse(root / 'docs/appcast.xml')
channel = feed.find('channel')
for old in channel.findall('item'):
    if int(old.findtext(f'{{{namespace}}}version')) >= int(build):
        raise SystemExit('Increment CFBundleVersion before releasing')
    channel.remove(old)
release = f'https://github.com/WhatsFish/LineLens/releases/download/stable-{version}'
item = ET.SubElement(channel, 'item')
ET.SubElement(item, 'title').text = 'LineLens ' + version
for tag, value in [('version', build), ('shortVersionString', version), ('minimumSystemVersion', info['LSMinimumSystemVersion'])]:
    ET.SubElement(item, f'{{{namespace}}}{tag}').text = value
ET.SubElement(item, 'enclosure', {
    'url': release + '/' + archive.name, 'length': str(archive.stat().st_size),
    'type': 'application/octet-stream', f'{{{namespace}}}edSignature': signature,
})
ET.indent(feed)
feed.write(args.folder / 'appcast.xml', encoding='utf-8', xml_declaration=True)

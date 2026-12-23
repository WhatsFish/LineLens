"""Derive release notes and validate the tag against the app bundle."""
import os
import plistlib
import re
import sys
from pathlib import Path

root = Path(__file__).resolve().parents[1]
version = plistlib.loads((root / 'Info.plist').read_bytes())['CFBundleShortVersionString']
if not re.fullmatch(r'[0-9]+[.][0-9]+[.][0-9]+', version):
    sys.exit('Expected a numeric version in Info.plist')
if os.environ.get('GITHUB_REF_TYPE') == 'tag' and os.environ.get('GITHUB_REF_NAME') != 'v' + version:
    sys.exit('Git tag does not match Info.plist')
entries = (root / 'CHANGELOG.md').read_text().split('\n## ')[1:]
if not entries or entries[0].splitlines()[0] != version:
    sys.exit('First CHANGELOG entry must match Info.plist')
notes = entries[0].partition('\n')[2].strip()
if not notes:
    sys.exit('Missing release notes')
print(notes)

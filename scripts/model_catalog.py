"""Validate the shipped catalog and optionally compare a models.dev/api.json snapshot.

Run from any directory. Imported data never changes endpoints or model selections.
"""
import json
import sys
from pathlib import Path
from urllib.parse import urlsplit


def check(entries, snapshot):
    seen = set()
    for entry in entries:
        provider = entry['id']
        if not provider or provider in seen or not entry['name']:
            raise ValueError(f'Invalid or duplicate preset: {provider}')
        seen.add(provider)
        address = urlsplit(entry['address'])
        local = entry['local']
        if (address.scheme != ('http' if local else 'https') or not address.hostname
                or (local and address.hostname != '127.0.0.1') or address.username is not None
                or address.query or address.fragment or entry['protocol'] not in ('chat', 'responses')):
            raise ValueError(f'Invalid preset configuration: {provider}')
        if local:
            continue
        models = entry['models']
        if not models or len(set(models)) != len(models) or not entry['dashboard'].startswith('https://'):
            raise ValueError(f'Invalid model list or dashboard: {provider}')
        if snapshot is None:
            continue
        upstream = snapshot[provider]
        if upstream.get('api', entry['address']) != entry['address']:
            raise ValueError(f'Endpoint changed for {provider}. Review manually.')
        for name in models:
            model = upstream['models'].get(name, {})
            modes = model.get('modalities', {})
            if (model.get('id') != name or model.get('status') not in (None, 'active')
                    or 'text' not in modes.get('input', []) or 'text' not in modes.get('output', [])):
                raise ValueError(f'Review model availability for {provider}/{name}')
    if not {'openai', 'deepseek'} <= seen:
        raise ValueError('Missing legacy provider')
    print(f'Checked {len(entries)} provider presets')


if __name__ == '__main__':
    path = Path(__file__).resolve().parents[1] / 'shared' / 'models.json'
    check(json.loads(path.read_bytes()), json.loads(Path(sys.argv[1]).read_bytes()) if len(sys.argv) > 1 else None)

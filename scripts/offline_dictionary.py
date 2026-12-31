"""Run with ecdict.csv from skywind3000/ECDICT@39cfb9672c0906b63569e0453c2e6abfb9ab182a."""
import csv
import hashlib
from pathlib import Path
import re
import sqlite3
import sys

source = Path(sys.argv[1])
if hashlib.sha256(source.read_bytes()).hexdigest() != 'd1ecbdf9ee2b920afb6f430ca6b6bb9f559588cf0dff86e04bd255f9390843cc':
    raise SystemExit('Unexpected ECDICT snapshot')

# Keep ranked words, exam vocabulary and short expressions made from common words.
words = {}
phrases = {}
with source.open(encoding='utf-8', newline='') as stream:
    for row in csv.DictReader(stream):
        term = row['word'].replace("I'", "i'") if row['word'] != 'I' else 'i'
        if not re.fullmatch("[a-z]+(?:[' -][a-z]+){0,5}", term):
            continue
        senses = [s.strip() for s in row['translation'].replace(r'\r', '').split(r'\n') if s.strip() and not s.strip().startswith('[')]
        if not senses or not re.search('[一-鿿]', senses[0]):
            continue
        entry = (row['phonetic'], '\n'.join(senses[:4]))
        if ' ' in term:
            phrases[term] = entry
        elif any(row[key] not in ('', '0') for key in ('collins', 'oxford', 'tag', 'bnc', 'frq')) or "'" in term:
            words[term] = entry

for term, entry in phrases.items():
    if all(part in words for part in term.split()):
        words[term] = entry

output = Path(__file__).resolve().parents[1] / 'shared' / 'ECDICT.sqlite'
temporary = output.with_suffix('.tmp')
temporary.unlink(missing_ok=True)
with sqlite3.connect(temporary) as db:
    db.execute('CREATE TABLE entries(term TEXT PRIMARY KEY, phonetic TEXT, meaning TEXT) WITHOUT ROWID')
    db.executemany('INSERT INTO entries VALUES (?, ?, ?)', sorted((term, *entry) for term, entry in words.items()))
db.close()
temporary.replace(output)
print(len(words), 'entries')

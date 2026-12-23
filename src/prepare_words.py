"""Rebuild the small frequency index from jieba 0.42.1 dict.txt (UTF-8).

Input: https://pypi.org/project/jieba/0.42.1/ sdist, jieba/dict.txt
Usage: python src/prepare_words.py /path/to/jieba/dict.txt
The compressed index is checked in, so ordinary builds need no download.
"""
import gzip
import hashlib
from pathlib import Path
import sys

src = Path(sys.argv[1]).read_bytes()
if hashlib.sha256(src).hexdigest() != '7197c3211ddd98962b036cdf40324d1ea2bfaa12bd028e68faa70111a88e12a8':
    raise ValueError("Expected jieba 0.42.1 dict.txt")
rows = []
for row in src.decode("utf8").splitlines():
    word, freq, tag = row.split()[:3]
    if 2 <= len(word) <= 5 and int(freq) >= 8 and all('\u3400' <= c <= '\u9fff' for c in word):
        noun = int(tag.startswith("n") or tag == "vn")
        rows.append((int(freq), word, noun))
rows.sort(reverse=True)
table = ''.join(f'{word}\t{freq}\t{noun}\n' for freq, word, noun in rows)
Path(__file__).with_name('words.tsv.gz').write_bytes(gzip.compress(table.encode('utf8'), mtime=0))
print(len(rows), 'entries')

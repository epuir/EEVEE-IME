"""Build the portable EEVEE dictionary offline, using Python 3.9+ only."""

import argparse
import gzip
import math
from pathlib import Path
import re
import shutil

from chat_lexicon import build


HERE = Path(__file__).resolve().parent
SRC = HERE.parents[1] / "src"


def entries(name):
    for row in (HERE / name).read_text(encoding="utf-8").splitlines():
        if row and not row.startswith("#"):
            yield row.split("\t")


def aliases():
    for spelling, *choices in entries(SRC / "phrases.tsv"):
        for n, word in enumerate(choices):
            yield spelling, n, word


def terms():
    with gzip.open(SRC / "words.tsv.gz", "rt", encoding="utf-8") as stream:
        for line in stream:
            word, count, _ = line.split()
            yield word, int(count)
    # Boost common conversational phrases underrepresented in news text.
    for line in (SRC / "everyday.txt").read_text(encoding="utf-8").splitlines():
        if not line.startswith("#"):
            for word in line.split():
                yield word, 60000
    for _, n, word in aliases():
        if re.fullmatch(r"[\u3400-\u9fff]{2,}", word):
            yield word, 70000 // (n + 1)


def compile_dictionary(directory, shared_only=False):
    chars = {c: codes.split() for c, codes in entries("readings.tsv")}
    exceptions = dict(entries("pronunciations.tsv"))
    frequency = {}
    for word, count in terms():
        frequency[word] = max(frequency.get(word, 0), count)
    rows = []

    def add(code, word, count):
        # Store an integer log probability. Word scores can then be added
        # across segment boundaries, without multiplying tiny probabilities.
        rows.append((code, round(100 * math.log(count / 100000000)), word))

    for rank, (char, readings) in enumerate(chars.items()):
        for order, syllable in enumerate(readings):
            add(syllable, char, 1500000 / ((rank + 4) ** 0.88 * (order + 1)))
    for word, count in frequency.items():
        code = exceptions.get(word) or " ".join(chars[c][0] for c in word)
        add(code, word, count)
    for code, n, word in aliases():
        rows.append(("@" + code, 1000 - n, word))

    # Keep the existing order used by Android's compact spelling index.
    shared, rows, index = build(rows if shared_only else sorted(rows), shared_only)
    directory.mkdir(parents=True, exist_ok=True)
    (directory / "SharedChat.tsv").write_bytes(("\n".join(shared) + "\n").encode("utf-8"))
    if shared_only:
        return
    with (directory / "dictionary.tsv").open("w", encoding="utf-8", newline="\n") as out:
        out.write(f"EEVEE-PINYIN-1\t{len(rows)}\n")
        out.writelines(row + "\n" for row in rows)
    (directory / "chat.tsv").write_bytes(("\n".join(index) + "\n").encode("utf-8"))
    notices = directory / "licenses"
    notices.mkdir(exist_ok=True)
    for path in [SRC / "jieba-LICENSE.txt", *(HERE / "licenses").glob("*.txt")]:
        shutil.copyfile(path, notices / path.name)
    print(f"EEVEE portable pinyin: {len(chars)} characters, {len(rows)} entries, {len(shared)} shared rows")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--shared-only", action="store_true", help="only generate SharedChat.tsv")
    parser.add_argument("output_directory", type=Path)
    args = parser.parse_args()
    compile_dictionary(args.output_directory, args.shared_only)

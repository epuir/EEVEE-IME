"""Maintainers only. Refresh the checked-in pronunciation tables."""

from collections import defaultdict
import re
import shutil
import sys

from prepare import HERE, terms


ROOT = HERE.parents[1]
BUILD = ROOT / "outputs" / "EEVEE-IME"
sys.path.insert(0, str(ROOT / "tmp" / "eevee-build" / "packages"))
import pypinyin


def refresh():
    if pypinyin.__version__ != "0.55.0":
        raise RuntimeError("Expected pypinyin 0.55.0")
    # Preserve the existing character order but omit model IDs and symbols.
    chars = defaultdict(list)
    for line in (BUILD / "model" / "keys.tsv").read_text(encoding="utf-8").splitlines():
        _, code, readings = line.split("\t")
        if readings:
            chars[chr(int(code))] = readings.split()
    changes = {}
    for word in sorted(set(word for word, _ in terms())):
        syllables = pypinyin.lazy_pinyin(word)
        if len(syllables) != len(word) or not all(re.fullmatch("[a-z]+", s) for s in syllables):
            raise ValueError(word)
        for char, syllable in zip(word, syllables):
            if syllable not in chars[char]:
                chars[char].append(syllable)
        if syllables != [chars[c][0] for c in word]:
            changes[word] = " ".join(syllables)

    with (HERE / "readings.tsv").open("w", encoding="utf-8", newline="\n") as out:
        out.write("# Derived from EEVEE keys.tsv with extra word readings. See licenses/SOURCES.txt.\n")
        for char, readings in chars.items():
            out.write(f"{char}\t{' '.join(readings)}\n")
    with (HERE / "pronunciations.tsv").open("w", encoding="utf-8", newline="\n") as out:
        out.write("# Word readings from pypinyin 0.55.0. See licenses/SOURCES.txt.\n")
        for word, spelling in changes.items():
            out.write(f"{word}\t{spelling}\n")
    for name in ("LICENSE", "NOTICE"):
        shutil.copyfile(BUILD / "model" / name, HERE / "licenses" / f"msime-{name}.txt")
    shutil.copyfile(BUILD / "licenses" / "pypinyin-license.txt", HERE / "licenses" / "pypinyin-license.txt")


if __name__ == "__main__":
    refresh()

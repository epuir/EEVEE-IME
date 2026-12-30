"""Validate the generated vocabulary locally or compare several platform worktrees."""

import hashlib
from pathlib import Path
import subprocess
import sys
import tempfile


ROOT = Path(__file__).resolve().parents[2]
SOURCES = (
    "portable/pinyin/prepare.py", "portable/pinyin/chat_lexicon.py",
    "portable/pinyin/typing/words.txt", "portable/pinyin/typing/next.txt",
    "portable/pinyin/readings.tsv", "portable/pinyin/pronunciations.tsv",
    "src/everyday.txt", "src/phrases.tsv", "src/words.tsv.gz",
)
OUTPUTS = ("SharedChat.tsv", "chat.tsv", "dictionary.tsv")


def require(condition, message):
    if not condition:
        raise ValueError(message)


def fingerprint(path):
    content = path.read_bytes()
    if path.suffix != ".gz" and path.name not in OUTPUTS:
        content = content.replace(b"\r\n", b"\n")
    return hashlib.sha256(content).hexdigest()


def verify(out):
    rows = (out / "SharedChat.tsv").read_text(encoding="utf-8").splitlines()
    links, sounds, words = {}, {}, {}
    for row in rows:
        kind, term, *values = row.split("\t")
        if kind == "N":
            require(term not in links and 1 <= len(values) == len(set(values)), row)
            links[term] = values
        else:
            require(kind in {"W", "R"} and term not in sounds and len(values) == 1, row)
            code = values[0]
            require(len(code.split()) == len(term), f"syllables: {row}")
            sounds[term] = code
            if kind == "W":
                words.setdefault(code.replace(" ", ""), []).append(term)
    for term, following in links.items():
        require(term in sounds and all(word in sounds for word in following), f"missing readings: {term}")
    require(words["baobao"][:3] == ["宝宝", "抱抱", "包包"], "homophone order")
    require("一步" in links["往前"] and "一部" in links["看了"], "context")
    require("早上" in links["明天"] and "几点" in links["明天早上"], "continuation")
    require(sounds["笑死我了"] == "xiao si wo le" and sounds["银行"] == "yin hang", "readings")
    android = (out / "chat.tsv").read_text(encoding="utf-8").splitlines()
    for tag, expected in (("+", words), (">", links)):
        actual = [line[1:].split("\t") for line in android if line.startswith(tag)]
        require(actual == [[key, *row] for key, row in expected.items()], f"index mismatch: {tag}")
    with (out / "dictionary.tsv").open(encoding="utf-8") as stream:
        header = stream.readline().strip()
        entries = {tuple(line.rstrip("\n").split("\t")[::2]) for line in stream}
    require(header == f"EEVEE-PINYIN-1\t{len(entries)}", "invalid or repeated dictionary entries")
    for variants in words.values():
        for word in variants:
            require((sounds[word], word) in entries, f"missing mobile lookup: {word}")
    print(f"PASS {sum(map(len, words.values()))} priority words, {len(links)} continuations")


def check(root):
    sources = {name: fingerprint(root / name) for name in SOURCES}
    with tempfile.TemporaryDirectory(prefix="eevee-pinyin-") as scratch:
        out = Path(scratch)
        command = [sys.executable, "-B", str(root / "portable/pinyin/prepare.py")]
        subprocess.run([*command, str(out)], check=True)
        verify(out)
        subprocess.run([*command, "--shared-only", str(out / "desktop")], check=True)
        files = {name: fingerprint(out / name) for name in OUTPUTS}
        require(files["SharedChat.tsv"] == fingerprint(out / "desktop/SharedChat.tsv"), "desktop mismatch")
        return {**sources, **files}


if __name__ == "__main__":
    reference = check(ROOT)
    for argument in sys.argv[1:]:
        other = Path(argument).resolve()
        actual = check(other)
        for path, expected in reference.items():
            require(expected == actual[path], f"{other}: different {path}")
        print(f"PASS {other}: sources and generated dictionaries match")
    print("SharedChat.tsv SHA256", reference["SharedChat.tsv"])

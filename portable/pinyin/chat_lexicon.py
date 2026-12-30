"""Compile the shared conversational vocabulary for all EEVEE input methods."""

from collections import defaultdict
from pathlib import Path


HERE = Path(__file__).resolve().parent
SOURCE = HERE / "typing"


def lines(path):
    for line in path.read_text(encoding="utf-8").splitlines():
        if line.strip() and not line.startswith("#"):
            yield line.split()


def build(original, shared_only=False):
    chars = {c: code for c, code, *_ in lines(HERE / "readings.tsv")}
    phrases = {word: sounds for word, *sounds in lines(HERE / "pronunciations.tsv")}
    # Defaults in this corpus, including polyphones inside longer sentences.
    chars["行"] = "xing"
    phrases.update({
        "银行": ["yin", "hang"], "睡觉": ["shui", "jiao"], "睡不着": ["shui", "bu", "zhao"],
        "出差": ["chu", "chai"], "调休": ["tiao", "xiu"], "便宜": ["pian", "yi"],
        "番禺": ["pan", "yu"], "音乐": ["yin", "yue"],
    })

    def read(word):
        sounds = []
        while word:
            for n in range(min(6, len(word)), 1, -1):
                if word[:n] in phrases:
                    sounds.extend(phrases[word[:n]])
                    word = word[n:]
                    break
            else:
                sounds.append(chars[word[0]])
                word = word[1:]
        return " ".join(sounds)

    scores = {}
    shortcuts = set()
    for code, score, word in original:
        if code.startswith("@"):
            shortcuts.add(code[1:])
        scores[code, word] = max(score, scores.get((code, word), -10000))

    def add(word, weight):
        code = read(word)
        if len(word) > 1:
            scores[code, word] = max(weight, scores.get((code, word), -10000))
        return code.replace(" ", "")

    priority = defaultdict(list)
    for row in lines(SOURCE / "words.txt"):
        for word in row:
            key = read(word).replace(" ", "")
            if word not in priority[key]:
                add(word, -680 - 8 * len(priority[key]))
                priority[key].append(word)

    # The native decoder can join these pairs to arbitrary prefixes or suffixes,
    # and match every syllable as either full pinyin or an initial.
    links = {}
    for prefix, *words in lines(SOURCE / "next.txt"):
        if prefix in links or not words or len(words) != len(set(words)):
            raise ValueError(f"Invalid or duplicate prediction row for {prefix}")
        links[prefix] = words
        add(prefix, -948)
        for rank, word in enumerate(words):
            add(word, -992)
            if len(prefix) + len(word) >= 3:
                add(prefix + word, -1020 - rank * 5)

    # Infer additional boundaries from known words in longer chat phrases.
    # Avoid inventing arbitrary single-character tails from partial compounds.
    known = {word for (code, word), weight in scores.items()
             if not code.startswith("@") and weight >= -1240}
    for words in priority.values():
        for word in words:
            for n in range(2, len(word)):
                head, tail = word[:n], word[n:]
                if head not in known or tail not in known:
                    continue
                if len(tail) == 1 and tail not in "啊吧呀啦呢吗了哟嘛的":
                    continue
                targets = links.setdefault(head, [])
                if len(targets) < 8 and tail not in targets:
                    targets.append(tail)

    # The desktop decoder has its own general-purpose dictionary. Keep
    # syllable boundaries and distinguish prioritized words from words that
    # should only be promoted after a particular previous selection.
    primary = {word: read(word) for words in priority.values() for word in words}
    related = set(links).union(*(links.values())) - primary.keys()
    shared = [f"W\t{word}\t{code}" for word, code in primary.items()]
    shared.extend(f"R\t{word}\t{read(word)}" for word in sorted(related))
    shared.extend("N\t" + prefix + "\t" + "\t".join(words) for prefix, words in links.items())
    if shared_only:
        return shared, None, None

    # Compact lookup for typo correction. Keep just the best common whole word
    # per full spelling, plus reverse spellings for the selectable continuations.
    best = {}
    for (code, word), weight in scores.items():
        if code.startswith("@") or weight < -1200:
            continue
        spelling = code.replace(" ", "")
        if spelling not in best or (-weight, word) < best[spelling]:
            best[spelling] = -weight, word
    index = [f"{key}\t{word}" for key, (_, word) in best.items()]
    index.extend("@" + key for key in sorted(shortcuts))
    index.extend("+" + key + "\t" + "\t".join(words) for key, words in priority.items())
    index.extend(">" + key + "\t" + "\t".join(words) for key, words in links.items())
    index.extend("=" + word + "\t" + read(word).replace(" ", "")
                 for word in sorted({w for words in links.values() for w in words}))
    rows = [f"{code}\t{scores[code, word]}\t{word}" for code, word in sorted(scores)]
    return shared, rows, index

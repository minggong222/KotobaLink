"""Build Assets/KotobaLink/Main/Dictionary.txt from extract.py's output and the Korean meanings in ko/.

Usage: python -I -X utf8 build.py <entries.json> <Dictionary.txt>

Dictionary.txt has one word per line: word <TAB> 1|0 (common) <TAB> meaning
The meaning is "漢字 ： 뜻//漢字 ： 뜻" when ko/*.tsv has a Korean meaning for the word,
otherwise just the word's kanji spellings (or empty when it has none).

ko/*.tsv lines: word <TAB> meaning, in the same "漢字 ： 뜻//..." form. Written for this game; the
meanings translate JMdict's English glosses, so they share JMdict's licence (CC BY-SA 4.0).
"""
import glob
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))


def to_hiragana(text):
    return "".join(chr(ord(c) - 0x60) if "ァ" <= c <= "ヶ" else c for c in text)


def tidy(meaning):
    """Drop repeated meanings inside a sense, and senses whose Korean repeats an earlier one."""
    parts, seen = [], set()
    for part in meaning.split("//"):
        spelling, sep, korean = part.partition(" ： ")
        if sep:
            items = []
            for item in korean.split(", "):
                if item not in items:
                    items.append(item)
            korean = ", ".join(items)
            if korean in seen:
                continue
            seen.add(korean)
            part = f"{spelling} ： {korean}"
        parts.append(part)
    return "//".join(parts)


def load_korean():
    korean = {}
    for path in sorted(glob.glob(os.path.join(HERE, "ko", "*.tsv"))):
        for number, line in enumerate(open(path, encoding="utf-8"), 1):
            line = line.rstrip("\n")
            if not line or line.startswith("#"):
                continue
            word, sep, meaning = line.partition("\t")
            if not sep or not meaning.strip():
                raise SystemExit(f"{path}:{number}: expected 'word<TAB>meaning'")
            korean[word] = tidy(meaning.strip())
    return korean


def main(src, out):
    entries = json.load(open(src, encoding="utf-8"))
    known = {e["word"] for e in entries}
    korean = load_korean()
    no_suggest = {line.strip() for line in open(os.path.join(HERE, "no_suggest.txt"), encoding="utf-8")
                  if line.strip() and not line.startswith("#")}
    stray = sorted(set(korean) - known)
    if stray:
        print(f"warning: {len(stray)} Korean entries are not in the dictionary, e.g. {stray[:5]}")
    lines = []
    for entry in entries:
        word = entry["word"]
        if word in korean:
            meaning = korean[word]
        else:
            spellings = []
            senses = entry["senses"]
            if entry["common"]:
                senses = [s for s in senses if s["common"]]
            for sense in senses:
                if to_hiragana(sense["kanji"]) != word and sense["kanji"] not in spellings:
                    spellings.append(sense["kanji"])
            meaning = "・".join(spellings[:3])
        suggested = entry["common"] and word not in no_suggest
        lines.append(f"{word}\t{1 if suggested else 0}\t{meaning}")
    with open(out, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + "\n")
    with_korean = sum(1 for e in entries if e["word"] in korean)
    common = sum(1 for e in entries if e["common"])
    print(f"{len(entries)} words ({common} common), {with_korean} with Korean meanings, "
          f"{os.path.getsize(out) / 1e6:.1f} MB")


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])

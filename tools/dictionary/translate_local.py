"""Draft missing Korean meanings with QuickMT in a local CTranslate2 model directory."""

import argparse
import csv
import json
import re
import sqlite3
from pathlib import Path

import ctranslate2
import sentencepiece

from build import load_korean


HANGUL = re.compile(r"[가-힣]")
PARENTHETICAL = re.compile(r"\s*\([^()]*\)")
REPEATED = re.compile(r"(\S{1,12})\1{3}|\b(\S+)\s+\2(?:\s+\2)?\b")


def glosses(english):
    parts = []
    for gloss in english.split("; "):
        # Keep short qualifiers that resolve ambiguities, and drop long editorial notes.
        gloss = PARENTHETICAL.sub(lambda match: match[0] if len(match[0]) < 30 else "", gloss).strip()
        if gloss and gloss not in parts:
            parts.append(gloss)
    return tuple(parts[:2])


def usable(candidate):
    return bool(HANGUL.search(candidate) and not (
        re.search(r"[A-Za-z]|//|：", candidate) or REPEATED.search(candidate) or len(candidate) > 48
    ))


def translate(texts, model, device, database, *, fallback=False):
    source_name = "sentencepiece.bpe.model" if fallback else "src.spm.model"
    source = sentencepiece.SentencePieceProcessor(model_file=str(model / source_name))
    target = source if fallback else sentencepiece.SentencePieceProcessor(model_file=str(model / "tgt.spm.model"))
    engine = ctranslate2.Translator(str(model), device=device, compute_type="int8", intra_threads=6)
    table = "fallback" if fallback else "gloss"
    for start in range(0, len(texts), 512):
        batch = texts[start:start + 512]
        tokens = source.encode(batch, out_type=str)
        options = {}
        if fallback:
            tokens = [["__en__", *item, "</s>"] for item in tokens]
            options["target_prefix"] = [["__ko__"]] * len(tokens)
            options["no_repeat_ngram_size"] = 3
        results = engine.translate_batch(
            tokens,
            beam_size=2 if fallback else 1,
            max_batch_size=128,
            max_decoding_length=48,
            **options,
        )
        pairs = [
            (gloss, " ".join(target.decode(result.hypotheses[0][int(fallback):]).split()).rstrip("."))
            for gloss, result in zip(batch, results, strict=True)
        ]
        database.executemany(f"INSERT INTO {table} VALUES (?, ?)", pairs)
        database.commit()
        if start % 8192 == 0 or start + len(batch) == len(texts):
            print(f"{start + len(batch)}/{len(texts)} new glosses", flush=True)


def write_drafts(rows, translations, alternatives, output):
    with (
        (output / "draft.tsv").open("w", encoding="utf-8", newline="\n") as draft,
        (output / "review.tsv").open("w", encoding="utf-8", newline="") as review,
    ):
        flagged = csv.writer(review, delimiter="\t", lineterminator="\n")
        flagged.writerow(("word", "spelling", "english", "model_output", "retry_output"))
        written = 0
        for word, senses in rows:
            parts = {}
            for spelling, english in senses:
                meanings = {}
                for gloss in english:
                    candidate = translations[gloss]
                    if not usable(candidate):
                        retry = alternatives.get(gloss, "")
                        flagged.writerow((word, spelling, gloss, candidate, retry))
                        candidate = retry
                    if usable(candidate):
                        meanings[candidate] = None
                if meanings:
                    parts.setdefault(", ".join(meanings), spelling)
            if parts:
                draft.write(word + "\t" + "//".join(f"{spelling} ： {meaning}" for meaning, spelling in parts.items()) + "\n")
                written += 1
    print(f"{written}/{len(rows)} words have draft meanings", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("entries", type=Path, help="JSON from extract.py")
    parser.add_argument("dictionary", type=Path, help="current Unity dictionary")
    parser.add_argument("model", type=Path, help="local QuickMT CTranslate2 weights")
    parser.add_argument("output", type=Path, help="draft and checkpoint directory")
    parser.add_argument("--device", choices=("cpu", "cuda"), default="cpu")
    parser.add_argument("--limit", type=int, help="number of words for a pilot run")
    parser.add_argument("--fallback-model", type=Path, help="local M2M100 CTranslate2 weights for rejected glosses")
    args = parser.parse_args()

    current = dict((word, meaning) for word, _, meaning in (
        line.split("\t", 2) for line in args.dictionary.read_text(encoding="utf-8-sig").splitlines()
    ))
    known = load_korean()
    entries = json.loads(args.entries.read_text(encoding="utf-8"))
    if current.keys() != {entry["word"] for entry in entries}:
        parser.error("The source headwords do not match the current Unity dictionary.")
    rows = []
    for entry in entries:
        word = entry["word"]
        if HANGUL.search(current[word]) or HANGUL.search(known.get(word, "")):
            continue
        senses = [
            (sense["kanji"], glosses(sense["en"]))
            for sense in entry["senses"][:3]
            if sense["en"].strip()
        ]
        rows.append((word, senses))
    rows = rows[:args.limit]
    args.output.mkdir(parents=True, exist_ok=True)
    with sqlite3.connect(args.output / "quickmt-en-ko.sqlite3") as db:
        db.execute("CREATE TABLE IF NOT EXISTS gloss (source TEXT PRIMARY KEY, korean TEXT NOT NULL)")
        cached = dict(db.execute("SELECT source, korean FROM gloss"))
        texts = sorted({text for _, senses in rows for _, items in senses for text in items} - cached.keys(), key=len)
        print(f"{len(rows)} words, {len(texts)} unique uncached glosses", flush=True)
        if texts:
            translate(texts, args.model, args.device, db)
        translations = dict(db.execute("SELECT source, korean FROM gloss"))
        alternatives = {}
        if args.fallback_model:
            db.execute("CREATE TABLE IF NOT EXISTS fallback (source TEXT PRIMARY KEY, korean TEXT NOT NULL)")
            alternatives = dict(db.execute("SELECT source, korean FROM fallback"))
            retry = sorted({gloss for _, senses in rows for _, items in senses for gloss in items
                            if not usable(translations[gloss]) and gloss not in alternatives}, key=len)
            if retry:
                translate(retry, args.fallback_model, args.device, db, fallback=True)
                alternatives = dict(db.execute("SELECT source, korean FROM fallback"))
        write_drafts(rows, translations, alternatives, args.output)


if __name__ == "__main__":
    main()

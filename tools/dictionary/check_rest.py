"""Check ko/rNNNN.tsv against the worklist of words that had no Korean meaning.

Chunk N covers worklist lines (N-1)*500+1 .. N*500.
Usage: python -I -X utf8 check_rest.py <rest.tsv>
"""
import glob
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
CHUNK = 500
HANGUL = re.compile(r"[가-힣]")


def main(rest):
    words = [line.split("\t", 1)[0] for line in open(rest, encoding="utf-8").read().splitlines()]
    done = 0
    for path in sorted(glob.glob(os.path.join(HERE, "ko", "r*.tsv"))):
        number = int(os.path.basename(path)[1:5])
        expected = words[(number - 1) * CHUNK:number * CHUNK]
        lines = open(path, encoding="utf-8").read().splitlines()
        got = [line.split("\t", 1)[0] for line in lines]
        bad = [i for i, line in enumerate(lines, 1)
               if len(line.split("\t")) != 2 or not HANGUL.search(line)
               or any(" ： " not in part for part in line.split("\t")[-1].split("//"))]
        if not expected:
            # Made from an earlier, longer worklist: the words are still valid, so only the format is checked.
            print(f"r{number:04}: {len(lines)} lines from an earlier list, "
                  f"{'ok' if not bad else f'malformed lines {bad[:5]}'}")
            continue
        missing = [w for w in expected if w not in set(got)]
        extra = [w for w in got if w not in set(expected)]
        status = "ok" if not (bad or missing or extra) else \
            f"missing {missing[:5]} extra {extra[:5]} malformed lines {bad[:5]}"
        print(f"r{number:04}: {len(lines)}/{len(expected)} {status}")
        done += len(set(got) & set(expected))
    print(f"{done} of {len(words)} done")


if __name__ == "__main__":
    main(sys.argv[1])

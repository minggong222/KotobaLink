"""Check ko/NN.tsv against the translation worklist it came from.

Usage: python -I -X utf8 check_ko.py <work dir with inNN.tsv>
"""
import glob
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
HANGUL = re.compile(r"[가-힣]")


def main(work):
    total = problems = 0
    for source in sorted(glob.glob(os.path.join(work, "in*.tsv"))):
        number = os.path.basename(source)[2:4]
        target = os.path.join(HERE, "ko", f"{number}.tsv")
        expected = [line.split("\t", 1)[0] for line in open(source, encoding="utf-8").read().splitlines()]
        if not os.path.exists(target):
            print(f"{number}: missing")
            problems += 1
            continue
        lines = open(target, encoding="utf-8").read().splitlines()
        words = [line.split("\t", 1)[0] for line in lines]
        bad = []
        for i, line in enumerate(lines, 1):
            fields = line.split("\t")
            if len(fields) != 2 or not HANGUL.search(fields[1]) or any(
                    " ： " not in part for part in fields[1].split("//")):
                bad.append(i)
        missing = set(expected) - set(words)
        extra = set(words) - set(expected)
        status = "ok" if not (bad or missing or extra) else \
            f"{len(missing)} missing, {len(extra)} extra, {len(bad)} malformed (e.g. lines {bad[:5]})"
        print(f"{number}: {len(lines)}/{len(expected)} {status}")
        total += len(lines)
        problems += bool(bad or missing or extra)
    print(f"total {total}, files with problems: {problems}")


if __name__ == "__main__":
    main(sys.argv[1])

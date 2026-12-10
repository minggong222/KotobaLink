"""Pull every word Kotoba Link's tiles can spell out of JMdict (jmdict-simplified JSON).

Usage: python -I -X utf8 extract.py <jmdict-eng-*.json> <entries.json>

Writes one record per reading, merged across JMdict entries:
  {"word": reading, "common": bool, "senses": [{"kanji", "en", "common"}]}
"""
import json
import sys

# Same letters as GameRules.Groups.
LETTERS = set(
    "あぁいぃうぅゔえぇおぉかがきぎくぐけげこごさざしじすずせぜそぞただちぢつづってでとど"
    "なにぬねのはばぱひびぴふぶぷへべぺほぼぽまみむめもやゃゆゅよょらりるれろわゎをん"
)
# A sense tagged only with these is not worth accepting in a learning game.
SKIP_MISC = {"arch", "obs", "vulg", "X", "rare", "obsc"}
SKIP_KANA_TAGS = {"ok", "sk", "ik"}
SKIP_KANJI_TAGS = {"iK", "oK", "sK", "rK"}


def to_hiragana(text):
    return "".join(chr(ord(c) - 0x60) if "ァ" <= c <= "ヶ" else c for c in text)


def main(src, out):
    data = json.load(open(src, encoding="utf-8"))
    words = {}
    for entry in data["words"]:
        senses = [s for s in entry["sense"] if not (s.get("misc") and set(s["misc"]) <= SKIP_MISC)]
        if not senses:
            continue
        kanji_list = [k for k in entry["kanji"] if not set(k.get("tags", [])) & SKIP_KANJI_TAGS]
        for kana in entry["kana"]:
            if set(kana.get("tags", [])) & SKIP_KANA_TAGS:
                continue
            word = to_hiragana(kana["text"])
            if len(word) < 2 or not set(word) <= LETTERS:
                continue
            applies = kana.get("appliesToKanji", ["*"])
            spellings = [] if kana.get("noKanji") else \
                [k for k in kanji_list if "*" in applies or k["text"] in applies]
            mine = [s for s in senses if "*" in s.get("appliesToKana", ["*"]) or kana["text"] in s["appliesToKana"]]
            if not mine:
                continue
            gloss = "; ".join(g["text"] for s in mine[:3] for g in s["gloss"][:2])
            kanji = spellings[0]["text"] if spellings else kana["text"]
            common = kana.get("common", False) or any(k.get("common") for k in spellings)
            record = words.setdefault(word, {"word": word, "common": False, "senses": []})
            record["common"] |= common
            record["senses"].append({"kanji": kanji, "en": gloss, "common": common})
    for record in words.values():
        record["senses"].sort(key=lambda s: not s["common"])
    result = sorted(words.values(), key=lambda r: (not r["common"], len(r["word"]), r["word"]))
    json.dump(result, open(out, "w", encoding="utf-8"), ensure_ascii=False, indent=0)
    print(f"{len(result)} words, {sum(r['common'] for r in result)} common")


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])

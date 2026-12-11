Your task: translate all 23 files in tools/dictionary/todo/ into Korean dictionary meanings for a Japanese word game whose players are Korean learners of Japanese.

## Files
- Input: tools/dictionary/todo/r0001.in.tsv ... r0023.in.tsv, 500 lines each (the last is shorter), 11,457 lines in all.
  These are 2-3 letter words; the English glosses are already shortened.
- Output: tools/dictionary/ko/r0001.tsv ... r0023.tsv. Use the same number as the input file, without ".in".
- Each input line is a hiragana word followed by 1-2 TAB-separated senses. Each sense reads "spelling | English glosses" (from JMdict).

## Output format
Write one output line per input line, in the same order, starting with the same word:

    word<TAB>spelling ： 한국어 뜻//spelling ： 한국어 뜻

- Write one "spelling ： 뜻" part per sense and join the parts with "//". The separator is a full-width colon with one space on each side: " ： ".
- Keep each spelling exactly as given, whether it is kanji, kana, katakana or Latin letters.
- Write short, natural Korean dictionary meanings: 1-2 per sense, separated by ", ", about 15 Hangul characters or fewer per sense.
  - Verbs end in ~다/~하다. Adjectives end in ~하다/~ㄴ.
  - For loanwords, give the Korean loanword (モニタリング ： 모니터링).
  - For interjections, give a Korean equivalent (えっ ： 엣, 뭐?).
  - For abbreviations and names, give a Korean reading or a short explanation (ＳＩＭ ： 심 카드).
- Leave out scientific names, long parenthetical notes and rare nuances.
- If two senses come out as the same Korean, merge them into one part and keep the first spelling.
- Every meaning must contain Hangul. No TAB inside a meaning, no empty meaning, no header, no comments.
- Use UTF-8 with LF line endings.

Example:

    あぶ	虻 | horsefly; gadfly	アブ | horsefly; gadfly
    いぼ	異母 | different mother	疣 | wart

becomes

    あぶ	虻 ： 등에
    いぼ	異母 ： 이복, 배다른 어머니//疣 ： 사마귀(피부)

## How to work
- Translate the meanings yourself, as a language model. Do NOT write a script that produces meanings, do NOT call a translation API or website, do NOT copy meanings from other dictionaries, and do NOT leave English or placeholder text in the output. You may use scripts only for reading, writing and checking files.
- Work through the files in order from r0001. Skip any file whose output already exists, so you can resume after an interruption.
- After each file, run the check below. If that file's line says anything other than "ok", fix the file before moving on.

      python -I -X utf8 tools/dictionary/check_rest.py tools/dictionary/todo/rest.tsv

- Keep going until all 23 files are done. Do not stop to ask for confirmation between files. If you must stop (a time or context limit), finish the current file first.
- Do not modify any other file in the repository. Do not commit.
- When you stop, report how many files are done, which file is next, and the last summary line of check_rest.py.

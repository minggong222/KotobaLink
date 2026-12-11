아래 프롬프트를 다른 AI에 붙여 넣고, 그 아래에 `rNNNN.in.tsv` 파일 하나의 내용을 이어 붙이세요.
받은 결과는 `tools/dictionary/ko/rNNNN.tsv`(같은 번호, `.in` 없이)로 저장합니다.

---

You are writing Korean meanings for a Japanese word game dictionary. The players are Korean learners of Japanese.

Below is a list of words, one per line. Each line is a hiragana word, then 1-2 TAB-separated senses. Each sense is written as "spelling | English glosses" (taken from JMdict).

Write exactly one output line per input line, in the same order, starting with the same word:

    word<TAB>spelling ： 한국어 뜻//spelling ： 한국어 뜻

Rules:
- Write one "spelling ： 뜻" part per input sense and join the parts with "//". The separator is a full-width colon "：" with one space on each side (" ： ").
- Keep each spelling exactly as given, whether it is kanji, kana, katakana or Latin letters.
- Translate the English glosses into short, natural Korean dictionary meanings. Give 1-2 meanings per sense, separated by ", ", and keep each sense to about 15 Korean characters or fewer.
  - Write verbs in the "~다/~하다" form and adjectives in the "~하다/~ㄴ" form.
  - Leave out scientific names, long parentheses and rare nuances.
  - For loanwords, give the Korean loanword (モニタリング ： 모니터링).
  - For interjections, give the Korean equivalent (えっ ： 엣, 뭐?).
- If two senses come out as the same Korean, merge them into one part and keep the first spelling.
- Every meaning must contain Korean (Hangul). For abbreviations or names, give the Korean reading or explanation (ＳＩＭ ： 심 카드).
- Do not put a TAB inside a meaning or leave a meaning empty.
- Output only the result lines in a single code block: no header, no numbering, no comments, no explanation.
- Do not skip any line. If you cannot finish them all in one reply, stop at a line boundary and continue from the next line when I say "계속".

Here is an example of input and output:

    입력:
    あぶ	虻 | horsefly; gadfly	アブ | horsefly; gadfly
    いぼ	異母 | different mother	疣 | wart
    출력:
    あぶ	虻 ： 등에
    いぼ	異母 ： 이복, 배다른 어머니//疣 ： 사마귀(피부)

Input:

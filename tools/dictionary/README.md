# 사전 만들기

`Assets/KotobaLink/Main/Dictionary.txt`는 이 폴더의 스크립트로 JMdict에서 만듭니다.

## 출처와 라이선스

- 원본: [JMdict](https://www.edrdg.org/jmdict/j_jmdict.html), Electronic Dictionary Research and Development Group (EDRDG)
- JSON 변환본: [jmdict-simplified](https://github.com/scriptin/jmdict-simplified) 3.6.2+20261208010459
- 라이선스: [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/)

`Dictionary.txt`와 `ko/`의 한국어 뜻(JMdict 영어 뜻을 옮긴 것)은 JMdict에서 파생된 데이터이므로
같은 CC BY-SA 4.0을 따릅니다. 게임 코드에는 이 라이선스가 적용되지 않습니다.
앱 안(크레딧 화면 등)이나 스토어 설명에 다음과 같이 출처를 표기해야 합니다.

> This app uses the JMdict dictionary files. These files are the property of the Electronic Dictionary
> Research and Development Group, and are used in conformance with the Group's licence (CC BY-SA 4.0).

## 다시 만들기

1. jmdict-simplified 릴리스에서 `jmdict-eng-*.json.tgz`를 받아 압축을 풉니다.
2. 타일로 만들 수 있는 단어를 뽑습니다.

   ```
   python -I -X utf8 tools/dictionary/extract.py <jmdict-eng-*.json> <entries.json>
   ```
3. 한국어 뜻(`ko/*.tsv`)을 합쳐 게임용 파일을 씁니다.

   ```
   python -I -X utf8 tools/dictionary/build.py <entries.json> Assets/KotobaLink/Main/Dictionary.txt
   ```

## 파일 형식

`Dictionary.txt`: 한 줄에 한 단어, `단어<TAB>1|0<TAB>뜻`. 가운데 값이 1이면 자주 쓰는 단어로,
봇과 힌트가 이 단어만 씁니다(8글자 이하). 판에 놓는 단어는 전부 인정됩니다.

`ko/*.tsv`: `단어<TAB>漢字 ： 뜻//漢字 ： 뜻`. 한국어 뜻이 없는 단어는 한자 표기만 보여 줍니다.
같은 단어가 여러 파일에 있으면 파일 이름 순으로 나중 것이 이깁니다(`17.tsv`는 뜻이 4개 이상인
단어를 자주 쓰는 순서로 다시 쓴 것입니다).

`no_suggest.txt`: 봇과 힌트가 쓰지 않을 단어(성적·차별적 표현). 플레이어가 놓으면 정답으로 인정됩니다.

## 로컬 번역 초안

`drafts/auto_local.tsv`에는 이전에 한국어 뜻이 없었던 표제어의 로컬 자동 번역이 들어 있습니다.
오역이 많아(표본 20개 중 7개 정도) 게임 사전에는 넣지 않습니다. `build.py`는 `ko/`만 읽습니다.
`ko/local_reviewed.tsv`와 `ko/auto_sample_reviewed.tsv`에는 영어 원문과 대조해
직접 검수한 표제어가 들어 있습니다.
`drafts/review.tsv`는 초기 번역 과정에서 형식 검사를 통과하지 못한 뜻과 재시도 결과를
기록한 파일입니다. 자동 번역에는 오역이나 뜻 누락이 남을 수 있습니다.

재생성에는 `extract.py`로 만든 `entries.json`, 현재 게임 사전, Python의
`ctranslate2`와 `sentencepiece`, 로컬 QuickMT 모델 파일이 필요합니다.
출력 디렉터리에는 중복 번역을 피하고 중단 후 이어서 실행할 수 있는 SQLite 캐시도 생깁니다.

```powershell
python -B -X utf8 tools/dictionary/translate_local.py <entries.json> Assets/KotobaLink/Main/Dictionary.txt <모델_폴더> <출력_폴더>
```

CUDA 실행 환경에서는 `--device cuda`를 붙일 수 있습니다.
`--fallback-model <모델_폴더>`를 지정하면 형식 검사에 실패한 뜻을
[M2M100 CTranslate2 모델](https://huggingface.co/mydubber-org/m2m100-418M-ct2-int8)로 다시 번역합니다. 초안은
[QuickMT 영한 모델](https://huggingface.co/quickmt/quickmt-en-ko)의
[CTranslate2 INT8 변환본](https://huggingface.co/value-productions/quickmt-en-ko-int8)을 사용합니다.
일부 뜻은 QuickMT 후보를 다시 생성하거나, 일본어 표기와 영어 뜻을 함께 입력한
[Qwen3-4B-Instruct-2507](https://huggingface.co/Qwen/Qwen3-4B-Instruct-2507)로 보완했습니다.

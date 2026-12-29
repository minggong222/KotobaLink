using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Random = UnityEngine.Random;

namespace KotobaLink
{
    /// <summary>
    /// First steps for players who cannot read kana yet: learn letters, spell words, fill gaps, then play a small game.
    /// The first three lessons are the same exercise, tiles dragged or tapped into slots, with different slots left empty.
    /// </summary>
    public sealed class LearnScreen : KotobaScreen, ITileTable
    {
        private sealed class Lesson
        {
            public string Key;
            public char Number;
            public string Title;
            public string About;
            public string Sample;
        }

        private static readonly Lesson Letters = new()
        {
            Key = "letters", Number = '一', Title = "글자 익히기", Sample = "あい", About = "소리를 보고\n맞는 글자를 고릅니다."
        };
        private static readonly Lesson Spell = new()
        {
            Key = "spell", Number = '二', Title = "단어 맞추기", Sample = "ねこ", About = "뜻을 보고 타일을\n순서대로 놓습니다."
        };
        private static readonly Lesson Gap = new()
        {
            Key = "gap", Number = '三', Title = "빈칸 채우기", Sample = "さ ら", About = "단어에서 빠진\n글자를 찾습니다."
        };

        // Not on the lessons page: today's new words, and words of the player's own that are due again.
        private static readonly Lesson Daily = new() { Key = "daily", Title = "오늘의 단어" };
        private static readonly Lesson Review = new() { Key = "review", Title = "복습" };
        private const int ReviewLength = 15;

        /// <summary>Set before the scene loads to open today's words instead of the lessons.</summary>
        public static bool OpenDaily { get; set; }

        private const string MixedSet = "모두 섞기";
        private static readonly string[] LetterSets =
        {
            "あいうえお", "かきくけこ", "さしすせそ", "たちつてと", "なにぬねの", "はひふへほ", "まみむめも", "やゆよ",
            "らりるれろ", "わをん", "がぎぐげご", "ざじずぜぞ", "だぢづでど", "ばびぶべぼ", "ぱぴぷぺぽ", MixedSet
        };

        private sealed class Question
        {
            public string Prompt;
            public string Note;
            public string Answer;
            /// <summary>Slots already filled in.</summary>
            public bool[] Given;
            public char[] Pool;
            /// <summary>Null when the question is about a single letter.</summary>
            public BeginnerWord Word;
            /// <summary>Asked a second time after a mistake, so it no longer counts for the result.</summary>
            public bool Again;
        }

        // One tile on the table: where it rests when unused, and the slot it is in, if any.
        private sealed class Piece
        {
            public Match.Tile Tile;
            public TileView View;
            public Vector2 Home;
            public float HomeSize;
            public int Slot = -1;
            public bool Fixed;
            public RectTransform Rect => (RectTransform)View.transform;
        }

        private const int RoundLength = 10;
        // Long words from the player's own book get smaller tiles, so a row always fits the table.
        private float SlotStep => Mathf.Min(104, 1080f / question.Answer.Length);
        private float SlotSize => SlotStep - 8;
        private float PoolStep => Mathf.Min(94, 1080f / question.Pool.Length);
        private float PoolSize => PoolStep - 12;
        private const float PrefabTile = 59;
        private static readonly Vector2 Middle = new(.5f, .5f);

        public TileView TilePrefab;
        private List<BeginnerWord> words;
        private List<BeginnerWord> everyday;
        private RectTransform page;
        private Text heading;
        private Text progress;
        private Text leave;
        private Action back;

        private Lesson lesson;
        private string set;
        private readonly List<Question> queue = new();
        private readonly List<string> missed = new();
        private int asked;
        private int firstTry;
        private int firstTryTotal;
        private Question question;
        private bool slipped;
        // Between an answer and what follows it, tiles do not react.
        private bool locked;
        private Piece dragged;
        private int pointer;
        private RectTransform table;
        private Text note;
        private Button hint;
        private Button next;
        private Image[] slots;
        private readonly List<Piece> pieces = new();

        private bool Asking => question != null;
        public bool ShowReadings => lesson != Letters && (Readings == 2 || Readings == 1 && lesson == Spell);

        protected override void Awake()
        {
            base.Awake();
            Screen.sleepTimeout = SleepTimeout.SystemSetting;
            BoardScreen.Lesson = false;
            words = BeginnerWords.Parse(Media.BeginnerWords.text);
            everyday = EverydayWords.Parse(Media.EverydayWords.text);
            Background("BoardCloth");
            var button = Control(Pin(Safe, "Leave", Vector2.up, Vector2.up, new Vector2(136, -110), new Vector2(240, -50)), "‹ 메뉴",
                () => back(), fontSize: 19);
            leave = button.GetComponentInChildren<Text>();
            Control(Pin(Safe, "Settings", Vector2.up, Vector2.up, new Vector2(250, -110), new Vector2(354, -50)), "설정", Settings, fontSize: 19);
            var bar = Pin(Safe, "Heading", Vector2.up, Vector2.one, new Vector2(372, -118), new Vector2(-136, -42));
            Skin(bar, "UiPill", 2.4f);
            heading = Label(Box(bar, "Title", new Vector2(.04f, .1f), new Vector2(.7f, .94f)), "", 30, Ivory, TextAnchor.MiddleLeft);
            heading.fontStyle = FontStyle.Bold;
            progress = Label(Box(bar, "Progress", new Vector2(.6f, .1f), new Vector2(.96f, .94f)), "", 24, Gold, TextAnchor.MiddleRight);
            if (OpenDaily)
                DailyPage();
            else
                Home();
            OpenDaily = false;
        }

        protected override string BackHint => leave.text == "‹ 메뉴" ? "한 번 더 누르면 메뉴로 나갑니다" : "한 번 더 누르면 목록으로 돌아갑니다";
        protected override void OnBack() => back();

        protected override void SettingsChanged()
        {
            foreach (var piece in pieces)
                piece.View.Bind(this, piece.Tile, null, null);
        }

        // Clears the area under the header for the next page.
        private RectTransform Open(string title, string status, string leaveCaption, Action onLeave)
        {
            CancelInvoke();
            EndDrag();
            question = null;
            pieces.Clear();
            if (page)
                Destroy(page.gameObject);
            page = Box(Safe, "Page", Vector2.zero, Vector2.one);
            heading.text = title;
            progress.text = status;
            leave.text = leaveCaption;
            back = onLeave;
            PopIn.Play(page.gameObject, page, .985f);
            return page;
        }

        private static string Stars(int count) => new string('★', count) + new string('☆', 3 - count);

        private RectTransform Sheet(RectTransform rect, float border)
        {
            DropShadow(rect, 30, .6f);
            Frame(Box(rect, "Paper", Vector2.zero, Vector2.one), "WashiPanelV3", border);
            return rect;
        }

        // A tile that is only a picture.
        private void Picture(RectTransform parent, char letter, Vector2 anchor, Vector2 position, float size, string reading = null)
        {
            var tile = Fixed(parent, "Tile " + letter, anchor, Middle, position, new Vector2(size, size));
            var face = Image(tile, Media.Sprite("UiTile"));
            if (letter == ' ')
            {
                face.color = new Color(.2f, .12f, .06f, .3f);
                return;
            }
            var kana = Label(Box(tile, "Kana", new Vector2(.06f, reading == null ? .17f : TileView.ReadingFoot),
                new Vector2(.94f, reading == null ? .95f : TileView.ReadingTop)), letter.ToString(),
                Mathf.RoundToInt(size * (reading == null ? .6f : .48f)), new Color(.157f, .102f, .063f));
            kana.fontStyle = FontStyle.Bold;
            kana.verticalOverflow = VerticalWrapMode.Overflow;
            if (reading == null)
                return;
            var sound = TileView.AddReading(kana);
            sound.text = reading;
            sound.fontSize = Mathf.RoundToInt(size * .23f);
        }

        private void Home()
        {
            lesson = null;
            var area = Open("첫걸음", "", "‹ 메뉴", () => SceneManager.LoadScene("MainMenu"));
            var themes = Themes();
            Card(area, 0, Letters, StarCount(Letters, LetterSets), () => Sets(Letters));
            Card(area, 1, Spell, StarCount(Spell, themes), () => Sets(Spell));
            Card(area, 2, Gap, StarCount(Gap, themes), () => Sets(Gap));
            Card(area, 3, new Lesson
            {
                Number = '四', Title = "작은 대국", Sample = "いぬ", About = "적은 타일로 약한\n상대와 겨룹니다."
            }, LearnProgress.Wins > 0 ? $"{LearnProgress.Wins}번 승리" : "아직 해 보지 않음", () =>
            {
                BoardScreen.Lesson = true;
                SceneManager.LoadScene("Game");
            });
        }

        private static string StarCount(Lesson lesson, string[] sets) =>
            $"★ {sets.Sum(name => LearnProgress.Stars(lesson.Key, name))} / {sets.Length * 3}";

        private void Card(RectTransform area, int index, Lesson item, string status, Action open)
        {
            const float width = 312, gap = 24;
            var card = Sheet(Fixed(area, item.Title, Middle, Middle, new Vector2((index - 1.5f) * (width + gap), -50), new Vector2(width, 540)), 3f);
            Seal(card, item.Number, new Vector2(.5f, .87f), Vector2.zero, 56, index % 2 == 0 ? -4 : 3);
            for (var i = 0; i < item.Sample.Length; i++)
                Picture(card, item.Sample[i], new Vector2(.5f, .665f), new Vector2((i - (item.Sample.Length - 1) / 2f) * 76, 0), 74);
            PaperLabel(card, "Name", item.Title, new Vector2(.06f, .47f), new Vector2(.94f, .56f), 31).fontStyle = FontStyle.Bold;
            PaperLabel(card, "About", item.About, new Vector2(.06f, .33f), new Vector2(.94f, .47f), 21).color = PaperFaint;
            PaperLabel(card, "Status", status, new Vector2(.06f, .255f), new Vector2(.94f, .325f), 21).color = Vermilion;
            Control(Box(card, "Open " + item.Title, new Vector2(.18f, .08f), new Vector2(.82f, .22f)), "하기", open, primary: true, fontSize: 27);
        }

        private string[] Themes() => words.Select(word => word.Theme).Distinct().ToArray();

        // The letter rows or word themes of one lesson, each with its best result.
        private void Sets(Lesson item)
        {
            lesson = item;
            var names = item == Letters ? LetterSets : Themes();
            var area = Open(item.Title, StarCount(item, names), "‹ 첫걸음", Home);
            var sheet = Sheet(Pin(area, "Sets", Vector2.zero, Vector2.one, new Vector2(150, 44), new Vector2(-150, -150)), 2f);
            const int columns = 4;
            var rows = (names.Length + columns - 1) / columns;
            var grid = Box(sheet, "Grid", new Vector2(.07f, .1f), new Vector2(.93f, .9f));
            for (var i = 0; i < names.Length; i++)
            {
                var name = names[i];
                var column = i % columns;
                var row = i / columns;
                var cell = Box(grid, name, new Vector2((float)column / columns, 1 - (float)(row + 1) / rows),
                    new Vector2((float)(column + 1) / columns, 1 - (float)row / rows));
                var button = Fixed(cell, "Set " + name, Middle, Middle, Vector2.zero, new Vector2(272, 112));
                Control(button, "", () =>
                {
                    if (item == Letters && name != MixedSet)
                        Study(name);
                    else
                        StartRound(item, name);
                });
                var title = Label(Box(button, "Name", new Vector2(.08f, .46f), new Vector2(.92f, .88f)), name, 29, Ivory);
                title.fontStyle = FontStyle.Bold;
                title.verticalOverflow = VerticalWrapMode.Overflow;
                var stars = Label(Box(button, "Stars", new Vector2(.08f, .2f), new Vector2(.92f, .5f)), Stars(LearnProgress.Stars(item.Key, name)), 22, Gold);
                stars.verticalOverflow = VerticalWrapMode.Overflow;
            }
        }

        // The letters of a row with their sounds, to look at before being asked.
        private void Study(string letters)
        {
            var area = Open("글자 익히기", "", "‹ 목록", () => Sets(Letters));
            var sheet = Sheet(Fixed(area, "Study", Middle, Middle, new Vector2(0, -52), new Vector2(1010, 520)), 2f);
            PaperLabel(sheet, "Lead", "글자와 소리를 눈에 익힌 다음 시작하세요.", new Vector2(.1f, .74f), new Vector2(.9f, .86f), 27);
            for (var i = 0; i < letters.Length; i++)
                Picture(sheet, letters[i], new Vector2(.5f, .53f), new Vector2((i - (letters.Length - 1) / 2f) * 158, 0), 146, Sound(letters[i]));
            PaperLabel(sheet, "Remark", Remark(letters), new Vector2(.1f, .25f), new Vector2(.9f, .35f), 21).color = PaperFaint;
            Control(Box(sheet, "Begin", new Vector2(.37f, .085f), new Vector2(.63f, .23f)), "시작", () => StartRound(Letters, letters),
                primary: true, fontSize: 29);
        }

        private static string Sound(char letter) => letter == 'ん' ? "ㄴ 받침" : Hangul.Of(letter);

        private static string Remark(string letters) => letters[0] switch
        {
            'わ' => "を는 お와 소리가 같고 ‘~을/를’ 자리에만 씁니다. ん은 앞 글자의 받침이 됩니다.",
            'だ' => "ぢ와 づ는 じ, ず와 소리가 같고 드물게 씁니다.",
            'が' or 'ざ' or 'ば' => "점 두 개(゛)가 붙으면 소리가 탁해집니다.",
            'ぱ' => "동그라미(゜)가 붙으면 ㅍ 소리가 됩니다.",
            _ => ""
        };

        private static List<T> Shuffled<T>(IEnumerable<T> items) => items.OrderBy(_ => Random.value).ToList();

        private void StartRound(Lesson item, string name)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            WebHost.Count(item == Daily ? "daily-start" : item == Review ? "review-start" : "lesson-start");
#endif
            lesson = item;
            set = name;
            queue.Clear();
            missed.Clear();
            asked = firstTry = 0;
            if (item == Letters)
            {
                var mixed = name == MixedSet;
                var letters = mixed ? string.Concat(LetterSets.Where(row => row != MixedSet)) : name;
                // A short row is asked twice over, never the same letter twice in a row.
                var order = Shuffled(letters);
                if (!mixed)
                {
                    var again = Shuffled(letters);
                    if (again[0] == order[^1])
                        (again[0], again[^1]) = (again[^1], again[0]);
                    order.AddRange(again);
                }
                queue.AddRange(order.Take(RoundLength).Select(letter => LetterQuestion(letter, letters)));
            }
            else if (item == Daily)
                queue.AddRange(DailyWords.Words(words, everyday).Select(word => WordQuestion(word, words, false)));
            else if (item == Review)
                queue.AddRange(MyWords.Due.Take(ReviewLength).Select(entry => WordQuestion(entry.Word, words, false)));
            else
            {
                var theme = words.Where(word => word.Theme == name).ToList();
                // Words not spelled yet come first, so two rounds go through a whole theme.
                queue.AddRange(Shuffled(theme).OrderBy(LearnProgress.Knows).Take(RoundLength)
                    .Select(word => WordQuestion(word, theme, item == Gap, item == Spell)));
            }
            firstTryTotal = queue.Count;
            Open(item == Letters ? item.Title : $"{item.Title}  {name}", "", "‹ 목록", () => Overview(item));
            CreateTable();
            Ask();
        }

        // The page a round was started from.
        private void Overview(Lesson item)
        {
            if (item == Daily || item == Review)
                DailyPage();
            else
                Sets(item);
        }

        private static Question LetterQuestion(char letter, string near)
        {
            var all = string.Concat(LetterSets.Where(row => row != MixedSet));
            return new Question
            {
                Prompt = letter == 'を' ? "오 <size=34>(~을/를)</size>" : Sound(letter),
                Note = "이 소리가 나는 글자를 고르세요.",
                Answer = letter.ToString(),
                Given = new bool[1],
                Pool = Choices(letter, Shuffled(near).Concat(Shuffled(all)), 4)
            };
        }

        private static Question WordQuestion(BeginnerWord word, List<BeginnerWord> theme, bool gap, bool sound = false)
        {
            var answer = word.Word;
            var letters = Shuffled(theme.SelectMany(other => other.Word).Where(letter => answer.IndexOf(letter) < 0));
            var given = new bool[answer.Length];
            char[] pool;
            if (gap)
            {
                var empty = Random.Range(0, answer.Length);
                for (var i = 0; i < given.Length; i++)
                    given[i] = i != empty;
                pool = Choices(answer[empty], letters, 4);
            }
            else
                pool = Shuffled(answer.Concat(letters.Distinct().Take(2))).ToArray();
            return new Question
            {
                Prompt = word.Meaning,
                // 단어 맞추기 shows a new word with its sound, until it has been spelled once without help.
                // Everywhere else a word is asked by its meaning alone, so it has to be recalled.
                Note = sound && !LearnProgress.Knows(word) ? word.Reading : "",
                Answer = answer,
                Given = given,
                Pool = pool,
                Word = word
            };
        }

        // The right letter among others that do not sound the same.
        private static char[] Choices(char answer, IEnumerable<char> others, int count)
        {
            var chosen = new List<char> { answer };
            foreach (var other in others)
                if (chosen.Count < count && chosen.All(letter => Hangul.Of(letter) != Hangul.Of(other)))
                    chosen.Add(other);
            return Shuffled(chosen).ToArray();
        }

        private void CreateTable()
        {
            var card = Sheet(Fixed(page, "Prompt card", new Vector2(.5f, 1), new Vector2(.5f, 1), new Vector2(0, -146), new Vector2(860, 226)), 3f);
            var prompt = PaperLabel(card, "Prompt", "", new Vector2(.07f, .4f), new Vector2(.93f, .88f), 66);
            prompt.fontStyle = FontStyle.Bold;
            prompt.resizeTextForBestFit = true;
            prompt.resizeTextMinSize = 28;
            prompt.resizeTextMaxSize = 66;
            note = PaperLabel(card, "Note", "", new Vector2(.05f, .13f), new Vector2(.95f, .4f), 28);
            note.resizeTextForBestFit = true;
            note.resizeTextMinSize = 17;
            note.resizeTextMaxSize = 28;
            var felt = Pin(page, "Table", Vector2.zero, Vector2.one, new Vector2(150, 40), new Vector2(-150, -392));
            Skin(felt, "UiBoard", 1f);
            table = Box(felt, "Tiles", Vector2.zero, Vector2.one);
            // Pinned above the felt's own edge, clear of the tiles in the middle.
            hint = Control(Pin(felt, "Hint", Vector2.right, Vector2.right, new Vector2(-214, 48), new Vector2(-56, 120)), "힌트", Hint, fontSize: 24);
            next = Control(Pin(felt, "Next", Vector2.right, Vector2.right, new Vector2(-214, 128), new Vector2(-56, 208)), "다음", Ask,
                primary: true, fontSize: 27);
        }

        private void Ask()
        {
            if (queue.Count == 0)
            {
                Finish();
                return;
            }
            question = queue[0];
            queue.RemoveAt(0);
            asked++;
            slipped = locked = false;
            dragged = null;
            progress.text = $"{asked} / {asked + queue.Count}";
            page.Find("Prompt card/Prompt").GetComponent<Text>().text = question.Prompt;
            SetNote(question.Note);
            next.gameObject.SetActive(false);
            hint.interactable = true;
            foreach (Transform child in table)
                Destroy(child.gameObject);
            pieces.Clear();

            var length = question.Answer.Length;
            slots = new Image[length];
            for (var i = 0; i < length; i++)
            {
                slots[i] = Image(Fixed(table, "Slot " + i, Middle, Middle, SlotPoint(i), new Vector2(SlotSize, SlotSize)), Media.Sprite("UiTile"));
                slots[i].color = SlotColor;
            }
            var id = 0;
            for (var i = 0; i < length; i++)
                if (question.Given[i])
                    AddPiece(id++, question.Answer[i], SlotPoint(i), SlotSize, 0, i);
            var delay = .05f;
            for (var i = 0; i < question.Pool.Length; i++, delay += .035f)
                AddPiece(id++, question.Pool[i], new Vector2((i - (question.Pool.Length - 1) / 2f) * PoolStep, -86), PoolSize, delay, -1);
            Sound(Media.Tile);
        }

        private static readonly Color SlotColor = new(.02f, .1f, .07f, .5f);
        private static readonly Color SlotLit = new(1, .92f, .66f, .55f);

        private Vector2 SlotPoint(int slot) => new((slot - (question.Answer.Length - 1) / 2f) * SlotStep, 62);

        private void AddPiece(int id, char letter, Vector2 home, float size, float delay, int slot)
        {
            var piece = new Piece
            {
                Tile = new Match.Tile(id, letter), View = Instantiate(TilePrefab, table, false), Home = home, HomeSize = size, Slot = slot, Fixed = slot >= 0
            };
            piece.View.Bind(this, piece.Tile, null, null);
            piece.Rect.anchorMin = piece.Rect.anchorMax = piece.Rect.pivot = Middle;
            piece.Rect.anchoredPosition = home;
            Resize(piece, size);
            piece.View.Play(TileEffect.Deal, Time.unscaledTime + delay);
            pieces.Add(piece);
        }

        private static void Resize(Piece piece, float size)
        {
            piece.Rect.sizeDelta = new Vector2(size, size);
            piece.View.ScaleLetters(size / PrefabTile);
        }

        protected override void Update()
        {
            base.Update();
            if (!Asking)
                return;
            // Tiles glide to wherever they belong now.
            var step = 1 - Mathf.Exp(-Time.unscaledDeltaTime * 18);
            foreach (var piece in pieces)
            {
                if (piece == dragged)
                    continue;
                var target = piece.Slot >= 0 ? SlotPoint(piece.Slot) : piece.Home;
                var size = piece.Slot >= 0 ? SlotSize : piece.HomeSize;
                var position = piece.Rect.anchoredPosition;
                if ((position - target).sqrMagnitude > .01f)
                    piece.Rect.anchoredPosition = (position - target).sqrMagnitude < .5f ? target : Vector2.Lerp(position, target, step);
                var current = piece.Rect.sizeDelta.x;
                if (!Mathf.Approximately(current, size))
                {
                    current = Mathf.Abs(current - size) < .5f ? size : Mathf.Lerp(current, size, step);
                    Resize(piece, current);
                }
            }
        }

        private Piece InSlot(int slot) => pieces.Find(piece => piece.Slot == slot);
        private Piece Find(Match.Tile tile) => pieces.Find(piece => piece.Tile.Id == tile.Id);
        private bool Right(Piece piece) => piece.Slot >= 0 && piece.Tile.Letter == question.Answer[piece.Slot];

        // A tap sends a tile to the first empty slot, or back.
        public void ChooseVariant(Match.Tile tile, Match.Cell? cell, RectTransform source)
        {
            var piece = Find(tile);
            if (!Asking || locked || dragged != null || piece == null || piece.Fixed)
                return;
            if (piece.Slot >= 0)
                Place(piece, -1);
            else
            {
                var empty = Enumerable.Range(0, slots.Length).FirstOrDefault(slot => InSlot(slot) == null);
                if (InSlot(empty) == null)
                    Place(piece, empty);
            }
        }

        public void Inspect(Match.Tile tile, Match.Cell? cell)
        {
            if (Asking && lesson != Letters)
                Toast(tile.Letter + "   " + Hangul.Of(tile.Letter));
        }

        public void BeginTileDrag(Match.Tile tile, PointerEventData data)
        {
            var piece = Find(tile);
            if (!Asking || locked || dragged != null || piece == null || piece.Fixed)
                return;
            dragged = piece;
            pointer = data.pointerId;
            piece.Rect.SetAsLastSibling();
            DragLift.Play(piece.Rect, Media.Sprite("SoftShadow"));
            UpdateTileDrag(tile, data);
        }

        public void UpdateTileDrag(Match.Tile tile, PointerEventData data)
        {
            if (dragged == null || dragged.Tile.Id != tile.Id || data.pointerId != pointer ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(table, data.position, data.pressEventCamera, out var point))
                return;
            dragged.Rect.anchoredPosition = point;
            var over = SlotAt(point);
            for (var i = 0; i < slots.Length; i++)
                slots[i].color = i == over ? SlotLit : SlotColor;
        }

        // The nearest slot that can take a tile, if the pointer is reasonably close to it.
        private int SlotAt(Vector2 point)
        {
            var best = -1;
            for (var i = 0; i < slots.Length; i++)
            {
                var distance = SlotPoint(i) - point;
                if (Mathf.Abs(distance.x) <= SlotStep / 2 && Mathf.Abs(distance.y) <= SlotSize * .8f && !(InSlot(i)?.Fixed ?? false))
                    best = i;
            }
            return best;
        }

        public void FinishTileDrag(Match.Tile tile, Match.Cell? from, PointerEventData data)
        {
            if (dragged == null || dragged.Tile.Id != tile.Id || data.pointerId != pointer)
                return;
            var piece = dragged;
            var slot = SlotAt(piece.Rect.anchoredPosition);
            EndDrag();
            Place(piece, slot);
        }

        private void EndDrag()
        {
            if (dragged == null)
                return;
            if (dragged.View && dragged.View.TryGetComponent<DragLift>(out var lift))
            {
                lift.enabled = false;
                Destroy(lift);
                dragged.Rect.localScale = Vector3.one;
                dragged.Rect.localRotation = Quaternion.identity;
            }
            dragged = null;
            foreach (var slot in slots)
                if (slot)
                    slot.color = SlotColor;
        }

        private void Place(Piece piece, int slot)
        {
            if (slot != piece.Slot)
            {
                // Whatever was there changes places with the tile coming in.
                var other = slot >= 0 ? InSlot(slot) : null;
                if (other != null)
                    other.Slot = piece.Slot;
                piece.Slot = slot;
            }
            piece.View.Play(TileEffect.Settle, Time.unscaledTime);
            Sound(Media.Move);
            if (Enumerable.Range(0, slots.Length).All(index => InSlot(index) != null))
                Check();
        }

        private void SetNote(string text, bool warning = false)
        {
            note.text = text;
            note.color = warning ? Vermilion : PaperFaint;
        }

        private void Check()
        {
            locked = true;
            var wrong = pieces.Where(piece => piece.Slot >= 0 && !Right(piece)).ToList();
            if (wrong.Count > 0)
            {
                Slip();
                foreach (var piece in wrong)
                    piece.View.Play(TileEffect.Refuse, Time.unscaledTime);
                var letter = wrong[0].Tile.Letter;
                SetNote(question.Word == null ? $"{letter} 소리는 ‘{Sound(letter)}’입니다. 다시 골라 보세요." : "흔들린 타일을 다시 놓아 보세요.", true);
                Invoke(nameof(TakeBackWrong), .85f);
                return;
            }
            var start = Time.unscaledTime + .12f;
            foreach (var piece in pieces.Where(piece => piece.Slot >= 0).OrderBy(piece => piece.Slot))
            {
                piece.View.Play(TileEffect.Hop, start);
                start += .07f;
            }
            Solved();
        }

        private void TakeBackWrong()
        {
            foreach (var piece in pieces.Where(piece => piece.Slot >= 0 && !Right(piece)))
                piece.Slot = -1;
            locked = false;
        }

        // The first mistake or hint on a question: it does not count as solved at once, and comes back at the end.
        private void Slip()
        {
            if (slipped)
                return;
            slipped = true;
            if (question.Again)
                return;
            missed.Add(question.Word == null ? $"{question.Answer}  {Sound(question.Answer[0])}" : $"{question.Answer}  {question.Word.Meaning}");
            queue.Add(new Question
            {
                Prompt = question.Prompt, Note = question.Note, Answer = question.Answer, Given = question.Given,
                Pool = Shuffled(question.Pool).ToArray(), Word = question.Word, Again = true
            });
            progress.text = $"{asked} / {asked + queue.Count}";
        }

        private void Solved()
        {
            hint.interactable = false;
            if (!slipped && !question.Again)
                firstTry++;
            if (question.Word == null)
            {
                SetNote($"맞았습니다. {question.Answer} 소리는 ‘{Sound(question.Answer[0])}’입니다.");
                // Single letters go by quickly; a word waits until it has been read.
                Invoke(nameof(Ask), 1f);
                return;
            }
            WordBook.Add(new[] { (question.Word.Word, question.Word.Entry) });
            if (!slipped && (lesson == Spell || lesson == Daily))
                LearnProgress.Learn(question.Word);
            if (lesson == Daily)
                MyWords.Add(question.Word);
            else if (lesson == Review && !question.Again)
                MyWords.Grade(question.Word, !slipped);
            SetNote($"맞았습니다. {Written(question.Word)}, ‘{question.Word.Reading}’");
            next.gameObject.SetActive(true);
            PopIn.Play(next.gameObject, next.transform, .8f);
        }

        // Puts the first tile that is still missing where it belongs.
        private void Hint()
        {
            if (!Asking || locked || dragged != null)
                return;
            for (var slot = 0; slot < slots.Length; slot++)
            {
                var current = InSlot(slot);
                if (current != null && Right(current))
                    continue;
                var piece = pieces.Find(candidate => !Right(candidate) && !candidate.Fixed && candidate.Tile.Letter == question.Answer[slot]);
                if (current != null)
                    current.Slot = -1;
                Slip();
                piece.Slot = -1;
                Place(piece, slot);
                return;
            }
        }

        private void Finish()
        {
            question = null;
            var stars = firstTry == firstTryTotal ? 3 : firstTry >= firstTryTotal * .7f ? 2 : 1;
            if (lesson == Daily)
                DailyWords.Finish();
            else if (lesson != Review)
                LearnProgress.Finish(lesson.Key, set, stars);
            next.gameObject.SetActive(false);
            hint.interactable = false;

            var panel = Panel("Round result");
            PanelTitle(panel, Stars(stars));
            if (stars == 3)
            {
                var petals = Box(panel.parent, "Petals", Vector2.zero, Vector2.one);
                petals.SetAsFirstSibling();
                Petals.Create(petals, Media.Sprite("Petal"), 30);
            }
            // The marks a Japanese school gives: excellent, good, passed.
            StampDown.Play(Seal(panel, stars == 3 ? '優' : stars == 2 ? '良' : '可', new Vector2(.83f, .845f), Vector2.zero, 132, 9),
                panel, () => Sound(Media.Tile));
            PaperLabel(panel, "Score", $"{firstTryTotal}개 가운데 {firstTry}개를 한 번에 맞혔습니다." +
                (lesson == Daily ? $"\n<size=23>{DailyWords.Streak}일째 이어 가고 있습니다. 단어는 내 단어장에 담았습니다.</size>" : ""), new Vector2(.13f, .6f), new Vector2(.87f, .75f), 28);
            var list = PaperLabel(panel, "Missed", missed.Count == 0 ? "틀린 문제가 없습니다." : "다시 볼 것\n" + string.Join("\n", Pairs(missed)),
                new Vector2(.13f, .22f), new Vector2(.87f, .59f), 25);
            list.color = PaperFaint;
            list.lineSpacing = 1.12f;
            list.resizeTextForBestFit = true;
            list.resizeTextMinSize = 16;
            list.resizeTextMaxSize = 25;
            var (item, name) = (lesson, set);
            void Go(Action action)
            {
                Destroy(panel.parent.gameObject);
                action();
            }
            var again = Control(Box(panel, "Again", new Vector2(.12f, .08f), new Vector2(.36f, .195f)), item == Review ? "복습 계속하기" : "다시 하기",
                () => Go(() => StartRound(item, name)));
            again.interactable = item != Review || MyWords.Due.Count > 0;
            Control(Box(panel, "Back", new Vector2(.38f, .08f), new Vector2(.62f, .195f)), "목록", () => Go(() => Overview(item)));
            if (item == Daily || item == Review)
            {
                Control(Box(panel, "My words", new Vector2(.64f, .08f), new Vector2(.88f, .195f)), "내 단어장", () => Go(MyWordsPage), primary: true);
                return;
            }
            var names = item == Letters ? LetterSets : Themes();
            var following = Array.IndexOf(names, name) + 1;
            var forward = Control(Box(panel, "Following", new Vector2(.64f, .08f), new Vector2(.88f, .195f)), "다음 묶음", () => Go(() =>
            {
                if (item == Letters && names[following] != MixedSet)
                    Study(names[following]);
                else
                    StartRound(item, names[following]);
            }), primary: true);
            forward.interactable = following < names.Length;
        }

        // The kana, with its kanji spelling if it has one.
        private static string Written(BeginnerWord word) => word.Spelling.Length > 0 ? $"{word.Word}({word.Spelling})" : word.Word;

        private void DailyPage()
        {
            lesson = Daily;
            var today = DailyWords.Words(words, everyday);
            var due = MyWords.Due.Count;
            var streak = DailyWords.Streak;
            var area = Open("오늘의 단어", DailyWords.Done ? $"오늘 완료, {streak}일 연속" : streak > 0 ? $"{streak}일 연속" : "", "‹ 메뉴", () => SceneManager.LoadScene("MainMenu"));
            var sheet = Sheet(Pin(area, "Daily", Vector2.zero, Vector2.one, new Vector2(150, 44), new Vector2(-150, -150)), 2f);
            // Five to a column: kana with its sound beneath, then the meaning with its kanji beneath.
            var columns = today.Count > 5 ? 2 : 1;
            var list = Box(sheet, "List", new Vector2(columns == 1 ? .28f : .07f, .3f), new Vector2(columns == 1 ? .72f : .93f, .92f));
            for (var i = 0; i < today.Count; i++)
            {
                var word = today[i];
                var left = (float)(i / 5) / columns;
                var top = 1 - i % 5 / 5f;
                var row = Box(list, "Word " + word.Word, new Vector2(left + .02f, top - .2f), new Vector2(left + 1f / columns - .02f, top));
                Cell(row, word.Word, 0, .4f, .4f, .98f, 30, PaperText, true);
                Cell(row, word.Reading, 0, .4f, .06f, .44f, 19, Vermilion, false);
                var written = word.Spelling.Length > 0;
                Cell(row, word.Meaning, .43f, 1, written ? .4f : .1f, written ? .98f : .9f, 25, PaperText, false);
                if (written)
                    Cell(row, word.Spelling, .43f, 1, .06f, .44f, 19, PaperFaint, false);
                if (i % 5 < 4 && i < today.Count - 1)
                    Rule(row);
            }
            // How many a day and how hard, on the left; what to do now, on the right.
            Options(sheet, "하루", .215f, DailyWords.Counts.Select(count => count + "개").ToArray(), Array.IndexOf(DailyWords.Counts, DailyWords.Count),
                index => DailyWords.Count = DailyWords.Counts[index]);
            Options(sheet, "단어", .115f, DailyWords.LevelNames, DailyWords.Level, index => DailyWords.Level = index);
            Control(Box(sheet, "Study today", new Vector2(.45f, .085f), new Vector2(.61f, .245f)), DailyWords.Done ? "다시 외우기" : "외우기",
                () => StartRound(Daily, ""), primary: !DailyWords.Done, fontSize: 28);
            var review = Control(Box(sheet, "Review", new Vector2(.62f, .085f), new Vector2(.77f, .245f)), due > 0 ? $"복습 {due}개" : "복습 없음",
                () => StartRound(Review, ""), primary: DailyWords.Done && due > 0, fontSize: 25);
            review.interactable = due > 0;
            Control(Box(sheet, "My words", new Vector2(.78f, .085f), new Vector2(.93f, .245f)), "내 단어장", MyWordsPage, fontSize: 25);
        }

        private void Options(RectTransform sheet, string title, float y, string[] names, int selected, Action<int> choose)
        {
            PaperLabel(sheet, title, title, new Vector2(.075f, y - .045f), new Vector2(.13f, y + .045f), 23, TextAnchor.MiddleLeft);
            for (var i = 0; i < names.Length; i++)
            {
                var index = i;
                Control(Box(sheet, title + " " + names[i], new Vector2(.135f + i * .085f, y - .044f), new Vector2(.215f + i * .085f, y + .044f)), names[i], () =>
                {
                    choose(index);
                    PlayerPrefs.Save();
                    Sound(Media.Tile);
                    DailyPage();
                    if (DailyWords.Done)
                        Toast("내일 단어부터 바뀝니다");
                }, primary: i == selected, fontSize: 21);
            }
        }

        private void Cell(RectTransform row, string value, float left, float right, float bottom, float top, int size, Color color, bool bold)
        {
            var text = Label(Box(row, "Cell", new Vector2(left, bottom), new Vector2(right, top)), value, size, color, TextAnchor.MiddleLeft);
            text.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 13;
            text.resizeTextMaxSize = size;
        }

        private static void Rule(RectTransform row)
        {
            var rule = Box(row, "Rule", Vector2.zero, Vector2.right);
            rule.sizeDelta = new Vector2(0, 1.5f);
            Image(rule).color = new Color(PaperText.r, PaperText.g, PaperText.b, .18f);
        }

        // Every word the player keeps, newest first.
        private void MyWordsPage()
        {
            lesson = Review;
            var entries = MyWords.All.ToList();
            var area = Open("내 단어장", entries.Count > 0 ? $"{entries.Count}개, 외운 단어 {entries.Count(entry => entry.Learned)}개" : "", "‹ 오늘", DailyPage);
            var sheet = Sheet(Pin(area, "My words", Vector2.zero, Vector2.one, new Vector2(150, 44), new Vector2(-150, -150)), 2f);
            if (entries.Count == 0)
            {
                PaperLabel(sheet, "Empty", "아직 담은 단어가 없습니다.\n오늘의 단어를 외우거나, 메뉴의 단어장에서 ‘복습 추가’를 누르면 여기에 모입니다.",
                    new Vector2(.1f, .3f), new Vector2(.9f, .7f), 25).lineSpacing = 1.2f;
                return;
            }
            var viewport = Box(sheet, "Viewport", new Vector2(.06f, .08f), new Vector2(.94f, .92f));
            viewport.gameObject.AddComponent<RectMask2D>();
            Image(viewport, raycast: true).color = Color.clear;
            const float height = 74;
            var content = Box(viewport, "Content", new Vector2(0, 1), Vector2.one);
            content.pivot = new Vector2(.5f, 1);
            content.sizeDelta = new Vector2(0, entries.Count * height);
            var shown = 0;
            void ShowMore()
            {
                for (var end = Mathf.Min(shown + 30, entries.Count); shown < end; shown++)
                {
                    var entry = entries[shown];
                    var row = Pin(content, "Word " + entry.Word.Word, new Vector2(0, 1), Vector2.one,
                        new Vector2(0, -(shown + 1) * height), new Vector2(0, -shown * height));
                    Cell(row, entry.Word.Word, .01f, .25f, .4f, .98f, 28, PaperText, true);
                    Cell(row, entry.Word.Reading, .01f, .25f, .06f, .44f, 18, Vermilion, false);
                    Cell(row, entry.Word.Spelling, .26f, .43f, .1f, .9f, 26, PaperFaint, false);
                    Cell(row, entry.Word.Meaning, .44f, .72f, .1f, .9f, 24, PaperText, false);
                    Cell(row, When(entry), .73f, .89f, .1f, .9f, 19, entry.Learned ? Vermilion : PaperFaint, false);
                    Control(Pin(row, "Remove", new Vector2(1, .5f), new Vector2(1, .5f), new Vector2(-96, -24), new Vector2(-4, 24)), "빼기", () =>
                    {
                        MyWords.Remove(entry);
                        MyWordsPage();
                    }, fontSize: 18);
                    Rule(row);
                }
            }
            ShowMore();
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30;
            scroll.onValueChanged.AddListener(_ =>
            {
                while (shown < entries.Count && shown * height - content.anchoredPosition.y < viewport.rect.height * 2)
                    ShowMore();
            });
        }

        private static string When(MyWord entry)
        {
            var days = entry.Due - DailyWords.Today;
            return entry.Learned ? "외운 단어" : days <= 0 ? "오늘 복습" : days == 1 ? "내일 복습" : days + "일 뒤 복습";
        }

        // Two to a line, so ten misses still fit.
        private static IEnumerable<string> Pairs(List<string> items) =>
            Enumerable.Range(0, (items.Count + 1) / 2).Select(i => string.Join("        ", items.Skip(i * 2).Take(2)));
    }
}

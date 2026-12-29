using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace KotobaLink
{
    public sealed class BoardScreen : KotobaScreen, ITileTable
    {
        private const float CellSize = 64;
        private const float RackSize = 62;
        private const float RackTile = 56;
        private const int RackColumns = 14;
        private const float TileSize = 59;
        private static readonly Vector2 TopLeft = new(0, 1);
        private static readonly Color HintGlow = new(1, .84f, .28f);
        // Every seat has its own color: its header column, its turn, the tiles it is placing and the ones it just
        // played all share it, so with four players it is always clear who is doing what. Light enough to tint a
        // tile face and keep the letter readable, and none of them close to the gold hint glow.
        private static readonly Color[] SeatColors =
        {
            new(1f, .6f, .52f),   // vermilion
            new(.55f, .82f, 1f),  // sky
            new(.6f, .93f, .62f), // jade
            new(.82f, .68f, 1f),  // wisteria
        };
        private static Color SeatColor(int seat) => SeatColors[Mathf.Clamp(seat, 0, SeatColors.Length - 1)];
        private readonly Dictionary<int, TileView> tiles = new();
        private readonly HashSet<int> hinted = new();
        private readonly HashSet<int> hintBoardIds = new();
        private readonly List<Button> controls = new();
        private readonly CancellationTokenSource lifetime = new();
        private Match match;
        private WordDictionary dictionary;
        private BotBrain brain;
        private RectTransform boardViewport;
        private RectTransform boardContent;
        private RectTransform rackViewport;
        private RectTransform rackContent;
        private ScrollRect rackScroll;
        private Text status;
        private Text[] seatCounts;
        private Image[] seatCards;
        private Image[] seatBars;
        private Text[] seatCaptions;
        private Text deckCount;
        private Text hintCaption;
        private Button undo;
        private Image dropMark;
        private int rackColumns = RackColumns;
        private string[] hintWords;
        private string[] highlightedWords;
        private bool busy;
        private bool recorded;
        private int activePointer;
        private int activeTile;
        private TileView ghost;
        private CanvasGroup dragSource;
        private Coroutine tooltipRoutine;
        private RectTransform tooltip;
        private RectTransform variantPicker;
        public TileView TilePrefab;

        /// <summary>Set before the scene loads: a beginners' game with few tiles and easy words, reached from the lessons.</summary>
        public static bool Lesson { get; set; }
        private static string MenuScene => Lesson ? "Learn" : "MainMenu";
        public bool ShowReadings => Readings == 2;
        private int BotCount => Lesson ? 1 : Opponents;

        // The seat this device plays: 0 offline and for the online host, the given seat for an online guest.
        private int Local;
        private List<Match.Tile> Mine => match.Seats[Local].Hand;
        private bool Solo => match.Seats.Count == 2;
        // Online: null offline. The host keeps the real match; a guest rebuilds its view from every state the host sends.
        private Online online;
        private bool Host => online != null && online.IsHost;
        private bool Guest => online != null && !online.IsHost;
        private bool othersRunning;
        private bool waitingForHost;
        // Offline against one bot: whether it made a word on its last turn.
        private bool botPlayed;
        private (int turns, int seat) turnStamp = (-1, -1);
        private float turnStarted;
        private float guestDeadline;
        private Text timer;
        // Online: the board the current player is arranging, shown live until the turn is submitted.
        private Dictionary<Match.Cell, Match.Tile> preview;
        private int previewSeat = -1;
        private string sharedLayout;
        private (int turns, int seat) sharedTurn = (-1, -1);
        private Dictionary<Match.Cell, Match.Tile> ShownBoard => preview ?? match.Board;
        // What the board showed after the last render, so tiles that disappear can fly back to their owner.
        private Dictionary<int, (Match.Tile tile, Match.Cell cell)> lastShown = new();
        private RectTransform flyLayer;
        // Effects still playing, by tile. The tile objects are rebuilt on every render, so each picks its effect up again.
        private readonly Dictionary<int, (TileEffect effect, float start)> effects = new();
        private string errorText;
        private float errorAt = -10;
        // Tiles still in the air: their real tile stays invisible, through any re-render, until they land.
        private readonly HashSet<int> landing = new();

        /// <summary>The name to show for a seat: "나" for this device.</summary>
        private string Who(int seat) => seat == Local ? "나" : match.Seats[seat].Name;

        protected override void Awake()
        {
            base.Awake();
            // Turns run on a timer, so the screen must not dim and lock in the middle of one.
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            dictionary = new WordDictionary(Media.Dictionary.text);
            online = Online.Instance != null && Online.Instance.Playing ? Online.Instance : null;
            if (online != null)
                Lesson = false;
            if (Lesson)
                dictionary.Teach(BeginnerWords.Parse(Media.BeginnerWords.text));
            brain = new BotBrain(dictionary);
            CreateMatch();
            Background("BoardCloth");
            // Decorations sit in the screen corners at a fixed size, clear of the buttons on every aspect ratio.
            Corner("ClothCornerTL", Vector2.up, new Vector2(-24, 0), new Vector2(322, 306));
            Corner("ClothCornerTR", Vector2.one, new Vector2(25, 0), new Vector2(275, 216));
            Corner("ClothCornerBL", Vector2.zero, Vector2.zero, new Vector2(297, 262));
            Corner("ClothCornerBR", Vector2.right, Vector2.zero, new Vector2(433, 336));
            CreateHeader();
            CreateBoard();
            CreateRack();
            Register("Draw tile", "타일 뽑기", Vector2.zero, new Vector2(136, 119), new Vector2(312, 200), () => EndTurn(true));
            hintCaption = Register("Hint", "힌트", Vector2.zero, new Vector2(136, 32), new Vector2(312, 113), RequestHint)
                .GetComponentInChildren<Text>();
            Register("Check", "검사", Vector2.right, new Vector2(-312, 119), new Vector2(-136, 200), () => EndTurn(false),
                primary: true, fontSize: 30);
            Register("Reset", "되돌리기", Vector2.right, new Vector2(-312, 32), new Vector2(-136, 113), ResetTurn);
            PlayEffect(Mine.Select(tile => tile.Id), TileEffect.Deal, .035f, .15f);
            Render();
            if (Host)
            {
                online.SubmissionReceived += OnSubmission;
                online.SeatLeft += OnSeatLeft;
                online.PreviewReceived += OnPreview;
                TurnEnded();
                AnnounceTurn();
            }
            if (Guest)
            {
                online.StateReceived += ApplyState;
                online.ErrorReceived += OnHostError;
                online.PreviewReceived += OnPreview;
                if (online.LatestState != null)
                    ApplyState(online.LatestState);
            }
            if (online != null)
                online.Closed += OnConnectionClosed;
            if (Lesson)
                ShowTooltip("타일을 판으로 끌어 단어를 만들고 ‘검사’를 누르세요. 모두 쓰면 승리!\n" +
                    "か를 누르면 が로 바꿀 수 있습니다.\n떠오르는 단어가 없으면 ‘힌트’를 누르세요.", 10f);
        }

        private void CreateMatch()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            WebHost.Count(Lesson ? "practice-start" : "match-start");
#endif
            var seed = UnityEngine.Random.Range(0, int.MaxValue);
            if (online == null)
            {
                var seats = new List<Match.Seat> { new("나", Match.SeatKind.Human) };
                for (var i = 1; i <= BotCount; i++)
                    seats.Add(new Match.Seat(BotCount == 1 ? "상대" : "상대 " + i, Match.SeatKind.Bot));
                match = Lesson ? Match.Small(dictionary, seed, seats, dictionary.Words) : new Match(dictionary, seed, seats);
                return;
            }
            if (online.IsHost)
            {
                // Who goes first is random online, since the first seat wins more often.
                var seats = online.Names.Select((name, i) => new Match.Seat(name, i == 0 ? Match.SeatKind.Human : Match.SeatKind.Remote)).ToList();
                match = new Match(dictionary, seed, seats, UnityEngine.Random.Range(0, seats.Count));
                return;
            }
            // A guest shows an empty table until the host's first state arrives.
            Local = online.Seat;
            waitingForHost = true;
            busy = true;
            var names = online.Names.ToArray();
            match = Match.Restore(dictionary, new MatchState
            {
                Seat = Local,
                Names = names,
                Counts = names.Select(_ => Match.StartingHand).ToArray(),
                WordCounts = new int[names.Length],
                LastWords = names.Select(_ => "").ToArray(),
                Current = (Local + 1) % names.Length,
                Winner = -1,
                Board = Array.Empty<PlacedTile>(),
                Hand = Array.Empty<PlacedTile>()
            });
        }

        private void Corner(string art, Vector2 corner, Vector2 position, Vector2 size)
        {
            var rect = Fixed(Root, art, corner, corner, position, size);
            Image(rect, Media.Sprite(art));
            // Above the background, below the safe area that holds every control.
            rect.SetSiblingIndex(Safe.GetSiblingIndex());
        }

        protected override void Update()
        {
            base.Update();
            // Viewport sizes are only final after the canvas has scaled, so keep them up to date here.
            // No scrolling: rows fill the felt's height (bigger tiles on tall screens), and the board shrinks
            // whenever needed so every used column plus two empty ones stays visible.
            var scale = Mathf.Clamp(boardViewport.rect.height / (Match.Rows * CellSize), .5f, 1.6f);
            var used = ShownBoard.Count == 0 ? 0 : ShownBoard.Keys.Max(cell => cell.Column) + 1;
            var needed = Mathf.Min(Match.Columns, used + 2);
            scale = Mathf.Min(scale, boardViewport.rect.width / (needed * CellSize));
            if (!ghost && Mine.Count > 0 && RackColumnsFor(Mine.Count) != rackColumns)
                Render();
            if (scale > 0 && !Mathf.Approximately(boardContent.localScale.x, scale))
                boardContent.localScale = new Vector3(scale, scale, 1);
            if (online != null)
                UpdateTimer();
            ShowTurnSeat();
            ShowError();
        }

        private void CreateHeader()
        {
            Control(Pin(Safe, "Main menu", Vector2.up, Vector2.up, new Vector2(136, -110), new Vector2(240, -50)), Lesson ? "‹ 첫걸음" : "‹ 메뉴",
                LeaveToMenu, fontSize: 19);
            Control(Pin(Safe, "Settings", Vector2.up, Vector2.up, new Vector2(250, -110), new Vector2(354, -50)), "설정",
                Settings, fontSize: 19);
            var title = DisplayLabel(Pin(Safe, "Game title", Vector2.up, Vector2.up, new Vector2(368, -114), new Vector2(590, -50)),
                "Kotoba Link", 37, Ivory, TextAnchor.MiddleLeft);
            title.resizeTextForBestFit = true;
            title.resizeTextMinSize = 24;
            title.resizeTextMaxSize = 37;

            // One column per seat plus the deck; narrower columns once there are more opponents.
            var columns = match.Seats.Count + 1;
            var width = columns * (Solo ? 143f : 104f);
            var counts = Pin(Safe, "Tile counts", Vector2.one, Vector2.one, new Vector2(-152 - width, -128), new Vector2(-152, -42));
            Skin(counts, "UiPill", 2.4f);
            seatCounts = new Text[match.Seats.Count];
            seatCaptions = new Text[match.Seats.Count];
            seatCards = new Image[match.Seats.Count];
            seatBars = new Image[match.Seats.Count];
            for (var i = 0; i < columns; i++)
            {
                var left = Mathf.Lerp(.035f, .966f, (float)i / columns) + (i > 0 ? .005f : 0);
                var right = Mathf.Lerp(.035f, .966f, (float)(i + 1) / columns) - (i < columns - 1 ? .005f : 0);
                if (i == match.Seats.Count)
                {
                    deckCount = Stat(counts, "남은 타일", left, right, false, out _);
                    break;
                }
                seatCounts[i] = Stat(counts, Caption(i), left, right, true, out seatCaptions[i]);
                // Behind the column, a wash of the seat's color that pulses on its turn, and a bar along the bottom.
                var card = (RectTransform)seatCounts[i].transform.parent;
                var wash = Box(card, "Turn wash", new Vector2(-.1f, -.2f), new Vector2(1.1f, 1.25f));
                wash.SetAsFirstSibling();
                seatCards[i] = Image(wash, Media.Sprite("SoftGlow"));
                seatCards[i].color = Color.clear;
                var bar = Box(card, "Turn bar", new Vector2(.2f, -.08f), new Vector2(.8f, -.08f));
                bar.sizeDelta = new Vector2(0, 3);
                seatBars[i] = Image(bar);
                seatBars[i].color = Color.clear;
                seatCaptions[i].color = SeatColor(i);
            }

            // Stretches between the title and the counts, so wide phones get a wider status line.
            var statusArea = Pin(Safe, "Status area", Vector2.up, Vector2.one, new Vector2(594, -128), new Vector2(-179 - width, -42));
            Skin(statusArea, "UiPill", 2.4f);
            var mark = Fixed(statusArea, "Turn accent", new Vector2(.5f, .2f), new Vector2(.5f, .5f),
                Vector2.zero, new Vector2(34, 2));
            Image(mark).color = Gold;
            // Online, the right end holds the turn countdown.
            status = Label(Box(statusArea, "Turn status", new Vector2(.06f, .26f), new Vector2(online != null ? .8f : .94f, .94f)),
                "내 차례", 25, Ivory);
            status.resizeTextForBestFit = true;
            status.resizeTextMinSize = 17;
            status.resizeTextMaxSize = 25;
            // Online turn countdown, at the right end of the status line.
            timer = DisplayLabel(Box(statusArea, "Turn timer", new Vector2(.78f, .2f), new Vector2(.96f, .9f)), "", 24, Gold,
                TextAnchor.MiddleRight);
        }

        // The seat whose turn it is: its column's wash breathes in its color and its bar lights up.
        private void ShowTurnSeat()
        {
            if (seatCards == null)
                return;
            var pulse = .5f + .5f * Mathf.Sin(Time.unscaledTime * 4);
            for (var i = 0; i < seatCards.Length; i++)
            {
                var active = !match.Over && match.Current == i;
                var color = SeatColor(i);
                seatCards[i].color = active ? new Color(color.r, color.g, color.b, Mathf.Lerp(.3f, .55f, pulse)) : Color.clear;
                seatBars[i].color = active ? color : Color.clear;
                // Its own color would sink into the light behind it.
                seatCaptions[i].color = active ? Color.white : color;
            }
        }

        // Why a turn was refused: the status line turns red and shakes, until something else is written there.
        private void Refuse(string message)
        {
            status.text = errorText = message;
            errorAt = Time.unscaledTime;
            // Point at the words themselves too, so the player need not hunt for them.
            foreach (var run in match.Words().Where(run => !dictionary.Contains(run.Word)))
                PlayEffect(run.Tiles.Select(tile => tile.Id), TileEffect.Refuse);
        }

        private void ShowError()
        {
            var active = status.text == errorText;
            status.color = active ? new Color(1f, .7f, .6f) : Ivory;
            var left = active ? Mathf.Clamp01(1 - (Time.unscaledTime - errorAt) / .4f) : 0;
            status.rectTransform.anchoredPosition = Vector2.right * (Mathf.Sin(left * Mathf.PI * 6) * 9 * left);
        }

        /// <param name="stagger">Seconds between one tile and the next.</param>
        private void PlayEffect(IEnumerable<int> ids, TileEffect effect, float stagger = 0, float delay = 0)
        {
            var start = Time.unscaledTime + delay;
            foreach (var id in ids)
            {
                effects[id] = (effect, start);
                if (tiles.TryGetValue(id, out var view))
                    view.Play(effect, start);
                start += stagger;
            }
        }

        // The words this device just had accepted jump one letter at a time.
        private void CelebrateWords()
        {
            var words = match.Seats[Local].LastWords;
            PlayEffect(match.Words().Where(run => words.Contains(run.Word)).SelectMany(run => run.Tiles).Select(tile => tile.Id),
                TileEffect.Hop, .06f);
        }

        // A seat's name written in its color, for the status line.
        private string Tinted(int seat) => $"<color=#{ColorUtility.ToHtmlStringRGB(SeatColor(seat))}>{Who(seat).Replace("<", "＜")}</color>";

        // The same name for the paper tooltip: the light seat colors would vanish on paper, so a deeper shade.
        private string OnPaper(int seat) =>
            $"<color=#{ColorUtility.ToHtmlStringRGB(Color.Lerp(SeatColor(seat), Color.black, .45f))}>{Who(seat).Replace("<", "＜")}</color>";

        private string Caption(int seat) => seat == Local ? "내 타일" : Solo && online == null ? "상대 타일" : match.Seats[seat].Name;

        private Text Stat(RectTransform parent, string caption, float left, float right, bool separator, out Text label)
        {
            var card = Box(parent, caption, new Vector2(left, .16f), new Vector2(right, .87f));
            if (separator)
            {
                var line = Box(card, "Divider", new Vector2(1, .13f), new Vector2(1, .87f));
                line.sizeDelta = new Vector2(1, 0);
                Image(line).color = new Color(.86f, .67f, .44f, .32f);
            }
            // Overflow so a line taller than its small box never disappears (the serif font's line is tall).
            label = Label(Box(card, "Label", new Vector2(0, .56f), Vector2.one), caption, 16, Ivory);
            label.verticalOverflow = VerticalWrapMode.Overflow;
            var value = DisplayLabel(Box(card, "Value", Vector2.zero, new Vector2(1, .60f)),
                "", 29, Gold, TextAnchor.MiddleCenter);
            value.verticalOverflow = VerticalWrapMode.Overflow;
            return value;
        }

        private Button Register(string name, string caption, Vector2 anchor, Vector2 min, Vector2 max, Action action,
            bool primary = false, int fontSize = 25)
        {
            var button = Control(Pin(Safe, name, anchor, anchor, min, max), caption, action, primary, fontSize);
            controls.Add(button);
            return button;
        }

        private void CreateBoard()
        {
            // Fills the space between the header and the rack: wide screens show more columns, tall ones bigger tiles.
            var area = Pin(Safe, "Board", Vector2.zero, Vector2.one, new Vector2(152, 222), new Vector2(-152, -156));
            Skin(area, "UiBoard", 1f);
            // Inside the felt, leaving room for the scrollbar and buttons along the bottom.
            boardViewport = Box(area, "Cells viewport", Vector2.zero, Vector2.one);
            boardViewport.offsetMin = new Vector2(50, 70);
            boardViewport.offsetMax = new Vector2(-50, -46);
            boardViewport.gameObject.AddComponent<RectMask2D>();
            boardContent = Fixed(boardViewport, "Tiles", TopLeft, TopLeft, Vector2.zero,
                new Vector2(Match.Columns * CellSize, Match.Rows * CellSize));
            // Faint stitched corners on the felt show where tiles can go.
            var stitches = Image(Fixed(boardContent, "Cell stitches", TopLeft, TopLeft, Vector2.zero, boardContent.sizeDelta),
                Media.Sprite("CellStitch"));
            stitches.type = UnityEngine.UI.Image.Type.Tiled;
            stitches.color = new Color(.86f, 1, .9f, .2f);
            dropMark = Image(Fixed(boardContent, "Drop mark", TopLeft, TopLeft, Vector2.zero,
                new Vector2(TileSize, TileSize)), Media.Sprite("UiTile"));
            // A see-through tile already lying where the held one would land.
            dropMark.color = new Color(1, .92f, .66f, .5f);
            dropMark.gameObject.SetActive(false);
            undo = Control(Pin(area, "Undo", Vector2.right, Vector2.right, new Vector2(-369, 9), new Vector2(-214, 61)), "한 수 취소",
                UndoMove, fontSize: 19);
            controls.Add(undo);
            controls.Add(Control(Pin(area, "Sort hand", Vector2.right, Vector2.right, new Vector2(-201, 9), new Vector2(-45, 61)), "정렬",
                SortHand, fontSize: 19));
        }

        // Two-row wooden rack: one board, a rounded lip under each row. The art is 186 high and slices sideways,
        // so the rack keeps its height and simply gets longer (more tiles per row) on wide screens.
        private void CreateRack()
        {
            var rack = Pin(Safe, "Hand rack", Vector2.zero, Vector2.right, new Vector2(320, 22), new Vector2(-320, 208));
            RackLayer(rack, "Board", "RackBoard");
            rackViewport = Pin(rack, "Rack viewport", Vector2.zero, Vector2.one, new Vector2(46, 28), new Vector2(-46, -6));
            rackViewport.gameObject.AddComponent<RectMask2D>();
            Image(rackViewport, raycast: true).color = Color.clear;
            rackContent = Fixed(rackViewport, "Rack tiles", TopLeft, TopLeft, Vector2.zero, new Vector2(RackSize * RackColumns, 152));
            rackScroll = Scroll(rack, rackViewport, rackContent);
            rackScroll.scrollSensitivity = 30;
            // Lips go over both rows: each covers only the foot of the row above it.
            RackLayer(rack, "Back lip", "RackBackLip");
            RackLayer(rack, "Front lip", "RackFrontLip");
        }

        private void RackLayer(RectTransform rack, string name, string art) =>
            Skin(Box(rack, name, Vector2.zero, Vector2.one), art, 1f);

        // Tiles per row: as many as fit the rack's width, never fewer than half the hand (two rows).
        private int RackColumnsFor(int count)
        {
            var fit = Mathf.Max(RackColumns, Mathf.FloorToInt(rackViewport.rect.width / RackSize));
            return Mathf.Max(fit, (count + 1) / 2);
        }

        private static Vector2 RackPoint(int index, int columns) =>
            new(index % columns * RackSize + (RackSize - RackTile) / 2, -11 - index / columns * 82);

        private static ScrollRect Scroll(RectTransform area, RectTransform viewport, RectTransform content)
        {
            var scroll = area.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.vertical = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            return scroll;
        }

        private static Vector2 CellPoint(Match.Cell cell) =>
            new(cell.Column * CellSize + (CellSize - TileSize) / 2, -cell.Row * CellSize - (CellSize - TileSize) / 2);

        /// <param name="from">The seat that moved: its new tiles fly in from its spot in the header and the ones it
        /// took back fly home. Without it, new tiles just drop into place.</param>
        private void Render(Dictionary<int, Match.Cell> beforeBot = null, HashSet<int> newTiles = null, int from = -1)
        {
            var rackScrollPosition = rackScroll.horizontalNormalizedPosition;
            foreach (var tile in tiles.Values)
            {
                tile.gameObject.SetActive(false);
                Destroy(tile.gameObject);
            }
            tiles.Clear();
            // Fill the first row, then the second; past two full rows both grow and the rack scrolls sideways.
            rackColumns = RackColumnsFor(Mine.Count);
            rackContent.sizeDelta = new Vector2(RackSize * rackColumns, 152);
            for (var i = 0; i < Mine.Count; i++)
                AddTile(Mine[i], null, rackContent, TopLeft, RackPoint(i, rackColumns), RackTile);
            if (preview != null && (previewSeat != match.Current || match.Over))
                preview = null;
            var flying = from >= 0 && from != Local && from < seatCounts.Length;
            var order = 0;
            foreach (var pair in ShownBoard.OrderBy(pair => pair.Key.Column).ThenBy(pair => pair.Key.Row))
            {
                var view = AddTile(pair.Value, pair.Key, boardContent, TopLeft, CellPoint(pair.Key));
                if (beforeBot != null && beforeBot.TryGetValue(pair.Value.Id, out var old) && !old.Equals(pair.Key))
                    StartCoroutine(Animate((RectTransform)view.transform, CellPoint(old), CellPoint(pair.Key)));
                else if (newTiles != null && newTiles.Contains(pair.Value.Id))
                {
                    if (flying)
                    {
                        landing.Add(pair.Value.Id);
                        Hide(view, true);
                        StartCoroutine(Fly(pair.Value, from, pair.Key, true, order++ * .07f));
                    }
                    else
                        StartCoroutine(Animate((RectTransform)view.transform, CellPoint(pair.Key) + Vector2.up * 70, CellPoint(pair.Key)));
                }
            }
            if (flying)
            {
                var shownIds = ShownBoard.Values.Select(tile => tile.Id).ToHashSet();
                foreach (var gone in lastShown.Values.Where(entry => !shownIds.Contains(entry.tile.Id)))
                    StartCoroutine(Fly(gone.tile, from, gone.cell, false, order++ * .07f));
            }
            lastShown = ShownBoard.ToDictionary(pair => pair.Value.Id, pair => (pair.Value, pair.Key));
            rackScroll.horizontalNormalizedPosition = rackScrollPosition;
            // Tiles someone has laid out but not submitted already count as gone from their hand.
            var saved = match.Board.Values.Select(tile => tile.Id).ToHashSet();
            var pending = preview == null ? 0 : preview.Values.Count(tile => !saved.Contains(tile.Id));
            for (var i = 0; i < seatCounts.Length; i++)
            {
                var count = match.Seats[i].Hand.Count - (preview != null && i == previewSeat ? pending : 0);
                seatCounts[i].text = Mathf.Max(0, count).ToString();
                seatCaptions[i].color = SeatColor(i);
                seatCaptions[i].text = Caption(i);
            }
            deckCount.text = match.DeckCount.ToString();
            foreach (var button in controls)
                button.interactable = match.CanEdit && !busy;
            undo.interactable = match.CanUndo && !busy;
            ShareLayout();
        }

        // Online, on this device's turn: every change to the board goes out so the others watch the word take shape.
        private void ShareLayout()
        {
            if (online == null || !match.CanEdit || waitingForHost)
                return;
            var layout = match.Layout();
            var key = string.Join(";", layout.OrderBy(tile => tile.Id).Select(tile => $"{tile.Id},{tile.Letter},{tile.Row},{tile.Column}"));
            var turn = (match.Turns, match.Current);
            if (turn != sharedTurn)
            {
                // The turn's starting board is what everyone already has.
                sharedTurn = turn;
                sharedLayout = key;
                return;
            }
            if (key == sharedLayout)
                return;
            sharedLayout = key;
            online.SendPreview(layout);
        }

        // Someone else's board in progress. Tiles slide or drop in as they move, just like a finished turn.
        private void OnPreview(int seat, PlacedTile[] board)
        {
            if (!this || match.Over || seat != match.Current || seat == Local)
                return;
            var previous = ShownBoard.ToDictionary(pair => pair.Value.Id, pair => pair.Key);
            preview = (board ?? Array.Empty<PlacedTile>()).ToDictionary(tile => tile.Cell, tile => tile.ToTile());
            previewSeat = seat;
            var added = preview.Values.Select(tile => tile.Id).Where(id => !previous.ContainsKey(id)).ToHashSet();
            if (added.Count > 0)
                Sound(Media.Tile);
            Render(previous, added, seat);
        }

        private TileView AddTile(Match.Tile tile, Match.Cell? cell, RectTransform parent, Vector2 anchor, Vector2 position,
            float size = TileSize)
        {
            var view = Instantiate(TilePrefab, parent, false);
            var rect = (RectTransform)view.transform;
            rect.anchorMin = rect.anchorMax = anchor;
            // Positions are a tile's top left corner, but it turns and grows around its middle.
            rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = position + new Vector2(size / 2, -size / 2);
            rect.sizeDelta = new Vector2(size, size);
            // Tiles another player has placed but not yet submitted glow like a finished move.
            var pending = preview != null && cell.HasValue && !match.Board.Values.Any(placed => placed.Id == tile.Id);
            Color? glow = hinted.Contains(tile.Id) || hintBoardIds.Contains(tile.Id) ? HintGlow
                : pending ? SeatColor(previewSeat) : null;
            view.Bind(this, tile, cell, glow);
            tiles.Add(tile.Id, view);
            if (effects.TryGetValue(tile.Id, out var playing))
            {
                if (Time.unscaledTime < playing.start + TileView.Duration(playing.effect))
                    view.Play(playing.effect, playing.start);
                else
                    effects.Remove(tile.Id);
            }
            if (cell.HasValue && landing.Contains(tile.Id))
                Hide(view, true);
            return view;
        }

        private static void Hide(TileView view, bool hidden)
        {
            view.GetComponent<CanvasGroup>().alpha = hidden ? 0 : 1;
        }

        // A stand-in tile travels between a seat's spot in the header and a board cell, above everything else,
        // since the board clips whatever lies outside it. Arriving, it grows from small and the real tile shows
        // once it lands; leaving, it shrinks and fades as it reaches the seat.
        private IEnumerator Fly(Match.Tile tile, int seat, Match.Cell cell, bool arriving, float delay)
        {
            if (flyLayer == null)
            {
                flyLayer = Box(Root, "Flying tiles", Vector2.zero, Vector2.one);
                flyLayer.gameObject.AddComponent<CanvasGroup>().blocksRaycasts = false;
            }
            flyLayer.SetAsLastSibling();
            var ghost = Instantiate(TilePrefab, flyLayer, false);
            ghost.Bind(this, tile, null, SeatColor(seat));
            var rect = (RectTransform)ghost.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            rect.sizeDelta = new Vector2(TileSize, TileSize);
            // The tile prefab carries a CanvasGroup of its own (dragging dims it).
            var group = ghost.GetComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.alpha = 0;
            var seatRect = seatCounts[seat].rectTransform;
            var home = seatRect.TransformPoint(seatRect.rect.center);
            var full = boardContent.lossyScale.x / Mathf.Max(.0001f, flyLayer.lossyScale.x);
            for (var wait = 0f; wait < delay; wait += Time.unscaledDeltaTime)
                yield return null;
            const float duration = .5f;
            for (var time = 0f; time < duration; time += Time.unscaledDeltaTime)
            {
                if (!ghost || !boardContent)
                {
                    landing.Remove(tile.Id);
                    yield break;
                }
                // The board may rescale while tiles are in the air, so the cell is looked up every frame.
                var spot = boardContent.TransformPoint(CellPoint(cell) + new Vector2(TileSize / 2, -TileSize / 2));
                var t = time / duration;
                var eased = t * t * (3 - 2 * t);
                var along = arriving ? eased : 1 - eased;
                var position = Vector3.Lerp(home, spot, along);
                // A gentle arc reads better than a straight slide.
                position += flyLayer.TransformVector(Vector3.up * 60 * Mathf.Sin(Mathf.PI * eased));
                rect.position = position;
                rect.localScale = Vector3.one * full * Mathf.Lerp(.45f, 1, along);
                group.alpha = arriving ? Mathf.Clamp01(t * 4) : Mathf.Clamp01((1 - t) * 3);
                yield return null;
            }
            if (arriving && landing.Remove(tile.Id) && tiles.TryGetValue(tile.Id, out var landed))
                Hide(landed, false);
            if (ghost)
                Destroy(ghost.gameObject);
        }

        private static IEnumerator Animate(RectTransform tile, Vector2 from, Vector2 to)
        {
            const float duration = .32f;
            var middle = new Vector2(TileSize / 2, -TileSize / 2);
            from += middle;
            to += middle;
            tile.anchoredPosition = from;
            for (var time = 0f; time < duration && tile; time += Time.unscaledDeltaTime)
            {
                var t = time / duration;
                tile.anchoredPosition = Vector2.Lerp(from, to, t * t * (3 - 2 * t));
                yield return null;
            }
            if (tile)
                tile.anchoredPosition = to;
        }

        public void BeginTileDrag(Match.Tile tile, PointerEventData data)
        {
            if (!match.CanEdit || busy || ghost)
                return;
            HideTooltip();
            CloseVariants();
            activePointer = data.pointerId;
            activeTile = tile.Id;
            dragSource = tiles[tile.Id].GetComponent<CanvasGroup>();
            dragSource.alpha = .4f;
            ghost = Instantiate(TilePrefab, Root, false);
            ghost.Bind(this, tile, null, null);
            var rect = (RectTransform)ghost.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            // As big as the tiles on the board, which grow and shrink with it.
            var size = Mathf.Max(60, TileSize * boardContent.lossyScale.x / Mathf.Max(.0001f, Root.lossyScale.x));
            rect.sizeDelta = new Vector2(size, size);
            ghost.ScaleLetters(size / TileSize);
            ghost.GetComponent<CanvasGroup>().blocksRaycasts = false;
            UpdateTileDrag(tile, data);
            DragLift.Play(rect, Media.Sprite("SoftShadow"));
        }

        public void UpdateTileDrag(Match.Tile tile, PointerEventData data)
        {
            if (ghost && tile.Id == activeTile && data.pointerId == activePointer &&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(Root, data.position, data.pressEventCamera, out var point))
            {
                ((RectTransform)ghost.transform).anchoredPosition = point;
                // Light up only the empty cell the tile would land on.
                var show = BoardCellAt(data, out var cell) && !match.Board.ContainsKey(cell);
                dropMark.gameObject.SetActive(show);
                if (show)
                    dropMark.rectTransform.anchoredPosition = CellPoint(cell);
            }
        }

        private bool BoardCellAt(PointerEventData data, out Match.Cell cell)
        {
            cell = default;
            if (!RectTransformUtility.RectangleContainsScreenPoint(boardViewport, data.position, data.pressEventCamera) ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(boardContent, data.position, data.pressEventCamera, out var point))
                return false;
            cell = new Match.Cell(Mathf.FloorToInt(-point.y / CellSize), Mathf.FloorToInt(point.x / CellSize));
            return cell.Row >= 0 && cell.Row < Match.Rows && cell.Column >= 0 && cell.Column < Match.Columns;
        }

        public void FinishTileDrag(Match.Tile tile, Match.Cell? from, PointerEventData data)
        {
            if (!ghost || tile.Id != activeTile || data.pointerId != activePointer)
                return;
            Destroy(ghost.gameObject);
            ghost = null;
            dropMark.gameObject.SetActive(false);
            if (dragSource)
                dragSource.alpha = 1;
            var moved = false;
            if (BoardCellAt(data, out var target))
                moved = match.Move(tile.Id, from, target, 0);
            else if (RectTransformUtility.RectangleContainsScreenPoint(rackViewport, data.position, data.pressEventCamera) &&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(rackContent, data.position, data.pressEventCamera, out var rack))
            {
                var row = -rack.y > 88 ? 1 : 0;
                var column = Mathf.Clamp(Mathf.RoundToInt(rack.x / RackSize), 0, rackColumns);
                moved = match.Move(tile.Id, from, null, row * rackColumns + column);
            }
            if (moved)
            {
                ClearHint();
                Sound(Media.Move);
                PlayEffect(new[] { tile.Id }, TileEffect.Settle);
                Render();
            }
        }

        // Tapping a tile opens a small picker of its forms instead of changing it straight away.
        public void ChooseVariant(Match.Tile tile, Match.Cell? cell, RectTransform source)
        {
            CloseVariants();
            var variants = Kana.Variants(tile.Letter);
            if (!match.CanEdit || busy || ghost || variants.Length < 2)
                return;
            HideTooltip();
            Sound(Media.Tile);
            variantPicker = Box(Root, "Variant picker", Vector2.zero, Vector2.one);
            // Tapping anywhere outside the bar closes it.
            Image(variantPicker, raycast: true).color = new Color(0, 0, 0, .25f);
            variantPicker.gameObject.AddComponent<Button>().onClick.AddListener(CloseVariants);

            const float size = 66, gap = 8, pad = 12;
            var width = variants.Length * size + (variants.Length - 1) * gap + pad * 2;
            var center = new Vector2(.5f, .5f);
            var bar = Fixed(variantPicker, "Bar", center, new Vector2(.5f, 0), Vector2.zero, new Vector2(width, size + pad * 2));
            Skin(bar, "UiPill", 1.2f, raycast: true);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(variantPicker,
                RectTransformUtility.WorldToScreenPoint(null, source.TransformPoint(source.rect.center)), null, out var point);
            var half = variantPicker.rect.size / 2;
            point.x = Mathf.Clamp(point.x, -half.x + width / 2 + 10, half.x - width / 2 - 10);
            point.y = Mathf.Min(point.y + source.rect.height * .5f + 10, half.y - size - pad * 2 - 10);
            bar.anchoredPosition = point;
            for (var i = 0; i < variants.Length; i++)
            {
                var letter = variants[i];
                var option = Fixed(bar, letter.ToString(), new Vector2(0, .5f), new Vector2(0, .5f),
                    new Vector2(pad + i * (size + gap), 0), new Vector2(size, size));
                var face = Image(option, Media.Sprite("UiTile"), true);
                if (letter == tile.Letter)
                    face.color = HintGlow;
                var label = Label(Box(option, "Kana", new Vector2(.06f, .17f), new Vector2(.94f, .95f)),
                    letter.ToString(), 38, new Color(.157f, .102f, .063f));
                label.fontStyle = FontStyle.Bold;
                label.verticalOverflow = VerticalWrapMode.Overflow;
                if (ShowReadings)
                {
                    label.fontSize = Mathf.RoundToInt(label.fontSize * TileView.ReadingShrink);
                    label.rectTransform.anchorMin = new Vector2(.06f, TileView.ReadingFoot);
                    label.rectTransform.anchorMax = new Vector2(.94f, TileView.ReadingTop);
                    var reading = TileView.AddReading(label);
                    reading.text = Hangul.Of(letter);
                    reading.fontSize = 16;
                }
                var button = option.gameObject.AddComponent<Button>();
                button.targetGraphic = face;
                button.onClick.AddListener(() =>
                {
                    CloseVariants();
                    if (!match.SetLetter(tile.Id, cell, letter))
                        return;
                    ClearHint();
                    Sound(Media.Move);
                    PlayEffect(new[] { tile.Id }, TileEffect.Settle);
                    Render();
                });
                option.gameObject.AddComponent<ButtonFeel>();
            }
            PopIn.Play(bar.gameObject, bar, .7f);
        }

        private void CloseVariants()
        {
            if (variantPicker)
                Destroy(variantPicker.gameObject);
            variantPicker = null;
        }

        protected override void SettingsChanged() => Render();

        public void Inspect(Match.Tile tile, Match.Cell? cell)
        {
            if (!cell.HasValue || ghost)
                return;
            var meaning = match.MeaningAt(cell.Value);
            if (meaning != null)
                ShowTooltip(WordDictionary.Lines(meaning), 3.5f);
        }

        private void ShowTooltip(string text, float seconds, TextAnchor alignment = TextAnchor.MiddleCenter)
        {
            HideTooltip();
            var top = new Vector2(.5f, 1);
            // Just under the header, so the turn and the seat columns stay in sight while it shows.
            tooltip = Pin(Safe, "Word tooltip", top, top, new Vector2(-422, -280), new Vector2(422, -136));
            DropShadow(tooltip, 26, .6f);
            Frame(Box(tooltip, "Paper", Vector2.zero, Vector2.one), "WashiPanelV3", 4f);
            var label = PaperLabel(tooltip, "Meaning", text, new Vector2(.045f, .09f), new Vector2(.955f, .91f), 25, alignment);
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 15;
            label.resizeTextMaxSize = 25;
            PopIn.Play(tooltip.gameObject, tooltip, .94f);
            tooltipRoutine = StartCoroutine(DismissTooltip(seconds));
        }

        private IEnumerator DismissTooltip(float seconds)
        {
            yield return new WaitForSecondsRealtime(seconds);
            tooltipRoutine = null;
            HideTooltip();
        }

        private void HideTooltip()
        {
            if (tooltipRoutine != null)
                StopCoroutine(tooltipRoutine);
            tooltipRoutine = null;
            if (tooltip)
                Destroy(tooltip.gameObject);
            tooltip = null;
        }

        private void UndoMove()
        {
            if (busy || ghost || !match.Undo())
                return;
            HideTooltip();
            ClearHint();
            Sound(Media.Move);
            Render();
        }

        private void SortHand()
        {
            if (busy || ghost || !match.CanEdit)
                return;
            match.SortHand();
            Sound(Media.Tile);
            Render();
        }

        private void ResetTurn()
        {
            if (busy || ghost)
                return;
            HideTooltip();
            ClearHint();
            match.Reset();
            status.text = "이번 차례의 배치를 되돌렸습니다.";
            Render();
        }

        private void ClearHint()
        {
            hintWords = null;
            highlightedWords = null;
            hinted.Clear();
            hintBoardIds.Clear();
            hintCaption.text = "힌트";
        }

        private async void RequestHint()
        {
            if (busy || !match.CanEdit || ghost)
                return;
            if (hintWords != null)
            {
                ShowHint(hintWords);
                return;
            }
            if (match.Words().Any(run => !dictionary.Contains(run.Word)))
            {
                Refuse("사전에 없는 타일 배치를 먼저 정리해 주세요.");
                return;
            }
            busy = true;
            status.text = "힌트를 찾는 중…";
            Render();
            var board = match.Words();
            var hand = Mine.ToArray();
            try
            {
                hintWords = await Search(hand, board, Lesson ? 5 : 3, false);
                if (!this)
                    return;
                if (hintWords != null)
                {
                    MarkHint(board, hand, hintWords);
                    hintCaption.text = "단어 보기";
                }
                status.text = hintWords != null ? "빛나는 타일로 단어를 만들 수 있습니다." : "지금 찾을 수 있는 힌트가 없습니다.";
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception error)
            {
                if (!this)
                    return;
                Debug.LogException(error);
                status.text = "힌트를 계산하지 못했습니다.";
            }
            busy = false;
            Render();
        }

        private void MarkHint(IReadOnlyList<Match.WordRun> board, Match.Tile[] hand, string[] words)
        {
            var old = board.ToList();
            var changed = new List<string>();
            foreach (var word in words)
            {
                var index = old.FindIndex(run => run.Word == word);
                if (index < 0)
                    changed.Add(word);
                else
                    old.RemoveAt(index);
            }
            var available = hand.ToList();
            var boardLetters = old.SelectMany(run => run.Tiles).ToList();
            foreach (var letter in string.Concat(changed))
            {
                var boardIndex = boardLetters.FindIndex(tile => Kana.Base(tile.Letter) == Kana.Base(letter));
                if (boardIndex >= 0)
                {
                    hintBoardIds.Add(boardLetters[boardIndex].Id);
                    boardLetters.RemoveAt(boardIndex);
                    continue;
                }
                var handIndex = available.FindIndex(tile => Kana.Base(tile.Letter) == Kana.Base(letter));
                if (handIndex >= 0)
                {
                    hinted.Add(available[handIndex].Id);
                    available.RemoveAt(handIndex);
                }
            }
            highlightedWords = changed.ToArray();
        }

        private string DescribeWord(string word, string lead = "", bool inline = false) =>
            Describe(word, dictionary.Explain(word), lead, inline);

        private void ShowHint(string[] words)
        {
            if (words == null)
                return;
            var panel = Panel("Hint");
            PanelTitle(panel, "힌트");
            var suggestions = PaperLabel(panel, "Suggested words",
                string.Join("\n", (highlightedWords ?? words).Select(word => DescribeWord(word))),
                new Vector2(.13f, .19f), new Vector2(.87f, .72f), 27, TextAnchor.MiddleLeft);
            suggestions.resizeTextForBestFit = true;
            suggestions.resizeTextMinSize = 17;
            suggestions.resizeTextMaxSize = 27;
            CloseButton(panel);
        }

        private async Task<string[]> Search(IEnumerable<Match.Tile> hand, IReadOnlyList<Match.WordRun> board,
            int maxTiles, bool preferMore)
        {
            var letters = hand.Select(tile => tile.Letter).ToArray();
            var words = board.Select(run => run.Word).ToArray();
            var token = lifetime.Token;
#if UNITY_WEBGL && !UNITY_EDITOR
            // A browser has no background threads: let the screen draw once, then search on this one.
            await Awaitable.NextFrameAsync(token);
            return brain.CalculateBestMove(letters, words, maxTiles, preferMore, token);
#else
            return await Task.Run(() => brain.CalculateBestMove(letters, words, maxTiles, preferMore, token), token);
#endif
        }

        private void Collect(IEnumerable<string> words) =>
            WordBook.Add(words.Select(word => (word, dictionary.Explain(word))));

        private async void EndTurn(bool draw)
        {
            if (busy || !match.CanEdit || ghost)
                return;
            if (Guest)
            {
                SubmitToHost(draw);
                return;
            }
            var previousDeckCount = match.DeckCount;
            var held = Mine.Select(tile => tile.Id).ToHashSet();
            var error = match.EndTurn(draw);
            if (error != null)
            {
                Refuse(error);
                return;
            }
            HideTooltip();
            ClearHint();
            CloseVariants();
            Collect(match.Seats[Local].LastWords);
            CelebrateWords();
            PlayEffect(Mine.Select(tile => tile.Id).Where(id => !held.Contains(id)), TileEffect.Deal, .05f);
            TurnEnded();
            Render();
            if (match.Over)
            {
                Result();
                return;
            }
            if (match.DeckCount < previousDeckCount)
                Sound(Media.Tile);
            await RunOthers();
        }

        // Plays every bot seat in order. Stops at this device's turn, at a remote player's turn, or at the end.
        private async Task RunOthers()
        {
            if (othersRunning)
                return;
            othersRunning = true;
            busy = true;
            while (!match.Over && match.Current != Local && match.Turn.Kind == Match.SeatKind.Bot)
            {
                var seat = match.Turn;
                status.text = Tinted(match.Current) + " 차례";
                Render();
                string[] move;
                try
                {
                    move = await BotMove(seat);
                    if (!this)
                        return;
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                var mover = match.Current;
                var previous = match.Board.ToDictionary(pair => pair.Value.Id, pair => pair.Key);
                var newTiles = seat.Hand.Select(tile => tile.Id).ToHashSet();
                if (match.PlayWords(move))
                {
                    Sound(Media.Move);
                    botPlayed = true;
                    Collect(seat.LastWords);
                }
                TurnEnded();
                Render(previous, newTiles, mover);
                // A short beat between bots so each move can be seen landing.
                if (!match.Over && match.Current != Local && match.Turn.Kind == Match.SeatKind.Bot)
                {
                    await Awaitable.WaitForSecondsAsync(.7f);
                    if (!this)
                        return;
                }
            }
            othersRunning = false;
            busy = false;
            AnnounceTurn();
        }

        // Says whose turn it is now, and on this device's turn shows the words everyone made this round.
        private void AnnounceTurn()
        {
            Render();
            if (match.Over)
            {
                StartCoroutine(FinishAfterMoves());
                return;
            }
            if (match.Current != Local)
            {
                status.text = Tinted(match.Current) + " 차례";
                return;
            }
            status.text = online != null ? "내 차례"
                : Solo ? botPlayed ? "상대가 단어를 만들었습니다. 내 차례" : "상대가 차례를 넘겼습니다. 내 차례"
                : "내 차례";
            botPlayed = false;
            ShowTurnWords();
        }

        // Host: every finished turn goes out to the guests at once.
        private void TurnEnded()
        {
            if (Host)
                online.SendStates(match, Online.TurnSeconds);
        }

        // Host: a guest sent its turn. Refusals go back to that guest only.
        private async void OnSubmission(int seat, Online.Submission submission)
        {
            if (!this)
                return;
            if (match.Over || seat != match.Current || match.Turn.Kind != Match.SeatKind.Remote)
            {
                online.SendError(seat, "지금은 차례가 아닙니다.");
                return;
            }
            var previous = ShownBoard.ToDictionary(pair => pair.Value.Id, pair => pair.Key);
            var newTiles = match.Turn.Hand.Select(tile => tile.Id).Where(id => !previous.ContainsKey(id)).ToHashSet();
            var deck = match.DeckCount;
            preview = null;
            var error = match.SubmitLayout(submission.Board, submission.Draw);
            if (error != null)
            {
                online.SendError(seat, error);
                return;
            }
            var mover = match.Seats[seat];
            if (mover.LastWords.Count > 0)
            {
                Sound(Media.Move);
                Collect(mover.LastWords);
            }
            else if (match.DeckCount < deck)
                Sound(Media.Tile);
            TurnEnded();
            Render(previous, newTiles, seat);
            await RunOthers();
        }

        // Host: a guest left mid-game, so the AI takes over that seat.
        private async void OnSeatLeft(int seat)
        {
            if (!this || match.Over)
                return;
            match.Substitute(seat);
            if (previewSeat == seat)
                preview = null;
            ShowTooltip(match.Seats[seat].Name.Replace(" (AI)", "") + "님이 나가서 AI가 대신합니다.", 4f);
            TurnEnded();
            Render();
            if (match.Current == seat)
                await RunOthers();
        }

        // Guest: check locally first, then let the host decide. Its next state (or an error) ends the wait.
        private void SubmitToHost(bool draw)
        {
            if (!draw)
            {
                var error = match.CheckTurn();
                if (error != null)
                {
                    Refuse(error);
                    return;
                }
            }
            CloseVariants();
            busy = true;
            status.text = draw ? "타일을 뽑는 중…" : "단어를 확인하는 중…";
            Render();
            online.Submit(new Online.Submission { Draw = draw, Board = draw ? Array.Empty<PlacedTile>() : match.Layout() });
        }

        private void OnHostError(string message)
        {
            if (!this)
                return;
            busy = false;
            Refuse(message);
            Render();
        }

        // Guest: the host's state replaces this device's view, with the same animations as a local turn.
        private void ApplyState(MatchState state)
        {
            if (!this)
                return;
            var previous = ShownBoard.ToDictionary(pair => pair.Value.Id, pair => pair.Key);
            preview = null;
            var mine = Mine.Select(tile => tile.Id).ToHashSet();
            var mover = match.Current;
            var wasWaiting = waitingForHost;
            CloseVariants();
            HideTooltipIfStale();
            match = Match.Restore(dictionary, state);
            guestDeadline = Time.realtimeSinceStartup + state.TimeLeft;
            waitingForHost = false;
            busy = false;
            var newTiles = match.Board.Values.Select(tile => tile.Id).Where(id => !previous.ContainsKey(id)).ToHashSet();
            if (!wasWaiting && mover != match.Current)
            {
                if (mover == Local)
                    ClearHint();
                var words = match.Seats[mover].LastWords;
                if (words.Count > 0)
                {
                    Sound(Media.Move);
                    Collect(words);
                }
                else if (newTiles.Count == 0)
                    Sound(Media.Tile);
            }
            newTiles.ExceptWith(mine);
            if (!wasWaiting && mover == Local && mover != match.Current)
                CelebrateWords();
            PlayEffect(Mine.Select(tile => tile.Id).Where(id => !mine.Contains(id)), TileEffect.Deal, .05f);
            Render(wasWaiting ? null : previous, wasWaiting ? null : newTiles, wasWaiting ? -1 : mover);
            AnnounceTurn();
        }

        private void HideTooltipIfStale()
        {
            if (match.Current == Local)
                HideTooltip();
        }

        private void UpdateTimer()
        {
            if (match.Over || waitingForHost)
            {
                timer.text = "";
                return;
            }
            var now = Time.realtimeSinceStartup;
            float left;
            if (Host)
            {
                var stamp = (match.Turns, match.Current);
                if (stamp != turnStamp)
                {
                    turnStamp = stamp;
                    turnStarted = now;
                }
                left = Online.TurnSeconds - (now - turnStarted);
                // Time is up: the turn becomes a draw. A drag in progress gets to finish first.
                if (left <= 0 && !othersRunning)
                {
                    if (match.Current == Local && !busy && !ghost)
                        EndTurn(true);
                    else if (match.Turn.Kind == Match.SeatKind.Remote)
                        OnSubmission(match.Current, new Online.Submission { Draw = true });
                }
            }
            else
                left = guestDeadline - now;
            var seconds = Mathf.Max(0, Mathf.CeilToInt(left));
            timer.text = match.Turn.Kind == Match.SeatKind.Bot ? "" : seconds + "초";
            timer.color = seconds <= 10 ? new Color(1f, .55f, .45f) : Gold;
            // The last ten seconds beat once each.
            var beat = seconds <= 10 && left > 0 ? 1 + .16f * Mathf.Pow(left - Mathf.Floor(left), 4) : 1;
            timer.transform.localScale = new Vector3(beat, beat, 1);
        }

        private void OnConnectionClosed(string message)
        {
            if (!this || match.Over)
                return;
            online = null;
            MenuScreen.NoticeOnReturn(message);
            SceneManager.LoadScene("MainMenu");
        }

        protected override string BackHint => online != null ? "한 번 더 누르면 방에서 나갑니다" : "한 번 더 누르면 " + (Lesson ? "첫걸음으로" : "메뉴로") + " 나갑니다";

        protected override void OnBack() => LeaveToMenu();

        private void LeaveToMenu()
        {
            if (online != null)
            {
                var leaving = online;
                Unsubscribe();
                online = null;
                leaving.Close(null);
            }
            SceneManager.LoadScene(MenuScene);
        }

        private void Unsubscribe()
        {
            if (online == null)
                return;
            online.SubmissionReceived -= OnSubmission;
            online.SeatLeft -= OnSeatLeft;
            online.StateReceived -= ApplyState;
            online.ErrorReceived -= OnHostError;
            online.Closed -= OnConnectionClosed;
            online.PreviewReceived -= OnPreview;
        }

        // 쉬움: the bot skips some turns and draws instead. 어려움: it plays as many tiles as it can.
        private async Task<string[]> BotMove(Match.Seat seat)
        {
            var (maxTiles, preferMore, skip) = Difficulty switch
            {
                0 => (3, false, .4f),
                2 => (5, true, 0f),
                _ => (3, false, 0f)
            };
            if (Lesson)
                (maxTiles, preferMore, skip) = (3, false, .55f);
            if (UnityEngine.Random.value < skip)
                return null;
            try
            {
                return await Search(seat.Hand, match.Words(), maxTiles, preferMore);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                return null;
            }
        }

        // Show what every seat made this round, with meanings, so every word is a small lesson.
        private void ShowTurnWords()
        {
            var lines = match.Seats.SelectMany((seat, i) => seat.LastWords.Select(word => OnPaper(i) + "  " + DescribeWord(word, Who(i) + "  "))).ToList();
            if (lines.Count > 0)
                ShowTooltip(string.Join("\n", lines), 5f, TextAnchor.MiddleLeft);
        }

        private IEnumerator FinishAfterMoves()
        {
            yield return new WaitForSecondsRealtime(.35f);
            Result();
        }

        private void Result()
        {
            var (title, key) = match.Winner == Local ? ("승리!", "wins")
                : match.Winner < 0 ? ("무승부", "draws")
                : (Solo ? "패배" : Who(match.Winner) + " 승리", "losses");
            if (!recorded)
            {
                recorded = true;
#if UNITY_WEBGL && !UNITY_EDITOR
                WebHost.Count(Lesson ? "practice-end" : "match-end");
#endif
                // Practice games stay out of the overall record.
                if (Lesson && match.Winner == Local)
                    LearnProgress.Win();
                else if (!Lesson)
                    PlayerPrefs.SetInt(key, PlayerPrefs.GetInt(key) + 1);
                PlayerPrefs.Save();
            }

            var panel = Panel("Result");
            PanelTitle(panel, title).fontSize = 54;
            if (match.Winner == Local)
            {
                // Petals fall behind the paper after a win.
                var petals = Box(panel.parent, "Petals", Vector2.zero, Vector2.one);
                petals.SetAsFirstSibling();
                Petals.Create(petals, Media.Sprite("Petal"), 34);
            }
            StampDown.Play(Seal(panel, match.Winner == Local ? '勝' : match.Winner < 0 ? '分' : '敗',
                new Vector2(.83f, .845f), Vector2.zero, 148, 9), panel, () => Sound(Media.Tile));

            // One line per seat under the two things that decide a match.
            var y = .7f;
            void Line(string name, string left, string made, int size, Color color, bool bold)
            {
                foreach (var (text, from, to, alignment) in new[]
                {
                    (name, .16f, .5f, TextAnchor.MiddleLeft), (left, .5f, .66f, TextAnchor.MiddleCenter), (made, .68f, .84f, TextAnchor.MiddleCenter)
                })
                {
                    var cell = PaperLabel(panel, "Cell", text, new Vector2(from, y - .03f), new Vector2(to, y + .03f), size, alignment);
                    cell.color = color;
                    cell.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
                }
            }
            Line("", "남은 타일", "만든 단어", 20, PaperFaint, false);
            for (var i = 0; i < match.Seats.Count; i++)
            {
                y -= match.Seats.Count > 2 ? .063f : .08f;
                var seat = match.Seats[i];
                Line(Who(i).Replace("<", "＜"), seat.Hand.Count + "개", seat.WordCount + "개", 27, i == match.Winner ? Vermilion : PaperText, i == match.Winner);
            }
            var rule = Box(panel, "Rule", new Vector2(.16f, y - .043f), new Vector2(.84f, y - .043f));
            rule.sizeDelta = new Vector2(0, 1.5f);
            Image(rule).color = new Color(PaperText.r, PaperText.g, PaperText.b, .22f);
            y -= .09f;
            var longest = PaperLabel(panel, "Longest", "내 가장 긴 단어   " + (Longest.Length > 0 ? DescribeWord(Longest, inline: true) : "없음"),
                new Vector2(.16f, y - .035f), new Vector2(.84f, y + .035f), 24, TextAnchor.MiddleLeft);
            longest.resizeTextForBestFit = true;
            longest.resizeTextMinSize = 16;
            longest.resizeTextMaxSize = 24;
            PaperLabel(panel, "Record", Lesson ? $"작은 대국, {match.Turns}차례 진행      지금까지 {LearnProgress.Wins}번 승리" : $"{(online != null ? "온라인 대전" : "난이도 " + DifficultyNames[Difficulty])}, {match.Turns}차례 진행      " +
                $"통산 {PlayerPrefs.GetInt("wins")}승 {PlayerPrefs.GetInt("losses")}패 {PlayerPrefs.GetInt("draws")}무",
                new Vector2(.16f, y - .095f), new Vector2(.84f, y - .04f), 21, TextAnchor.MiddleLeft).color = PaperFaint;
            // Online rooms close after one game; a new one starts from the menu.
            Control(Box(panel, "Restart", new Vector2(.12f, .08f), new Vector2(.38f, .195f)), online != null ? "새 방 찾기" : "다시 하기",
                online != null ? LeaveToMenu : () => SceneManager.LoadScene("Game"), primary: true);
            Control(Box(panel, "Word book", new Vector2(.40f, .08f), new Vector2(.60f, .195f)), "단어장",
                WordBookPanel);
            Control(Box(panel, "Main menu", new Vector2(.62f, .08f), new Vector2(.88f, .195f)), Lesson ? "첫걸음" : "메인 메뉴", LeaveToMenu);
        }

        private string Longest => match.Seats[Local].LongestWord;

        private void OnDestroy()
        {
            Unsubscribe();
            lifetime.Cancel();
            lifetime.Dispose();
        }
    }
}

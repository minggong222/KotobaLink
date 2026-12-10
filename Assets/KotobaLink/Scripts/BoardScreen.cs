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
    public sealed class BoardScreen : KotobaScreen
    {
        private const float CellSize = 64;
        private const float RackSize = 62;
        private const float RackTile = 56;
        private const int RackColumns = 14;
        private const float TileSize = 59;
        private static readonly Vector2 TopLeft = new(0, 1);
        private static readonly Color HintGlow = new(1, .84f, .28f);
        private static readonly Color BotGlow = new(.55f, .86f, 1f);
        private readonly Dictionary<int, TileView> tiles = new();
        private readonly HashSet<int> hinted = new();
        private readonly HashSet<int> hintBoardIds = new();
        private readonly HashSet<int> botFresh = new();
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
        private Text playerCount;
        private Text botCount;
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

        protected override void Awake()
        {
            base.Awake();
            dictionary = new WordDictionary(Media.Dictionary.text);
            brain = new BotBrain(dictionary);
            match = new Match(dictionary, UnityEngine.Random.Range(0, int.MaxValue));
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
            Render();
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
            var used = match.Board.Count == 0 ? 0 : match.Board.Keys.Max(cell => cell.Column) + 1;
            var needed = Mathf.Min(Match.Columns, used + 2);
            scale = Mathf.Min(scale, boardViewport.rect.width / (needed * CellSize));
            if (!ghost && match.Hand.Count > 0 && RackColumnsFor(match.Hand.Count) != rackColumns)
                Render();
            if (scale > 0 && !Mathf.Approximately(boardContent.localScale.x, scale))
                boardContent.localScale = new Vector3(scale, scale, 1);
        }

        private void CreateHeader()
        {
            Control(Pin(Safe, "Main menu", Vector2.up, Vector2.up, new Vector2(136, -110), new Vector2(240, -50)), "‹ 메뉴",
                () => SceneManager.LoadScene("MainMenu"), fontSize: 19);
            Control(Pin(Safe, "Settings", Vector2.up, Vector2.up, new Vector2(250, -110), new Vector2(354, -50)), "설정",
                Settings, fontSize: 19);
            var title = DisplayLabel(Pin(Safe, "Game title", Vector2.up, Vector2.up, new Vector2(368, -114), new Vector2(590, -50)),
                "Kotoba Link", 37, Ivory, TextAnchor.MiddleLeft);
            title.resizeTextForBestFit = true;
            title.resizeTextMinSize = 24;
            title.resizeTextMaxSize = 37;

            var counts = Pin(Safe, "Tile counts", Vector2.one, Vector2.one, new Vector2(-581, -128), new Vector2(-152, -42));
            Skin(counts, "UiPill", 2.4f);
            playerCount = Stat(counts, "내 타일", .035f, .333f, true);
            botCount = Stat(counts, "상대 타일", .338f, .663f, true);
            deckCount = Stat(counts, "남은 타일", .668f, .966f, false);

            // Stretches between the title and the counts, so wide phones get a wider status line.
            var statusArea = Pin(Safe, "Status area", Vector2.up, Vector2.one, new Vector2(594, -128), new Vector2(-608, -42));
            Skin(statusArea, "UiPill", 2.4f);
            var mark = Fixed(statusArea, "Turn accent", new Vector2(.5f, .2f), new Vector2(.5f, .5f),
                Vector2.zero, new Vector2(34, 2));
            Image(mark).color = Gold;
            status = Label(Box(statusArea, "Turn status", new Vector2(.06f, .26f), new Vector2(.94f, .94f)), "내 차례", 25, Ivory);
            status.resizeTextForBestFit = true;
            status.resizeTextMinSize = 17;
            status.resizeTextMaxSize = 25;
        }

        private Text Stat(RectTransform parent, string caption, float left, float right, bool separator)
        {
            var card = Box(parent, caption, new Vector2(left, .16f), new Vector2(right, .87f));
            if (separator)
            {
                var line = Box(card, "Divider", new Vector2(1, .13f), new Vector2(1, .87f));
                line.sizeDelta = new Vector2(1, 0);
                Image(line).color = new Color(.86f, .67f, .44f, .32f);
            }
            // Overflow so a line taller than its small box never disappears (the serif font's line is tall).
            Label(Box(card, "Label", new Vector2(0, .56f), Vector2.one), caption, 16, Ivory)
                .verticalOverflow = VerticalWrapMode.Overflow;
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
            dropMark = Image(Fixed(boardContent, "Drop mark", TopLeft, TopLeft, Vector2.zero,
                new Vector2(CellSize - 4, CellSize - 4)));
            dropMark.color = new Color(1, .89f, .59f, .2f);
            var outline = dropMark.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(1, .89f, .59f, .75f);
            outline.effectDistance = new Vector2(2, -2);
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

        private static Vector2 CellPoint(Match.Cell cell) => new(cell.Column * CellSize + 1, -cell.Row * CellSize - 1);

        private void Render(Dictionary<int, Match.Cell> beforeBot = null, HashSet<int> newTiles = null)
        {
            var rackScrollPosition = rackScroll.horizontalNormalizedPosition;
            foreach (var tile in tiles.Values)
            {
                tile.gameObject.SetActive(false);
                Destroy(tile.gameObject);
            }
            tiles.Clear();
            // Fill the first row, then the second; past two full rows both grow and the rack scrolls sideways.
            rackColumns = RackColumnsFor(match.Hand.Count);
            rackContent.sizeDelta = new Vector2(RackSize * rackColumns, 152);
            for (var i = 0; i < match.Hand.Count; i++)
                AddTile(match.Hand[i], null, rackContent, TopLeft, RackPoint(i, rackColumns), RackTile);
            foreach (var pair in match.Board)
            {
                var view = AddTile(pair.Value, pair.Key, boardContent, TopLeft, CellPoint(pair.Key));
                if (beforeBot != null && beforeBot.TryGetValue(pair.Value.Id, out var old) && !old.Equals(pair.Key))
                    StartCoroutine(Animate((RectTransform)view.transform, CellPoint(old), CellPoint(pair.Key)));
                else if (newTiles != null && newTiles.Contains(pair.Value.Id))
                    StartCoroutine(Animate((RectTransform)view.transform, CellPoint(pair.Key) + Vector2.up * 70, CellPoint(pair.Key)));
            }
            rackScroll.horizontalNormalizedPosition = rackScrollPosition;
            playerCount.text = match.Hand.Count.ToString();
            botCount.text = match.BotHand.Count.ToString();
            deckCount.text = match.DeckCount.ToString();
            foreach (var button in controls)
                button.interactable = match.CanEdit && !busy;
            undo.interactable = match.CanUndo && !busy;
        }

        private TileView AddTile(Match.Tile tile, Match.Cell? cell, RectTransform parent, Vector2 anchor, Vector2 position,
            float size = TileSize)
        {
            var view = Instantiate(TilePrefab, parent, false);
            var rect = (RectTransform)view.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = anchor;
            rect.anchoredPosition = position;
            rect.sizeDelta = new Vector2(size, size);
            Color? glow = hinted.Contains(tile.Id) || hintBoardIds.Contains(tile.Id) ? HintGlow
                : botFresh.Contains(tile.Id) ? BotGlow : null;
            view.Bind(this, tile, cell, glow);
            tiles.Add(tile.Id, view);
            return view;
        }

        private static IEnumerator Animate(RectTransform tile, Vector2 from, Vector2 to)
        {
            const float duration = .32f;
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
            rect.sizeDelta = new Vector2(67, 67);
            ghost.GetComponent<CanvasGroup>().blocksRaycasts = false;
            UpdateTileDrag(tile, data);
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
                    dropMark.rectTransform.anchoredPosition = CellPoint(cell) + new Vector2(1, -1);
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
                var button = option.gameObject.AddComponent<Button>();
                button.targetGraphic = face;
                button.onClick.AddListener(() =>
                {
                    CloseVariants();
                    if (!match.SetLetter(tile.Id, cell, letter))
                        return;
                    ClearHint();
                    Sound(Media.Move);
                    Render();
                });
                option.gameObject.AddComponent<ButtonFeel>();
            }
        }

        private void CloseVariants()
        {
            if (variantPicker)
                Destroy(variantPicker.gameObject);
            variantPicker = null;
        }

        public void Inspect(Match.Cell? cell)
        {
            if (!cell.HasValue || ghost)
                return;
            var meaning = match.MeaningAt(cell.Value);
            if (meaning != null)
                ShowTooltip(meaning, 3.5f);
        }

        private void ShowTooltip(string text, float seconds)
        {
            HideTooltip();
            var top = new Vector2(.5f, 1);
            tooltip = Pin(Safe, "Word tooltip", top, top, new Vector2(-422, -183), new Vector2(422, -39));
            Frame(tooltip, "WashiPanelV3", 4f);
            var label = PaperLabel(tooltip, "Meaning", text, new Vector2(.045f, .09f), new Vector2(.955f, .91f), 25);
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 15;
            label.resizeTextMaxSize = 25;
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
            botFresh.Clear();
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
                status.text = "사전에 없는 타일 배치를 먼저 정리해 주세요.";
                return;
            }
            busy = true;
            status.text = "힌트를 찾는 중…";
            Render();
            var board = match.Words();
            var hand = match.Hand.ToArray();
            try
            {
                hintWords = await Search(hand, board, 3, false);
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

        private string Describe(string word)
        {
            var meaning = dictionary.Explain(word);
            return meaning == word ? word : word + "  ·  " + meaning;
        }

        private void ShowHint(string[] words)
        {
            if (words == null)
                return;
            var panel = Panel("Hint");
            PaperLabel(panel, "Title", "힌트", new Vector2(.18f, .72f), new Vector2(.82f, .9f), 48);
            var suggestions = PaperLabel(panel, "Suggested words",
                string.Join("\n", (highlightedWords ?? words).Select(Describe)),
                new Vector2(.13f, .19f), new Vector2(.87f, .72f), 27);
            suggestions.resizeTextForBestFit = true;
            suggestions.resizeTextMinSize = 17;
            suggestions.resizeTextMaxSize = 27;
            CloseButton(panel);
        }

        private Task<string[]> Search(IEnumerable<Match.Tile> hand, IReadOnlyList<Match.WordRun> board,
            int maxTiles, bool preferMore)
        {
            var letters = hand.Select(tile => tile.Letter).ToArray();
            var words = board.Select(run => run.Word).ToArray();
            var token = lifetime.Token;
            return Task.Run(() => brain.CalculateBestMove(letters, words, maxTiles, preferMore, token), token);
        }

        private void Collect(IEnumerable<string> words) =>
            WordBook.Add(words.Select(word => (word, dictionary.Explain(word))));

        private async void EndTurn(bool draw)
        {
            if (busy || !match.CanEdit || ghost)
                return;
            var previousDeckCount = match.DeckCount;
            var error = match.EndPlayerTurn(draw);
            if (error != null)
            {
                status.text = error;
                return;
            }
            HideTooltip();
            ClearHint();
            Collect(match.LastPlayerWords);
            Render();
            if (match.Result != null)
            {
                Result();
                return;
            }
            if (match.DeckCount < previousDeckCount)
                Sound(Media.Tile);
            status.text = "상대 차례";
            var previous = match.Board.ToDictionary(pair => pair.Value.Id, pair => pair.Key);
            var newTiles = match.BotHand.Select(tile => tile.Id).ToHashSet();
            string[] move = null;
            // 쉬움: the bot skips some turns and draws instead. 어려움: it plays as many tiles as it can.
            var (maxTiles, preferMore, skip) = Difficulty switch
            {
                0 => (3, false, .4f),
                2 => (5, true, 0f),
                _ => (3, false, 0f)
            };
            try
            {
                if (UnityEngine.Random.value >= skip)
                    move = await Search(match.BotHand, match.Words(), maxTiles, preferMore);
                if (!this)
                    return;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception exception)
            {
                if (!this)
                    return;
                Debug.LogException(exception);
            }
            var played = match.EndBotTurn(move);
            status.text = played ? "상대가 단어를 만들었습니다. 내 차례" : "상대가 차례를 넘겼습니다. 내 차례";
            if (played)
            {
                Sound(Media.Move);
                var pending = match.LastBotWords.ToList();
                foreach (var run in match.Words())
                    if (pending.Remove(run.Word))
                        botFresh.UnionWith(run.Tiles.Select(tile => tile.Id));
                Collect(match.LastBotWords);
            }
            ShowTurnWords();
            Render(previous, newTiles);
            if (match.Result != null)
                StartCoroutine(FinishAfterMoves());
        }

        // Show what both sides made this turn, with meanings, so every word is a small lesson.
        private void ShowTurnWords()
        {
            var lines = match.LastPlayerWords.Select(word => "나  " + Describe(word))
                .Concat(match.LastBotWords.Select(word => "상대  " + Describe(word)))
                .ToList();
            if (lines.Count > 0)
                ShowTooltip(string.Join("\n", lines), 5f);
        }

        private IEnumerator FinishAfterMoves()
        {
            yield return new WaitForSecondsRealtime(.35f);
            Result();
        }

        private void Result()
        {
            var (title, key) = match.Result switch
            {
                "Player Win" => ("승리!", "wins"),
                "AI Win" => ("패배", "losses"),
                _ => ("무승부", "draws")
            };
            if (!recorded)
            {
                recorded = true;
                PlayerPrefs.SetInt(key, PlayerPrefs.GetInt(key) + 1);
                PlayerPrefs.Save();
            }

            var panel = Panel("Result");
            PaperLabel(panel, "Result title", title, new Vector2(.18f, .77f), new Vector2(.82f, .94f), 60);
            var stats = PaperLabel(panel, "Stats", string.Join("\n",
                    $"난이도 {DifficultyNames[Difficulty]}  ·  진행한 차례 {match.Turns}",
                    $"남은 타일  나 {match.Hand.Count}  /  상대 {match.BotHand.Count}",
                    $"만든 단어  나 {match.PlayerWordCount}개  /  상대 {match.BotWordCount}개",
                    $"가장 긴 단어  {(match.LongestWord.Length > 0 ? Describe(match.LongestWord) : "-")}",
                    $"통산 전적  {PlayerPrefs.GetInt("wins")}승 {PlayerPrefs.GetInt("losses")}패 {PlayerPrefs.GetInt("draws")}무"),
                new Vector2(.12f, .37f), new Vector2(.88f, .74f), 26);
            stats.resizeTextForBestFit = true;
            stats.resizeTextMinSize = 16;
            stats.resizeTextMaxSize = 26;
            stats.lineSpacing = 1.2f;
            Control(Box(panel, "Restart", new Vector2(.12f, .2f), new Vector2(.38f, .32f)), "다시 하기",
                () => SceneManager.LoadScene("Game"), primary: true);
            Control(Box(panel, "Word book", new Vector2(.40f, .2f), new Vector2(.60f, .32f)), "단어장",
                WordBookPanel);
            Control(Box(panel, "Main menu", new Vector2(.62f, .2f), new Vector2(.88f, .32f)), "메인 메뉴",
                () => SceneManager.LoadScene("MainMenu"));
        }

        private void OnDestroy()
        {
            lifetime.Cancel();
            lifetime.Dispose();
        }
    }
}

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
        private const float RackSize = 66;
        private static readonly Color Cream = new(1, .94f, .79f);
        private static readonly Vector2 TopLeft = new(0, 1);
        private static readonly Vector2 Left = new(0, .5f);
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
        private ScrollRect boardScroll;
        private ScrollRect rackScroll;
        private Text status;
        private Text counters;
        private Button hintDetails;
        private string[] hintWords;
        private string[] highlightedWords;
        private bool busy;
        private int activePointer;
        private int activeTile;
        private TileView ghost;
        private CanvasGroup dragSource;
        private Coroutine tooltipRoutine;
        private RectTransform tooltip;
        public TileView TilePrefab;

        protected override void Awake()
        {
            base.Awake();
            dictionary = new WordDictionary(Media.Dictionary.text);
            brain = new BotBrain(dictionary);
            match = new Match(dictionary, UnityEngine.Random.Range(0, int.MaxValue));
            Background("BG_PNG");
            ArtButton(Box(Safe, "Main menu", new Vector2(.885f, .84f), new Vector2(.976f, .97f)), "BackBtn",
                () => SceneManager.LoadScene("MainMenu"));
            counters = Label(Box(Safe, "Counts", new Vector2(.18f, .89f), new Vector2(.82f, .96f)), "", 26, Cream);
            status = Label(Box(Safe, "Turn status", new Vector2(.18f, .78f), new Vector2(.82f, .88f)), "내 차례", 29, Cream);
            CreateBoard();
            CreateRack();
            Register("Draw tile", "TileBtn", new Vector2(.025f, .055f), new Vector2(.135f, .26f), () => EndTurn(true));
            Register("Hint", "HintBtn", new Vector2(.032f, .282f), new Vector2(.165f, .365f), RequestHint);
            Register("Reset", "ResetBtn", new Vector2(.847f, .07f), new Vector2(.911f, .21f), ResetTurn);
            Register("Check", "CheckBtn", new Vector2(.92f, .07f), new Vector2(.982f, .21f), () => EndTurn(false));
            hintDetails = Register("Hint details", "HintBtn", new Vector2(.83f, .33f), new Vector2(.978f, .42f),
                () => ShowHint(hintWords));
            hintDetails.gameObject.SetActive(false);
            Render();
        }

        private Button Register(string name, string art, Vector2 min, Vector2 max, Action action)
        {
            var button = ArtButton(Box(Safe, name, min, max), art, action);
            controls.Add(button);
            return button;
        }

        private void CreateBoard()
        {
            var area = Box(Safe, "Board", new Vector2(.17f, .284f), new Vector2(.83f, .766f));
            Image(area).color = new Color(.05f, .1f, .12f, .69f);
            boardViewport = Box(area, "Cells viewport", new Vector2(0, .065f), Vector2.one);
            boardViewport.gameObject.AddComponent<RectMask2D>();
            boardContent = Fixed(boardViewport, "Tiles and cells", TopLeft, TopLeft, Vector2.zero,
                new Vector2(Match.Columns * CellSize, Match.Rows * CellSize));
            for (var row = 0; row < Match.Rows; row++)
                for (var column = 0; column < Match.Columns; column++)
                {
                    var cell = Fixed(boardContent, "Empty slot", TopLeft, TopLeft, CellPoint(new Match.Cell(row, column)),
                        new Vector2(CellSize - 2, CellSize - 2));
                    Image(cell, raycast: true).color = new Color(.65f, .8f, .83f, (row + column) % 2 == 0 ? .11f : .055f);
                }
            boardScroll = Scroll(area, boardViewport, boardContent);
            var track = Box(area, "Board scrollbar", Vector2.zero, new Vector2(1, .06f));
            Image(track, raycast: true).color = new Color(.06f, .09f, .10f, .9f);
            var handleArea = Box(track, "Handle area", Vector2.zero, Vector2.one);
            var handle = Image(Box(handleArea, "Handle", Vector2.zero, Vector2.one), raycast: true);
            handle.color = new Color(.68f, .51f, .30f);
            var scrollbar = track.gameObject.AddComponent<Scrollbar>();
            scrollbar.targetGraphic = handle;
            scrollbar.handleRect = handle.rectTransform;
            boardScroll.horizontalScrollbar = scrollbar;
        }

        private void CreateRack()
        {
            var rack = Box(Safe, "Hand rack", new Vector2(.163f, .05f), new Vector2(.833f, .238f));
            Image(rack, Media.Sprite("TileBoard"), true);
            rackViewport = Box(rack, "Rack viewport", new Vector2(.035f, .18f), new Vector2(.965f, .9f));
            rackViewport.gameObject.AddComponent<RectMask2D>();
            rackContent = Fixed(rackViewport, "Rack tiles", Left, Left, Vector2.zero, new Vector2(RackSize * Match.StartingHand, 64));
            rackScroll = Scroll(rack, rackViewport, rackContent);
        }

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
            var boardScrollPosition = boardScroll.horizontalNormalizedPosition;
            var rackScrollPosition = rackScroll.horizontalNormalizedPosition;
            foreach (var tile in tiles.Values)
            {
                tile.gameObject.SetActive(false);
                Destroy(tile.gameObject);
            }
            tiles.Clear();
            rackContent.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,
                Mathf.Max(rackViewport.rect.width, RackSize * match.Hand.Count));
            for (var i = 0; i < match.Hand.Count; i++)
                AddTile(match.Hand[i], null, rackContent, Left, new Vector2(i * RackSize + 2, 0));
            foreach (var pair in match.Board)
            {
                var view = AddTile(pair.Value, pair.Key, boardContent, TopLeft, CellPoint(pair.Key));
                if (beforeBot != null && beforeBot.TryGetValue(pair.Value.Id, out var old) && !old.Equals(pair.Key))
                    StartCoroutine(Animate((RectTransform)view.transform, CellPoint(old), CellPoint(pair.Key)));
                else if (newTiles != null && newTiles.Contains(pair.Value.Id))
                    StartCoroutine(Animate((RectTransform)view.transform, CellPoint(pair.Key) + Vector2.up * 70, CellPoint(pair.Key)));
            }
            boardScroll.horizontalNormalizedPosition = boardScrollPosition;
            rackScroll.horizontalNormalizedPosition = rackScrollPosition;
            counters.text = $"내 타일 {match.Hand.Count}     ·     상대 {match.BotHand.Count}     ·     남은 타일 {match.DeckCount}";
            foreach (var button in controls)
                button.interactable = match.CanEdit && !busy;
        }

        private TileView AddTile(Match.Tile tile, Match.Cell? cell, RectTransform parent, Vector2 anchor, Vector2 position)
        {
            var view = Instantiate(TilePrefab, parent, false);
            var rect = (RectTransform)view.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = anchor;
            rect.anchoredPosition = position;
            rect.sizeDelta = new Vector2(61, 61);
            view.Bind(this, tile, cell, hinted.Contains(tile.Id) || hintBoardIds.Contains(tile.Id));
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
            activePointer = data.pointerId;
            activeTile = tile.Id;
            dragSource = tiles[tile.Id].GetComponent<CanvasGroup>();
            dragSource.alpha = .4f;
            ghost = Instantiate(TilePrefab, Root, false);
            ghost.Bind(this, tile, null, false);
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
                ((RectTransform)ghost.transform).anchoredPosition = point;
        }

        public void FinishTileDrag(Match.Tile tile, Match.Cell? from, PointerEventData data)
        {
            if (!ghost || tile.Id != activeTile || data.pointerId != activePointer)
                return;
            Destroy(ghost.gameObject);
            ghost = null;
            if (dragSource)
                dragSource.alpha = 1;
            var moved = false;
            if (RectTransformUtility.RectangleContainsScreenPoint(boardViewport, data.position, data.pressEventCamera) &&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(boardContent, data.position, data.pressEventCamera, out var board))
                moved = match.Move(tile.Id, from, new Match.Cell(Mathf.FloorToInt(-board.y / CellSize), Mathf.FloorToInt(board.x / CellSize)), 0);
            else if (RectTransformUtility.RectangleContainsScreenPoint(rackViewport, data.position, data.pressEventCamera) &&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(rackContent, data.position, data.pressEventCamera, out var rack))
                moved = match.Move(tile.Id, from, null, Mathf.RoundToInt(rack.x / RackSize));
            if (moved)
            {
                ClearHint();
                Sound(Media.Move);
                Render();
            }
        }

        public void Cycle(Match.Tile tile, Match.Cell? cell)
        {
            if (!match.CanEdit || busy || ghost)
                return;
            ClearHint();
            match.Cycle(tile.Id, cell);
            Sound(Media.Tile);
            Render();
        }

        public void Inspect(Match.Cell? cell)
        {
            if (!cell.HasValue || ghost)
                return;
            var meaning = match.MeaningAt(cell.Value);
            if (meaning == null)
                return;
            HideTooltip();
            tooltip = Box(Safe, "Word tooltip", new Vector2(.25f, .785f), new Vector2(.75f, .92f));
            Image(tooltip).color = new Color(.96f, .89f, .75f);
            PaperLabel(tooltip, "Meaning", meaning, new Vector2(.04f, .08f), new Vector2(.96f, .92f), 25);
            tooltipRoutine = StartCoroutine(DismissTooltip());
        }

        private IEnumerator DismissTooltip()
        {
            yield return new WaitForSecondsRealtime(3.5f);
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
            hintDetails.gameObject.SetActive(false);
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
                hintWords = await Search(hand, board);
                if (!this)
                    return;
                if (hintWords != null)
                {
                    MarkHint(board, hand, hintWords);
                    hintDetails.gameObject.SetActive(true);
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

        private void ShowHint(string[] words)
        {
            if (words == null)
                return;
            var panel = Panel("Hint");
            PaperLabel(panel, "Title", "힌트", new Vector2(.18f, .72f), new Vector2(.82f, .9f), 48);
            PaperLabel(panel, "Suggested words", string.Join("\n", (highlightedWords ?? words).Select(word =>
                {
                    var meaning = dictionary.Explain(word);
                    return meaning == word ? word : word + "  ·  " + meaning;
                })),
                new Vector2(.17f, .19f), new Vector2(.83f, .72f), 27);
            CloseButton(panel);
        }

        private Task<string[]> Search(IEnumerable<Match.Tile> hand, IReadOnlyList<Match.WordRun> board)
        {
            var letters = hand.Select(tile => tile.Letter).ToArray();
            var words = board.Select(run => run.Word).ToArray();
            var token = lifetime.Token;
            return Task.Run(() => brain.CalculateBestMove(letters, words, token), token);
        }

        private async void EndTurn(bool draw)
        {
            if (busy || !match.CanEdit || ghost)
                return;
            var error = match.EndPlayerTurn(draw);
            if (error != null)
            {
                status.text = error;
                return;
            }
            HideTooltip();
            ClearHint();
            Render();
            if (match.Result != null)
            {
                Result();
                return;
            }
            if (draw)
                Sound(Media.Tile);
            status.text = "상대 차례";
            var previous = match.Board.ToDictionary(pair => pair.Value.Id, pair => pair.Key);
            var newTiles = match.BotHand.Select(tile => tile.Id).ToHashSet();
            string[] move = null;
            try
            {
                move = await Search(match.BotHand, match.Words());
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
                Sound(Media.Move);
            Render(previous, newTiles);
            if (match.Result != null)
                StartCoroutine(FinishAfterMoves());
        }

        private IEnumerator FinishAfterMoves()
        {
            yield return new WaitForSecondsRealtime(.35f);
            Result();
        }

        private void Result()
        {
            var panel = Panel("Result");
            PaperLabel(panel, "Result title", match.Result, new Vector2(.18f, .42f), new Vector2(.82f, .83f), 64);
            ArtButton(Box(panel, "Restart", new Vector2(.19f, .23f), new Vector2(.48f, .37f)), "restartBtn",
                () => SceneManager.LoadScene("Game"));
            ArtButton(Box(panel, "Main menu", new Vector2(.52f, .23f), new Vector2(.81f, .37f)), "MainMenuBtn",
                () => SceneManager.LoadScene("MainMenu"));
        }

        private void OnDestroy()
        {
            lifetime.Cancel();
            lifetime.Dispose();
        }
    }
}

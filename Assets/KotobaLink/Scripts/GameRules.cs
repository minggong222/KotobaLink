using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace KotobaLink
{
    /// <summary>
    /// Main/Dictionary.txt, built by tools/dictionary from JMdict: one "word TAB common TAB meaning" line per word.
    /// Every word is accepted on the board; only common ones are offered by bots and hints.
    /// </summary>
    public sealed class WordDictionary
    {
        /// <summary>Longest word bots and hints look for; longer ones are still accepted from players.</summary>
        private const int LongestSuggested = 8;

        private readonly Dictionary<string, string> meanings = new(StringComparer.Ordinal);
        /// <summary>Common words, the ones bots play and hints suggest.</summary>
        public string[] Words { get; private set; }

        public WordDictionary(string text)
        {
            var common = new List<string>();
            foreach (var line in text.TrimStart('\uFEFF').Split('\n'))
            {
                var fields = line.TrimEnd('\r').Split('\t');
                if (fields.Length < 3 || fields[0].Length < 2)
                    continue;
                meanings[fields[0]] = fields[2];
                if (fields[1] == "1" && fields[0].Length <= LongestSuggested)
                    common.Add(fields[0]);
            }
            Words = common.OrderBy(word => word.Length).ThenBy(word => word, StringComparer.Ordinal).ToArray();
        }

        /// <summary>For a beginners' game: bots and hints use only these words, each with its one plain meaning.</summary>
        public void Teach(IEnumerable<BeginnerWord> words)
        {
            var taught = words.GroupBy(word => word.Word).ToArray();
            foreach (var word in taught)
                meanings[word.Key] = string.Join("//", word.Select(sense => sense.Entry));
            Words = taught.Select(word => word.Key).OrderBy(word => word.Length).ThenBy(word => word, StringComparer.Ordinal).ToArray();
        }

        public bool Contains(string word) => meanings.ContainsKey(word);

        /// <summary>The senses of a meaning, which the dictionary separates with "//".</summary>
        public static string[] Senses(string meaning) => meaning.Split(new[] { "//" }, StringSplitOptions.None);

        /// <summary>A meaning with each sense on its own line.</summary>
        public static string Lines(string meaning) => string.Join("\n", Senses(meaning));

        public string Explain(string word) =>
            meanings.TryGetValue(word, out var meaning) && !string.IsNullOrWhiteSpace(meaning) ? meaning : word;
    }

    internal static class Kana
    {
        private static readonly string[] Groups =
        {
            "あぁ", "いぃ", "うぅゔ", "えぇ", "おぉ",
            "かが", "きぎ", "くぐ", "けげ", "こご",
            "さざ", "しじ", "すず", "せぜ", "そぞ",
            "ただ", "ちぢ", "つづっ", "てで", "とど",
            "な", "に", "ぬ", "ね", "の",
            "はばぱ", "ひびぴ", "ふぶぷ", "へべぺ", "ほぼぽ",
            "ま", "み", "む", "め", "も",
            "やゃ", "ゆゅ", "よょ", "ら", "り", "る", "れ", "ろ", "わゎ", "を", "ん"
        };

        private static readonly Dictionary<char, string> ByLetter = Groups
            .SelectMany(group => group.Select(letter => (letter, group)))
            .ToDictionary(pair => pair.letter, pair => pair.group);

        // あいう order: a letter's group, then its small or voiced form inside the group.
        private static readonly Dictionary<char, int> OrderByLetter = Groups
            .SelectMany((group, groupIndex) => group.Select((letter, index) => (letter, order: groupIndex * 4 + index)))
            .ToDictionary(pair => pair.letter, pair => pair.order);

        public static IEnumerable<char> BaseLetters => Groups.Select(group => group[0]);
        public static int Order(char letter) => OrderByLetter.TryGetValue(letter, out var order) ? order : int.MaxValue;
        public static char Base(char letter) => ByLetter.TryGetValue(letter, out var group) ? group[0] : letter;
        /// <summary>Every form a tile can show: the plain letter, then its voiced and small forms.</summary>
        public static string Variants(char letter) => ByLetter.TryGetValue(letter, out var group) ? group : letter.ToString();
    }

    public sealed class Match
    {
        public const int Rows = 6;
        public const int Columns = 32;
        public const int StartingHand = 14;
        /// <summary>Tiles each seat starts with in a beginners' game.</summary>
        public const int SmallHand = 7;

        public readonly struct Cell : IEquatable<Cell>
        {
            public int Row { get; }
            public int Column { get; }
            public Cell(int row, int column) => (Row, Column) = (row, column);
            public bool Equals(Cell other) => Row == other.Row && Column == other.Column;
            public override bool Equals(object obj) => obj is Cell other && Equals(other);
            public override int GetHashCode() => Row * Columns + Column;
        }

        public readonly struct Tile
        {
            public int Id { get; }
            public char Letter { get; }
            public Tile(int id, char letter) => (Id, Letter) = (id, letter);
            public Tile WithLetter(char letter) => new(Id, letter);
        }

        public sealed class WordRun
        {
            public Cell Start { get; }
            public Tile[] Tiles { get; }
            public string Word => new(Tiles.Select(tile => tile.Letter).ToArray());
            public WordRun(Cell start, Tile[] tiles) => (Start, Tiles) = (start, tiles);
        }

        public enum SeatKind
        {
            /// <summary>Plays on this device: the board and hand are edited tile by tile.</summary>
            Human,
            /// <summary>Plays on this device through <see cref="BotBrain"/>.</summary>
            Bot,
            /// <summary>Plays on another device; its moves arrive as finished words.</summary>
            Remote
        }

        public sealed class Seat
        {
            public string Name { get; internal set; }
            public SeatKind Kind { get; internal set; }
            public List<Tile> Hand { get; internal set; } = new();
            public int WordCount { get; internal set; }
            public string LongestWord { get; internal set; } = "";
            /// <summary>New words from this seat's latest turn; empty if it drew or passed.</summary>
            public IReadOnlyList<string> LastWords { get; internal set; } = Array.Empty<string>();
            public Seat(string name, SeatKind kind) => (Name, Kind) = (name, kind);
        }

        private readonly WordDictionary dictionary;
        private readonly List<char> deck;
        private readonly Seat[] seats;
        private List<Tile> savedHand;
        private Dictionary<Cell, Tile> savedBoard = new();
        private readonly Stack<(List<Tile> hand, Dictionary<Cell, Tile> board)> history = new();
        private int nextId;
        private int emptyPasses;
        private int firstSeat;

        public IReadOnlyList<Seat> Seats => seats;
        /// <summary>Index of the seat whose turn it is.</summary>
        public int Current { get; private set; }
        public Seat Turn => seats[Current];
        public Dictionary<Cell, Tile> Board { get; private set; } = new();
        public int DeckCount => deck.Count;
        public bool Over { get; private set; }
        /// <summary>Winning seat once <see cref="Over"/>; -1 for a draw.</summary>
        public int Winner { get; private set; } = -1;
        /// <summary>Tile-by-tile editing is only for a human seat on its own turn.</summary>
        public bool CanEdit => !Over && Turn.Kind == SeatKind.Human;
        public bool CanUndo => CanEdit && history.Count > 0;
        /// <summary>Completed rounds: every seat has had a turn.</summary>
        public int Turns { get; private set; }

        private List<Tile> Hand
        {
            get => Turn.Hand;
            set => Turn.Hand = value;
        }

        public Match(WordDictionary dictionary, int seed, IReadOnlyList<Seat> players, int firstSeat = 0)
            : this(dictionary, players, firstSeat, FullDeck(new System.Random(seed)), StartingHand)
        {
        }

        /// <summary>
        /// A beginners' game: few tiles, all of them letters of the words given, and a first hand that spells three of
        /// those words exactly without changing any tile.
        /// </summary>
        public static Match Small(WordDictionary dictionary, int seed, IReadOnlyList<Seat> players, IReadOnlyList<string> words)
        {
            var random = new System.Random(seed);
            var mixed = words.Distinct().OrderBy(_ => random.Next()).ToArray();
            var plain = mixed.Where(word => word.All(letter => Kana.Base(letter) == letter)).ToArray();
            var opening = plain.Where(word => word.Length == 3).Take(1).Concat(plain.Where(word => word.Length == 2).Take(2)).ToArray();
            var hand = string.Concat(opening).ToList();
            var rest = string.Concat(mixed.Except(opening).Take(14)).Select(Kana.Base).ToList();
            Shuffle(hand, random);
            Shuffle(rest, random);
            // Tiles are dealt from the end, the first seat's before anyone else's.
            return new Match(dictionary, players, 0, rest.Concat(hand).ToList(), SmallHand);
        }

        private static List<char> FullDeck(System.Random random)
        {
            var letters = Enumerable.Range(0, 3).SelectMany(_ => Kana.BaseLetters).ToList();
            Shuffle(letters, random);
            return letters;
        }

        private static void Shuffle(List<char> letters, System.Random random)
        {
            for (var i = letters.Count - 1; i > 0; i--)
            {
                var j = random.Next(i + 1);
                (letters[i], letters[j]) = (letters[j], letters[i]);
            }
        }

        private Match(WordDictionary dictionary, IReadOnlyList<Seat> players, int firstSeat, List<char> deck, int handSize)
        {
            if (players.Count < 2 || players.Count > 4)
                throw new ArgumentException("A match needs 2 to 4 seats.", nameof(players));
            this.dictionary = dictionary;
            seats = players.ToArray();
            this.deck = deck;
            foreach (var seat in seats)
                for (var i = 0; i < handSize; i++)
                    Draw(seat.Hand);
            this.firstSeat = Current = Math.Clamp(firstSeat, 0, seats.Length - 1);
            Save();
        }

        private Match(WordDictionary dictionary, Seat[] seats, int deckCount)
        {
            this.dictionary = dictionary;
            this.seats = seats;
            deck = new List<char>(new string('?', deckCount));
        }

        /// <summary>What one seat may know: the board, its own hand, and only the size of every other hand.</summary>
        public MatchState Capture(int seat) => new()
        {
            Seat = seat,
            Names = seats.Select(s => s.Name).ToArray(),
            Counts = seats.Select(s => s.Hand.Count).ToArray(),
            WordCounts = seats.Select(s => s.WordCount).ToArray(),
            LastWords = seats.Select(s => string.Join(",", s.LastWords)).ToArray(),
            Longest = seats[seat].LongestWord,
            Deck = deck.Count,
            Current = Current,
            FirstSeat = firstSeat,
            Over = Over,
            Winner = Winner,
            Turns = Turns,
            Board = Board.Select(pair => new PlacedTile(pair.Value, pair.Key)).ToArray(),
            Hand = seats[seat].Hand.Select(tile => new PlacedTile(tile, new Cell(-1, -1))).ToArray()
        };

        /// <summary>Rebuilds a match on another device from <see cref="Capture"/>: its seat is human, the rest remote.</summary>
        public static Match Restore(WordDictionary dictionary, MatchState state)
        {
            var seats = state.Names.Select((name, i) => new Seat(name, i == state.Seat ? SeatKind.Human : SeatKind.Remote)).ToArray();
            var match = new Match(dictionary, seats, state.Deck);
            for (var i = 0; i < seats.Length; i++)
            {
                seats[i].Hand = i == state.Seat
                    ? state.Hand.Select(tile => tile.ToTile()).ToList()
                    // Other hands are hidden; placeholders only keep the counts right.
                    : Enumerable.Range(0, state.Counts[i]).Select(k => new Tile(-1 - k, '?')).ToList();
                seats[i].WordCount = state.WordCounts[i];
                seats[i].LastWords = state.LastWords[i].Length == 0 ? Array.Empty<string>() : state.LastWords[i].Split(',');
            }
            seats[state.Seat].LongestWord = state.Longest ?? "";
            match.Board = state.Board.ToDictionary(tile => tile.Cell, tile => tile.ToTile());
            match.Current = state.Current;
            match.firstSeat = state.FirstSeat;
            match.Over = state.Over;
            match.Winner = state.Winner;
            match.Turns = state.Turns;
            match.Save();
            return match;
        }

        /// <summary>The board as it stands, to send as this seat's turn.</summary>
        public PlacedTile[] Layout() => Board.Select(pair => new PlacedTile(pair.Value, pair.Key)).ToArray();

        /// <summary>A seat whose player left is played by the AI from now on.</summary>
        public void Substitute(int seat)
        {
            if (seats[seat].Kind == SeatKind.Bot)
                return;
            seats[seat].Kind = SeatKind.Bot;
            seats[seat].Name += " (AI)";
        }

        private bool Draw(List<Tile> hand)
        {
            if (deck.Count == 0)
                return false;
            hand.Add(new Tile(nextId++, deck[^1]));
            deck.RemoveAt(deck.Count - 1);
            return true;
        }

        public IReadOnlyList<WordRun> Words() => ReadWords(Board);

        private static List<WordRun> ReadWords(Dictionary<Cell, Tile> board)
        {
            var words = new List<WordRun>();
            foreach (var row in board.Keys.Select(cell => cell.Row).Distinct().OrderBy(row => row))
            {
                var column = 0;
                while (column < Columns)
                {
                    var start = new Cell(row, column);
                    var letters = new List<Tile>();
                    while (column < Columns && board.TryGetValue(new Cell(row, column), out var tile))
                    {
                        letters.Add(tile);
                        column++;
                    }
                    if (letters.Count > 0)
                        words.Add(new WordRun(start, letters.ToArray()));
                    column++;
                }
            }
            return words;
        }

        public string MeaningAt(Cell cell)
        {
            foreach (var word in Words())
                if (word.Start.Row == cell.Row && cell.Column >= word.Start.Column &&
                    cell.Column < word.Start.Column + word.Tiles.Length && dictionary.Contains(word.Word))
                    return dictionary.Explain(word.Word);
            return null;
        }

        public bool Move(int tileId, Cell? from, Cell? to, int rackPosition)
        {
            var snapshot = Snapshot();
            if (!TryMove(tileId, from, to, rackPosition))
                return false;
            history.Push(snapshot);
            return true;
        }

        private (List<Tile> hand, Dictionary<Cell, Tile> board) Snapshot() =>
            (new List<Tile>(Hand), new Dictionary<Cell, Tile>(Board));

        private bool TryMove(int tileId, Cell? from, Cell? to, int rackPosition)
        {
            if (!CanEdit || from.HasValue && Nullable.Equals(from, to))
                return false;

            var handIndex = Hand.FindIndex(tile => tile.Id == tileId);
            Tile moving;
            if (from is Cell source)
            {
                if (!Board.TryGetValue(source, out moving) || moving.Id != tileId)
                    return false;
            }
            else
            {
                if (handIndex < 0)
                    return false;
                moving = Hand[handIndex];
            }

            if (to is Cell target)
            {
                if (target.Row < 0 || target.Row >= Rows || target.Column < 0 || target.Column >= Columns)
                    return false;
                if (Board.TryGetValue(target, out var displaced))
                {
                    if (!from.HasValue)
                        return false;
                    Board[from.Value] = displaced;
                }
                else if (from.HasValue)
                    Board.Remove(from.Value);
                if (!from.HasValue)
                    Hand.RemoveAt(handIndex);
                Board[target] = moving;
                return true;
            }

            if (from.HasValue)
            {
                if (savedBoard.Values.Any(tile => tile.Id == tileId))
                    return false;
                Board.Remove(from.Value);
            }
            else
            {
                Hand.RemoveAt(handIndex);
                if (handIndex < rackPosition)
                    rackPosition--;
            }
            Hand.Insert(Math.Clamp(rackPosition, 0, Hand.Count), moving);
            return true;
        }

        /// <summary>Shows one of the tile's own variants (e.g. は → ぱ). Returns false if nothing changed.</summary>
        public bool SetLetter(int tileId, Cell? cell, char letter)
        {
            if (!CanEdit)
                return false;
            var snapshot = Snapshot();
            if (cell is Cell position)
            {
                if (!Board.TryGetValue(position, out var tile) || tile.Id != tileId || tile.Letter == letter ||
                    Kana.Base(tile.Letter) != Kana.Base(letter))
                    return false;
                history.Push(snapshot);
                Board[position] = tile.WithLetter(letter);
                return true;
            }
            var index = Hand.FindIndex(tile => tile.Id == tileId);
            if (index < 0 || Hand[index].Letter == letter || Kana.Base(Hand[index].Letter) != Kana.Base(letter))
                return false;
            history.Push(snapshot);
            Hand[index] = Hand[index].WithLetter(letter);
            return true;
        }

        public bool Undo()
        {
            if (!CanUndo)
                return false;
            (Hand, Board) = history.Pop();
            return true;
        }

        public void SortHand()
        {
            if (!CanEdit)
                return;
            var sorted = Hand.OrderBy(tile => Kana.Order(tile.Letter)).ToList();
            if (sorted.Select(tile => tile.Id).SequenceEqual(Hand.Select(tile => tile.Id)))
                return;
            history.Push(Snapshot());
            Hand = sorted;
            // Keep the order after 되돌리기 as well.
            savedHand = savedHand.OrderBy(tile => Kana.Order(tile.Letter)).ToList();
        }

        public void Reset()
        {
            if (!CanEdit)
                return;
            Hand = new List<Tile>(savedHand);
            Board = new Dictionary<Cell, Tile>(savedBoard);
            history.Clear();
        }

        private bool BoardChanged => Board.Count != savedBoard.Count ||
            Board.Any(pair => !savedBoard.TryGetValue(pair.Key, out var tile) ||
                pair.Value.Id != tile.Id || pair.Value.Letter != tile.Letter);

        // The turn's starting point, for 되돌리기 and for checking what the seat changed.
        private void Save()
        {
            savedHand = new List<Tile>(Hand);
            savedBoard = new Dictionary<Cell, Tile>(Board);
            history.Clear();
        }

        // Words in after that were not on the board before, counting repeats.
        private static string[] NewWords(IEnumerable<WordRun> before, IEnumerable<WordRun> after)
        {
            var old = before.Select(run => run.Word).ToList();
            return after.Select(run => run.Word).Where(word => !old.Remove(word)).ToArray();
        }

        /// <summary>Ends a human seat's turn: draws a tile, or checks what it placed. Returns an error to show, or null.</summary>
        public string EndTurn(bool draw)
        {
            if (!CanEdit)
                return null;
            if (draw)
            {
                if (BoardChanged)
                    Reset();
                Pass();
            }
            else
            {
                var error = Check();
                if (error != null)
                    return error;
                Played(NewWords(ReadWords(savedBoard), Words()));
            }
            Advance();
            return null;
        }

        /// <summary>Whether the human seat's board could be submitted now; an error to show, or null.</summary>
        public string CheckTurn() => CanEdit ? Check() : "지금은 낼 수 없습니다.";

        private string Check()
        {
            // Like the bot, a player must play at least one tile from the hand to end a turn.
            if (!BoardChanged || Hand.Count >= savedHand.Count)
                return "거치대의 타일을 하나 이상 배치한 뒤 검사해 주세요.";
            var invalid = Words().FirstOrDefault(word => !dictionary.Contains(word.Word));
            return invalid != null ? "사전에 없는 단어 · " + invalid.Word : null;
        }

        /// <summary>
        /// Ends a remote seat's turn with the board it arranged on its own device. Every tile must be one that was on
        /// the board or in that seat's hand, keeping its letter group; returns an error to send back, or null.
        /// </summary>
        public string SubmitLayout(IReadOnlyList<PlacedTile> layout, bool draw)
        {
            if (Over || Turn.Kind != SeatKind.Remote)
                return "지금은 낼 수 없습니다.";
            if (draw)
            {
                Pass();
                Advance();
                return null;
            }
            var owned = savedBoard.Values.Concat(Hand).ToDictionary(tile => tile.Id);
            var board = new Dictionary<Cell, Tile>();
            var used = new HashSet<int>();
            foreach (var placed in layout ?? Array.Empty<PlacedTile>())
            {
                var cell = placed.Cell;
                if (cell.Row < 0 || cell.Row >= Rows || cell.Column < 0 || cell.Column >= Columns ||
                    !owned.TryGetValue(placed.Id, out var tile) || !used.Add(placed.Id) || board.ContainsKey(cell) ||
                    placed.Letter == null || placed.Letter.Length != 1 || Kana.Base(placed.Letter[0]) != Kana.Base(tile.Letter))
                    return "잘못된 배치입니다.";
                board[cell] = tile.WithLetter(placed.Letter[0]);
            }
            if (savedBoard.Values.Any(tile => !used.Contains(tile.Id)))
                return "판의 타일은 거치대로 되돌릴 수 없습니다.";
            var (oldBoard, oldHand) = (Board, Hand);
            Board = board;
            Hand = oldHand.Where(tile => !used.Contains(tile.Id)).ToList();
            var error = Check();
            if (error != null)
            {
                (Board, Hand) = (oldBoard, oldHand);
                return error;
            }
            Played(NewWords(ReadWords(savedBoard), Words()));
            Advance();
            return null;
        }

        /// <summary>
        /// Ends a bot or remote seat's turn with the full list of words it wants on the board, or null to draw.
        /// Returns whether the words were played; a move that does not fit the rules draws instead.
        /// </summary>
        public bool PlayWords(string[] words)
        {
            if (Over || Turn.Kind == SeatKind.Human)
                return false;
            var before = Words().ToList();
            var played = words != null && TryApplyBotMove(words);
            if (played)
                Played(NewWords(before, Words()));
            else
                Pass();
            Advance();
            return played;
        }

        private void Played(string[] words)
        {
            emptyPasses = 0;
            Turn.LastWords = words;
            Turn.WordCount += words.Length;
            foreach (var word in words)
                if (word.Length > Turn.LongestWord.Length)
                    Turn.LongestWord = word;
        }

        private void Pass()
        {
            Turn.LastWords = Array.Empty<string>();
            if (!Draw(Hand))
                emptyPasses++;
        }

        private void Advance()
        {
            if (Hand.Count == 0)
            {
                Finish(Current);
                return;
            }
            // Nobody could play or draw for a whole round: the fewest tiles wins, and a shared lowest is a draw.
            if (emptyPasses >= seats.Length)
            {
                var fewest = seats.Min(seat => seat.Hand.Count);
                var leaders = Enumerable.Range(0, seats.Length).Where(i => seats[i].Hand.Count == fewest).ToArray();
                Finish(leaders.Length == 1 ? leaders[0] : -1);
                return;
            }
            Current = (Current + 1) % seats.Length;
            if (Current == firstSeat)
                Turns++;
            Save();
        }

        private void Finish(int winner)
        {
            Over = true;
            Winner = winner;
            Turns++;
            Save();
        }

        private bool TryApplyBotMove(string[] desiredWords)
        {
            var next = new Dictionary<Cell, Tile>();
            var existing = Words().ToList();
            var kept = new List<Tile[]>();
            var unmatched = new List<string>();
            foreach (var word in desiredWords)
            {
                var same = existing.FindIndex(run => run.Word == word);
                if (same < 0)
                {
                    unmatched.Add(word);
                    continue;
                }
                WriteRun(next, existing[same].Start, existing[same].Tiles);
                kept.Add(existing[same].Tiles);
                existing.RemoveAt(same);
            }

            var boardPool = existing.SelectMany(run => run.Tiles).ToList();
            var botPool = new List<Tile>(Hand);
            var added = new List<Tile[]>();
            foreach (var word in unmatched)
            {
                var tiles = new Tile[word.Length];
                for (var i = 0; i < word.Length; i++)
                {
                    var letter = word[i];
                    if (!Take(boardPool, letter, out var tile) && !Take(botPool, letter, out tile))
                        return false;
                    tiles[i] = tile.WithLetter(letter);
                }
                added.Add(tiles);
            }
            if (boardPool.Count != 0 || botPool.Count == Hand.Count)
                return false;

            foreach (var tiles in added)
            {
                if (!FindSpace(next, tiles.Length, out var start))
                {
                    // A player can leave enough empty cells in total without leaving a free run.
                    // Repack all words only when the current layout cannot fit the bot's move.
                    next.Clear();
                    if (!TryPackRuns(next, kept.Concat(added)))
                        return false;
                    break;
                }
                WriteRun(next, start, tiles);
            }
            Board = next;
            Hand = botPool;
            return true;
        }

        private static bool TryPackRuns(Dictionary<Cell, Tile> board, IEnumerable<Tile[]> words)
        {
            var runs = words.OrderByDescending(run => run.Length).ToArray();
            // Charge each run one separator and let each row have one extra virtual cell.
            var capacity = Enumerable.Repeat(Columns + 1, Rows).ToArray();
            if (runs.Any(run => run.Length > Columns) || runs.Sum(run => run.Length + 1) > capacity.Sum())
                return false;
            var rowByRun = new int[runs.Length];
            var failed = new HashSet<string>();
            if (!AssignRows(runs, 0, capacity, rowByRun, failed))
                return false;

            var nextColumn = new int[Rows];
            for (var i = 0; i < runs.Length; i++)
            {
                var row = rowByRun[i];
                WriteRun(board, new Cell(row, nextColumn[row]), runs[i]);
                nextColumn[row] += runs[i].Length + 1;
            }
            return true;
        }

        private static bool AssignRows(Tile[][] runs, int index, int[] capacity, int[] rowByRun, HashSet<string> failed)
        {
            if (index == runs.Length)
                return true;
            var key = string.Join(",", capacity.OrderBy(value => value));
            if (!failed.Add(key))
                return false;

            var size = runs[index].Length + 1;
            var tried = new HashSet<int>();
            // Emptiest row first keeps the rows even, so a repacked board stays narrow.
            foreach (var row in Enumerable.Range(0, capacity.Length).OrderByDescending(row => capacity[row]))
            {
                if (capacity[row] < size || !tried.Add(capacity[row]))
                    continue;
                rowByRun[index] = row;
                capacity[row] -= size;
                if (AssignRows(runs, index + 1, capacity, rowByRun, failed))
                    return true;
                capacity[row] += size;
            }
            return false;
        }

        private static bool Take(List<Tile> pool, char letter, out Tile tile)
        {
            var index = pool.FindIndex(candidate => candidate.Letter == letter);
            if (index < 0)
                index = pool.FindIndex(candidate => Kana.Base(candidate.Letter) == Kana.Base(letter));
            if (index < 0)
            {
                tile = default;
                return false;
            }
            tile = pool[index];
            pool.RemoveAt(index);
            return true;
        }

        // Leftmost column first, top to bottom, so the board grows downwards before sideways and stays on screen.
        private static bool FindSpace(Dictionary<Cell, Tile> board, int length, out Cell position)
        {
            for (var column = 0; column + length <= Columns; column++)
                for (var row = 0; row < Rows; row++)
                {
                    var free = true;
                    for (var offset = column - 1; offset <= column + length && free; offset++)
                        free = !board.ContainsKey(new Cell(row, offset));
                    if (free)
                    {
                        position = new Cell(row, column);
                        return true;
                    }
                }
            position = default;
            return false;
        }

        private static void WriteRun(Dictionary<Cell, Tile> board, Cell start, IReadOnlyList<Tile> tiles)
        {
            for (var i = 0; i < tiles.Count; i++)
                board.Add(new Cell(start.Row, start.Column + i), tiles[i]);
        }
    }

    /// <summary>One tile and where it sits; row -1 means in a hand. Sent between devices as JSON.</summary>
    [Serializable]
    public struct PlacedTile
    {
        public int Id;
        public string Letter;
        public int Row;
        public int Column;

        public PlacedTile(Match.Tile tile, Match.Cell cell)
        {
            Id = tile.Id;
            Letter = tile.Letter.ToString();
            Row = cell.Row;
            Column = cell.Column;
        }

        public Match.Cell Cell => new(Row, Column);
        public Match.Tile ToTile() => new(Id, string.IsNullOrEmpty(Letter) ? '?' : Letter[0]);
    }

    /// <summary>A match as one seat sees it, from <see cref="Match.Capture"/>.</summary>
    [Serializable]
    public sealed class MatchState
    {
        public int Seat;
        public string[] Names;
        public int[] Counts;
        public int[] WordCounts;
        public string[] LastWords;
        public string Longest;
        public int Deck;
        public int Current;
        public int FirstSeat;
        public bool Over;
        public int Winner;
        public int Turns;
        public PlacedTile[] Board;
        public PlacedTile[] Hand;
        /// <summary>Seconds left in the current turn, filled in by the host when it sends the state.</summary>
        public float TimeLeft;
    }
}

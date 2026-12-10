using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace KotobaLink
{
    public sealed class WordDictionary
    {
        [Serializable]
        private sealed class Row
        {
            public string Name;
            public string WordDetail;
        }

        [Serializable]
        private sealed class Table
        {
            public Row[] rows;
        }

        private readonly Dictionary<string, string> meanings = new(StringComparer.Ordinal);
        public string[] Words { get; }

        public WordDictionary(string json)
        {
            var table = JsonUtility.FromJson<Table>("{\"rows\":" + json.TrimStart('\uFEFF') + "}");
            foreach (var row in table.rows)
            {
                if (row.Name.Length >= 2)
                    meanings[row.Name] = row.WordDetail;
            }
            Words = meanings.Keys.OrderBy(word => word.Length).ThenBy(word => word, StringComparer.Ordinal).ToArray();
        }

        public bool Contains(string word) => meanings.ContainsKey(word);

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

        private readonly WordDictionary dictionary;
        private readonly List<char> deck;
        private List<Tile> savedHand;
        private Dictionary<Cell, Tile> savedBoard = new();
        private readonly Stack<(List<Tile> hand, Dictionary<Cell, Tile> board)> history = new();
        private int nextId;
        private int emptyPasses;

        public List<Tile> Hand { get; private set; } = new();
        public List<Tile> BotHand { get; } = new();
        public Dictionary<Cell, Tile> Board { get; private set; } = new();
        public int DeckCount => deck.Count;
        public bool WaitingForBot { get; private set; }
        public string Result { get; private set; }
        public bool CanEdit => !WaitingForBot && Result == null;
        public bool CanUndo => CanEdit && history.Count > 0;

        public int Turns { get; private set; }
        public int PlayerWordCount { get; private set; }
        public int BotWordCount { get; private set; }
        public string LongestWord { get; private set; } = "";
        public IReadOnlyList<string> LastPlayerWords { get; private set; } = Array.Empty<string>();
        public IReadOnlyList<string> LastBotWords { get; private set; } = Array.Empty<string>();

        public Match(WordDictionary dictionary, int seed)
        {
            this.dictionary = dictionary;
            var random = new System.Random(seed);
            deck = Enumerable.Range(0, 3).SelectMany(_ => Kana.BaseLetters).ToList();
            for (var i = deck.Count - 1; i > 0; i--)
            {
                var j = random.Next(i + 1);
                (deck[i], deck[j]) = (deck[j], deck[i]);
            }
            for (var i = 0; i < StartingHand; i++)
                Draw(Hand);
            for (var i = 0; i < StartingHand; i++)
                Draw(BotHand);
            Save();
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

        public string EndPlayerTurn(bool draw)
        {
            if (!CanEdit)
                return null;
            if (draw)
            {
                if (BoardChanged)
                    Reset();
                if (!Draw(Hand))
                    emptyPasses++;
                LastPlayerWords = Array.Empty<string>();
            }
            else
            {
                // Like the bot, a player must play at least one tile from the hand to end a turn.
                if (!BoardChanged || Hand.Count >= savedHand.Count)
                    return "거치대의 타일을 하나 이상 배치한 뒤 검사해 주세요.";
                var invalid = Words().FirstOrDefault(word => !dictionary.Contains(word.Word));
                if (invalid != null)
                    return "사전에 없는 단어 · " + invalid.Word;
                emptyPasses = 0;
                LastPlayerWords = NewWords(ReadWords(savedBoard), Words());
                PlayerWordCount += LastPlayerWords.Count;
                foreach (var word in LastPlayerWords)
                    if (word.Length > LongestWord.Length)
                        LongestWord = word;
            }

            Turns++;
            Save();
            if (Hand.Count == 0)
                Result = "Player Win";
            else
                WaitingForBot = true;
            return null;
        }

        public bool EndBotTurn(string[] words)
        {
            if (!WaitingForBot)
                return false;
            var before = Words().ToList();
            var played = words != null && TryApplyBotMove(words);
            LastBotWords = played ? NewWords(before, Words()) : Array.Empty<string>();
            BotWordCount += LastBotWords.Count;
            if (played)
                emptyPasses = 0;
            else if (!Draw(BotHand))
                emptyPasses++;

            if (BotHand.Count == 0)
                Result = "AI Win";
            else if (emptyPasses >= 2)
                Result = Hand.Count == BotHand.Count ? "Draw" : Hand.Count < BotHand.Count ? "Player Win" : "AI Win";
            WaitingForBot = false;
            Save();
            return played;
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
            var botPool = new List<Tile>(BotHand);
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
            if (boardPool.Count != 0 || botPool.Count == BotHand.Count)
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
            BotHand.Clear();
            BotHand.AddRange(botPool);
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
}

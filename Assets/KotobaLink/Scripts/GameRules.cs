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

        public static IEnumerable<char> BaseLetters => Groups.Select(group => group[0]);
        public static char Base(char letter) => ByLetter.TryGetValue(letter, out var group) ? group[0] : letter;
        public static char Next(char letter) =>
            ByLetter.TryGetValue(letter, out var group) ? group[(group.IndexOf(letter) + 1) % group.Length] : letter;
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
        private int nextId;
        private int emptyPasses;

        public List<Tile> Hand { get; private set; } = new();
        public List<Tile> BotHand { get; } = new();
        public Dictionary<Cell, Tile> Board { get; private set; } = new();
        public int DeckCount => deck.Count;
        public bool WaitingForBot { get; private set; }
        public string Result { get; private set; }
        public bool CanEdit => !WaitingForBot && Result == null;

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

        public void Cycle(int tileId, Cell? cell)
        {
            if (!CanEdit)
                return;
            if (cell is Cell position)
            {
                if (Board.TryGetValue(position, out var tile) && tile.Id == tileId)
                    Board[position] = tile.WithLetter(Kana.Next(tile.Letter));
                return;
            }
            var index = Hand.FindIndex(tile => tile.Id == tileId);
            if (index >= 0)
                Hand[index] = Hand[index].WithLetter(Kana.Next(Hand[index].Letter));
        }

        public void Reset()
        {
            if (!CanEdit)
                return;
            Hand = new List<Tile>(savedHand);
            Board = new Dictionary<Cell, Tile>(savedBoard);
        }

        private bool BoardChanged => Board.Count != savedBoard.Count ||
            Board.Any(pair => !savedBoard.TryGetValue(pair.Key, out var tile) ||
                pair.Value.Id != tile.Id || pair.Value.Letter != tile.Letter);

        private void Save()
        {
            savedHand = new List<Tile>(Hand);
            savedBoard = new Dictionary<Cell, Tile>(Board);
        }

        public string EndPlayerTurn(bool draw)
        {
            if (!CanEdit)
                return null;
            var invalid = Words().FirstOrDefault(word => !dictionary.Contains(word.Word));
            if (!draw && invalid != null)
                return "사전에 없는 단어 · " + invalid.Word;
            if (draw && (invalid != null || !BoardChanged))
            {
                Reset();
                if (!Draw(Hand))
                    emptyPasses++;
            }
            else if (BoardChanged)
                emptyPasses = 0;
            else if (deck.Count == 0)
                emptyPasses++;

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
            var played = words != null && TryApplyBotMove(words);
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
                existing.RemoveAt(same);
            }

            var boardPool = existing.SelectMany(run => run.Tiles).ToList();
            var botPool = new List<Tile>(BotHand);
            foreach (var word in unmatched)
            {
                if (!FindSpace(next, word.Length, out var start))
                    return false;
                var tiles = new Tile[word.Length];
                for (var i = 0; i < word.Length; i++)
                {
                    var letter = word[i];
                    if (!Take(boardPool, letter, out var tile) && !Take(botPool, letter, out tile))
                        return false;
                    tiles[i] = tile.WithLetter(letter);
                }
                WriteRun(next, start, tiles);
            }
            if (boardPool.Count != 0 || botPool.Count == BotHand.Count)
                return false;
            Board = next;
            BotHand.Clear();
            BotHand.AddRange(botPool);
            return true;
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

        private static bool FindSpace(Dictionary<Cell, Tile> board, int length, out Cell position)
        {
            for (var row = 0; row < Rows; row++)
                for (var column = 0; column + length <= Columns; column++)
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

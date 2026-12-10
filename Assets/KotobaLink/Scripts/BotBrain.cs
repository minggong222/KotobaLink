using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace KotobaLink
{
    public sealed class BotBrain
    {
        private sealed class Candidate
        {
            public readonly string Word;
            public readonly string Letters;
            public Candidate(string word)
            {
                Word = word;
                Letters = new string(word.Select(Kana.Base).ToArray());
            }
        }

        private readonly Candidate[] words;
        private readonly Dictionary<char, Candidate[]> anchored;

        public BotBrain(WordDictionary dictionary)
        {
            words = dictionary.Words.Select(word => new Candidate(word)).ToArray();
            anchored = words
                .SelectMany(word => word.Letters.Distinct().Select(letter => (letter, word)))
                .GroupBy(pair => pair.letter)
                .ToDictionary(group => group.Key, group => group.Select(pair => pair.word).ToArray());
        }

        /// <param name="maxTiles">Most hand tiles one move may use.</param>
        /// <param name="preferMore">Try the largest move first instead of the smallest.</param>
        public string[] CalculateBestMove(char[] hand, string[] board, int maxTiles = 3, bool preferMore = false,
            CancellationToken cancellation = default)
        {
            var handPool = new string(hand.Select(Kana.Base).ToArray());
            var limit = Math.Min(maxTiles, hand.Length);
            var maxGroups = Math.Min(board.Length, board.Length <= 6 ? 4 : 3);
            var boardLetters = board.Select(word => new string(word.Select(Kana.Base).ToArray())).ToArray();

            if (preferMore)
            {
                for (var target = limit; target >= 1; target--)
                {
                    var move = target >= 2 ? HandWord(handPool, board, target) : null;
                    // Each size gets its own budget so a long first try cannot starve the smaller ones.
                    var budget = 60000;
                    move ??= Rebuilt(board, boardLetters, handPool, target, maxGroups, cancellation, ref budget);
                    if (move != null)
                        return move;
                }
                return null;
            }

            for (var target = 2; target <= limit; target++)
            {
                var move = HandWord(handPool, board, target);
                if (move != null)
                    return move;
            }
            // Keep a long, late-game board from making the player wait indefinitely.
            var shared = 150000;
            for (var target = 1; target <= limit && shared >= 0; target++)
            {
                var move = Rebuilt(board, boardLetters, handPool, target, maxGroups, cancellation, ref shared);
                if (move != null)
                    return move;
            }
            return null;
        }

        private string[] HandWord(string handPool, string[] board, int target)
        {
            foreach (var word in words)
                if (word.Letters.Length == target && Consume(word.Letters, "", handPool, target, out _, out _))
                    return board.Append(word.Word).ToArray();
            return null;
        }

        private string[] Rebuilt(string[] board, string[] boardLetters, string handPool, int target, int maxGroups,
            CancellationToken cancellation, ref int budget)
        {
            for (var count = 1; count <= maxGroups; count++)
                foreach (var unlocked in Choose(board.Length, new int[count], 0, 0))
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (--budget < 0)
                        return null;
                    var pool = string.Concat(unlocked.Select(index => boardLetters[index]));
                    var rebuilt = new List<string>();
                    var visited = new HashSet<string>(StringComparer.Ordinal);
                    if (Rebuild(pool, handPool, target, rebuilt, visited, cancellation, ref budget))
                        return board.Where((word, index) => Array.BinarySearch(unlocked, index) < 0)
                            .Concat(rebuilt).ToArray();
                }
            return null;
        }

        private bool Rebuild(string board, string hand, int remaining, List<string> result,
            HashSet<string> visited, CancellationToken cancellation, ref int budget)
        {
            if (board.Length == 0)
                return remaining == 0;
            if (board.Length + remaining < 2 || !anchored.TryGetValue(board[0], out var candidates))
                return false;
            var key = new string(board.OrderBy(letter => letter).ToArray()) + "|" +
                new string(hand.OrderBy(letter => letter).ToArray());
            if (!visited.Add(key))
                return false;
            foreach (var word in candidates)
            {
                if (word.Letters.Length > board.Length + remaining)
                    break;
                if (--budget < 0)
                    return false;
                if (budget % 256 == 0)
                    cancellation.ThrowIfCancellationRequested();
                if (!Consume(word.Letters, board, hand, remaining, out var nextBoard, out var nextHand) ||
                    nextBoard.Length == board.Length)
                    continue;
                result.Add(word.Word);
                if (Rebuild(nextBoard, nextHand, remaining - (hand.Length - nextHand.Length),
                    result, visited, cancellation, ref budget))
                    return true;
                result.RemoveAt(result.Count - 1);
            }
            return false;
        }

        private static bool Consume(string word, string board, string hand, int handBudget,
            out string nextBoard, out string nextHand)
        {
            nextBoard = board;
            nextHand = hand;
            foreach (var letter in word)
            {
                var index = nextBoard.IndexOf(letter);
                if (index >= 0)
                {
                    nextBoard = nextBoard.Remove(index, 1);
                    continue;
                }
                index = nextHand.IndexOf(letter);
                if (index < 0 || handBudget-- == 0)
                    return false;
                nextHand = nextHand.Remove(index, 1);
            }
            return true;
        }

        private static IEnumerable<int[]> Choose(int count, int[] indices, int slot, int first)
        {
            if (slot == indices.Length)
            {
                yield return indices;
                yield break;
            }
            for (var index = first; index <= count - (indices.Length - slot); index++)
            {
                indices[slot] = index;
                foreach (var combination in Choose(count, indices, slot + 1, index + 1))
                    yield return combination;
            }
        }
    }
}

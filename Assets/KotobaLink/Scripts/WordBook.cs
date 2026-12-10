using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace KotobaLink
{
    /// <summary>Words the player has met in games, newest first, kept in PlayerPrefs.</summary>
    public static class WordBook
    {
        private const string Key = "wordbook";
        private const int Limit = 1000;

        public static List<(string word, string meaning)> Entries =>
            PlayerPrefs.GetString(Key, "")
                .Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(line =>
                {
                    var parts = line.Split('\t');
                    return (parts[0], parts.Length > 1 ? parts[1] : parts[0]);
                })
                .ToList();

        /// <summary>Adds words not already in the book and returns how many were new.</summary>
        public static int Add(IEnumerable<(string word, string meaning)> words)
        {
            var entries = Entries;
            var known = new HashSet<string>(entries.Select(entry => entry.word), StringComparer.Ordinal);
            var added = words.Where(entry => known.Add(entry.word))
                .Select(entry => (entry.word, Clean(entry.meaning)))
                .Reverse()
                .ToList();
            if (added.Count == 0)
                return 0;
            entries.InsertRange(0, added);
            PlayerPrefs.SetString(Key, string.Join("\n",
                entries.Take(Limit).Select(entry => entry.word + "\t" + entry.meaning)));
            PlayerPrefs.Save();
            return added.Count;
        }

        private static string Clean(string text) => text.Replace('\n', ' ').Replace('\t', ' ');
    }
}

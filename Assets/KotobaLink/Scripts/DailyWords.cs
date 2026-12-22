using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace KotobaLink
{
    /// <summary>One word the player keeps, and when it is due for review.</summary>
    public sealed class MyWord
    {
        public BeginnerWord Word;
        public int Added;
        /// <summary>Reviews passed in a row; at <see cref="MyWords.Steps"/> the word counts as learned.</summary>
        public int Step;
        public int Due;
        public bool Learned => Step >= MyWords.Steps;
    }

    /// <summary>
    /// The player's own word book, newest first, kept in PlayerPrefs. Unlike <see cref="WordBook"/>, which fills up with
    /// everything met in games, it holds only daily words and words put in by hand, and brings each back for review.
    /// </summary>
    public static class MyWords
    {
        private const string Key = "mywords";
        // Days until the next review after each success.
        private static readonly int[] Gaps = { 1, 3, 7, 14 };
        public static int Steps => Gaps.Length;

        private static List<MyWord> cache;

        public static IReadOnlyList<MyWord> All => cache ??= PlayerPrefs.GetString(Key, "")
            .Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t'))
            .Where(fields => fields.Length >= 7)
            .Select(fields => new MyWord
            {
                Word = new BeginnerWord("", fields[0], fields[1], fields[2], fields[3]),
                Added = Number(fields[4]), Step = Number(fields[5]), Due = Number(fields[6])
            })
            .ToList();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Forget() => cache = null;

        private static int Number(string text) => int.TryParse(text, out var value) ? value : 0;

        /// <summary>Whether a word spelled this way is kept, whatever its meaning.</summary>
        public static bool Has(string word) => All.Any(entry => entry.Word.Word == word);

        private static MyWord Find(BeginnerWord word) => All.FirstOrDefault(entry => entry.Word.Key == word.Key);

        public static bool Has(BeginnerWord word) => Find(word) != null;

        public static List<MyWord> Due => All.Where(entry => !entry.Learned && entry.Due <= DailyWords.Today).OrderBy(entry => entry.Due).ToList();

        public static void Add(BeginnerWord word)
        {
            if (Has(word))
                return;
            var today = DailyWords.Today;
            var entries = All.ToList();
            entries.Insert(0, new MyWord { Word = word, Added = today, Due = today + Gaps[0] });
            Save(entries);
        }

        public static void Remove(MyWord word) => Save(All.Where(entry => entry != word).ToList());

        /// <summary>A review: success pushes the next one further away, a slip starts over tomorrow.</summary>
        public static void Grade(BeginnerWord word, bool passed)
        {
            var entry = Find(word);
            var today = DailyWords.Today;
            if (entry == null || entry.Learned || entry.Due > today)
                return;
            entry.Step = passed ? entry.Step + 1 : 0;
            entry.Due = today + Gaps[Mathf.Min(entry.Step, Gaps.Length - 1)];
            Save(All.ToList());
        }

        private static void Save(List<MyWord> entries)
        {
            cache = entries;
            PlayerPrefs.SetString(Key, string.Join("\n", entries.Select(entry => string.Join("\t",
                entry.Word.Word, entry.Word.Meaning, entry.Word.Reading, entry.Word.Spelling, entry.Added, entry.Step, entry.Due))));
            PlayerPrefs.Save();
        }

        /// <summary>A dictionary entry cut down to its first spelling and meaning, or null if it has no usable one.</summary>
        public static BeginnerWord FromDictionary(string word, string entry)
        {
            var sense = WordDictionary.Senses(entry)[0];
            var parts = sense.Split(new[] { " ： " }, 2, StringSplitOptions.None);
            var meaning = Regex.Split(parts[^1], @", (?![^(]*\))")[0].Trim();
            if (parts.Length < 2 || meaning.Length == 0)
                return null;
            return new BeginnerWord("", word, meaning, Hangul.Of(word), parts[0] == word ? "" : parts[0]);
        }
    }

    /// <summary>The same few new words for a whole day, and how many days in a row they were finished.</summary>
    public static class DailyWords
    {
        public static readonly int[] Counts = { 5, 7, 10 };
        public static readonly string[] LevelNames = { "기초", "일반" };

        /// <summary>The local date as a day number.</summary>
        public static int Today => (DateTime.Now.Date - new DateTime(2020, 1, 1)).Days;

        public static int Count
        {
            get => PlayerPrefs.GetInt("daily.count", 7);
            set => PlayerPrefs.SetInt("daily.count", value);
        }

        public static int Level
        {
            get => PlayerPrefs.GetInt("daily.level", 0);
            set
            {
                PlayerPrefs.SetInt("daily.level", value);
                // Words not studied yet are swapped for ones of the new level.
                if (!Done)
                    PlayerPrefs.DeleteKey("daily.day");
            }
        }

        public static bool Done => PlayerPrefs.GetInt("daily.done", -1) == Today;

        /// <summary>Days in a row finished, still standing if today's words are yet to be done.</summary>
        public static int Streak => PlayerPrefs.GetInt("daily.done", -1) >= Today - 1 ? PlayerPrefs.GetInt("daily.streak", 0) : 0;

        public static void Finish()
        {
            if (Done)
                return;
            PlayerPrefs.SetInt("daily.streak", Streak + 1);
            PlayerPrefs.SetInt("daily.done", Today);
            PlayerPrefs.Save();
        }

        /// <summary>Today's words. Picked once a day; a changed count adds or drops words until they are finished.</summary>
        public static List<BeginnerWord> Words(IReadOnlyList<BeginnerWord> basic, IReadOnlyList<BeginnerWord> everyday)
        {
            var words = PlayerPrefs.GetInt("daily.day", -1) == Today
                ? PlayerPrefs.GetString("daily.words", "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(line => line.Split('\t')).Where(fields => fields.Length >= 4)
                    .Select(fields => new BeginnerWord("", fields[0], fields[1], fields[2], fields[3])).ToList()
                : new List<BeginnerWord>();
            // Words an older version picked from the whole dictionary give way to listed ones, unless they are finished.
            if (!Done)
            {
                var listed = new HashSet<string>(basic.Concat(everyday).Select(word => word.Key));
                words.RemoveAll(word => !listed.Contains(word.Key));
            }
            if (words.Count > 0 && (Done || words.Count == Count))
                return words;
            if (words.Count > Count)
                words.RemoveRange(Count, words.Count - Count);
            var taken = new HashSet<string>(MyWords.All.Select(entry => entry.Word.Word).Concat(words.Select(word => word.Word)));
            // Each level carries on with the other's words once its own have all been learned, and then starts over.
            Fill(words, Level == 0 ? basic : everyday, taken);
            Fill(words, Level == 0 ? everyday : basic, taken);
            Fill(words, Level == 0 ? basic : everyday, new HashSet<string>(words.Select(word => word.Word)));
            PlayerPrefs.SetInt("daily.day", Today);
            PlayerPrefs.SetString("daily.words", string.Join("\n",
                words.Select(word => string.Join("\t", word.Word, word.Meaning, word.Reading, word.Spelling))));
            PlayerPrefs.Save();
            return words;
        }

        private static void Fill(List<BeginnerWord> words, IEnumerable<BeginnerWord> source, HashSet<string> taken)
        {
            foreach (var word in source.OrderBy(_ => UnityEngine.Random.value))
            {
                if (words.Count >= Count)
                    return;
                if (taken.Add(word.Word))
                    words.Add(word);
            }
        }
    }
}

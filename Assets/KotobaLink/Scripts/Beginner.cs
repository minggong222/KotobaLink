using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace KotobaLink
{
    /// <summary>How kana sound, written in hangul the way Korean textbooks do.</summary>
    public static class Hangul
    {
        private const string Table =
            "あ아い이う우え에お오か카き키く쿠け케こ코が가ぎ기ぐ구げ게ご고さ사し시す스せ세そ소ざ자じ지ず즈ぜ제ぞ조" +
            "た타ち치つ츠て테と토だ다ぢ지づ즈で데ど도な나に니ぬ누ね네の노は하ひ히ふ후へ헤ほ호ば바び비ぶ부べ베ぼ보" +
            "ぱ파ぴ피ぷ푸ぺ페ぽ포ま마み미む무め메も모や야ゆ유よ요ら라り리る루れ레ろ로わ와を오んㄴっㅅ" +
            "ぁ아ぃ이ぅ우ぇ에ぉ오ゃ야ゅ유ょ요ゎ와ゔ부";

        private const int FirstSyllable = 0xAC00;
        private const int Vowels = 21;
        private const int Finals = 28;

        private static readonly Dictionary<char, char> Sounds = Enumerable.Range(0, Table.Length / 2)
            .ToDictionary(i => Table[i * 2], i => Table[i * 2 + 1]);

        /// <summary>One letter on its own; ん and っ, which only close a syllable, give the consonant they add.</summary>
        public static string Of(char kana) => Sounds.TryGetValue(kana, out var sound) ? sound.ToString() : "";

        /// <summary>A whole word, with ん and っ as final consonants and きゃ-type pairs as one syllable.</summary>
        public static string Of(string word)
        {
            var text = new StringBuilder();
            foreach (var kana in word)
            {
                var last = text.Length > 0 ? text[^1] - FirstSyllable : -1;
                var open = last >= 0 && last % Finals == 0;
                if (open && (kana == 'ん' || kana == 'っ'))
                    text[^1] += (char)(kana == 'ん' ? 4 : 19);
                else if (open && "ゃゅょ".IndexOf(kana) is var small && small >= 0)
                {
                    var initial = last / Finals / Vowels;
                    // 쟈 and 챠 are written 자 and 차 in Korean.
                    var plain = initial == 12 || initial == 14;
                    var vowel = (plain ? new[] { 0, 13, 8 } : new[] { 2, 17, 12 })[small];
                    text[^1] = (char)(FirstSyllable + (initial * Vowels + vowel) * Finals);
                }
                else
                    text.Append(Of(kana));
            }
            return text.ToString();
        }
    }

    public sealed class BeginnerWord
    {
        public string Theme { get; }
        public string Word { get; }
        public string Meaning { get; }
        public string Reading { get; }
        /// <summary>How it is written with kanji; empty if unknown or the same.</summary>
        public string Spelling { get; }

        public BeginnerWord(string theme, string word, string meaning, string reading, string spelling = "") =>
            (Theme, Word, Meaning, Reading, Spelling) = (theme, word, meaning, reading, spelling);

        /// <summary>Tells words apart: one spelling can be read in several ways, and one reading can mean several things.</summary>
        public string Key => Word + " " + Entry;

        /// <summary>The same shape as a dictionary meaning.</summary>
        public string Entry => (Spelling.Length > 0 ? Spelling : Word) + " ： " + Meaning;
    }

    /// <summary>
    /// Main/BeginnerWords.txt: "theme TAB word TAB meaning", with an optional fourth field for a word that is not
    /// read the way it is spelled. Kept apart from the big dictionary so each word has one plain meaning.
    /// </summary>
    public static class BeginnerWords
    {
        public static List<BeginnerWord> Parse(string text) => text.TrimStart('\uFEFF').Split('\n')
            .Select(line => line.TrimEnd('\r').Split('\t'))
            .Where(fields => fields.Length >= 3)
            .Select(fields => new BeginnerWord(fields[0], fields[1], fields[2], fields.Length > 3 ? fields[3] : Hangul.Of(fields[1])))
            .ToList();
    }

    /// <summary>
    /// Main/EverydayWords.txt: "word TAB meaning TAB spelling", the words of an elementary to intermediate course.
    /// Picked by hand, because the dictionary's common words include many that learners do not need.
    /// </summary>
    public static class EverydayWords
    {
        public static List<BeginnerWord> Parse(string text) => text.TrimStart('\uFEFF').Split('\n')
            .Select(line => line.TrimEnd('\r').Split('\t'))
            .Where(fields => fields.Length >= 3)
            .Select(fields => new BeginnerWord("", fields[0], fields[1], Hangul.Of(fields[0]), fields[2]))
            .ToList();
    }

    /// <summary>What the player has done in the first-steps lessons, kept in PlayerPrefs.</summary>
    public static class LearnProgress
    {
        private const string KnownKey = "learn.known";
        private const string WinsKey = "learn.wins";

        private static string Key(string lesson, string set) => "learn." + lesson + "." + set;

        /// <summary>Best result for one set, 0 (not finished yet) to 3.</summary>
        public static int Stars(string lesson, string set) => PlayerPrefs.GetInt(Key(lesson, set), 0);

        public static void Finish(string lesson, string set, int stars)
        {
            if (stars > Stars(lesson, set))
                PlayerPrefs.SetInt(Key(lesson, set), stars);
            PlayerPrefs.Save();
        }

        private static HashSet<string> Known => new(PlayerPrefs.GetString(KnownKey, "").Split('\n'), StringComparer.Ordinal);

        /// <summary>Whether the player has already spelled this word without help.</summary>
        public static bool Knows(BeginnerWord word) => Known.Contains(word.Key);

        public static void Learn(BeginnerWord word)
        {
            var known = Known;
            if (known.Add(word.Key))
                PlayerPrefs.SetString(KnownKey, string.Join("\n", known.Where(entry => entry.Length > 0)));
        }

        public static int Wins => PlayerPrefs.GetInt(WinsKey, 0);

        public static void Win()
        {
            PlayerPrefs.SetInt(WinsKey, Wins + 1);
            PlayerPrefs.Save();
        }
    }
}

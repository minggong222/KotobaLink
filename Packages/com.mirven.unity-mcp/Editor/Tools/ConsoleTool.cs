using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;

namespace Mirven.UnityMcp
{
    /// <summary>Reads the Console window through the internal LogEntries API.</summary>
    static class ConsoleTool
    {
        const int ErrorBits = 1 | 2 | 16 | 64 | 256 | 2048 | 131072 | 1048576 | 2097152 | 4194304;
        const int WarningBits = 128 | 512 | 4096;
        const int CompileErrorBit = 2048;

        static readonly Type Entries = Type.GetType("UnityEditor.LogEntries, UnityEditor");
        static readonly Type Entry = Type.GetType("UnityEditor.LogEntry, UnityEditor");
        const BindingFlags S = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        const BindingFlags I = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        public static void Register(List<Tool> t)
        {
            t.Add(new Tool
            {
                Name = "console",
                Title = "Read console",
                Description = "Recent Console entries, newest last. Defaults to errors and warnings. Use after compile, play or any failure.",
                ReadOnly = true,
                Input = new Schema()
                    .Enum("level", "Which entries to return (default 'warning' = errors and warnings).", new[] { "error", "warning", "all" })
                    .Int("limit", "Max entries (default 30).")
                    .Str("contains", "Only entries whose message contains this text.")
                    .Bool("include_stack", "Include stack traces (default false: first line only).")
                    .Bool("clear", "Clear the console after reading."),
                Run = Read,
            });
        }

        public struct Line
        {
            public string Kind;
            public string Message;
            public string File;
            public int Number;
            public int Mode;
        }

        public static int Count(out int errors, out int warnings, out int logs)
        {
            errors = warnings = logs = 0;
            var m = Entries?.GetMethod("GetCountsByType", S);
            if (m == null) return 0;
            var a = new object[] { 0, 0, 0 };
            m.Invoke(null, a);
            errors = (int)a[0];
            warnings = (int)a[1];
            logs = (int)a[2];
            return errors + warnings + logs;
        }

        public static List<Line> Lines()
        {
            var list = new List<Line>();
            if (Entries == null || Entry == null) return list;
            var flagsProp = Entries.GetProperty("consoleFlags", S);
            var start = Entries.GetMethod("StartGettingEntries", S);
            var get = Entries.GetMethod("GetEntryInternal", S);
            var end = Entries.GetMethod("EndGettingEntries", S);
            if (start == null || get == null || end == null) return list;

            var fMessage = Entry.GetField("message", I);
            var fFile = Entry.GetField("file", I);
            var fLine = Entry.GetField("line", I);
            var fMode = Entry.GetField("mode", I);

            var saved = flagsProp != null ? (int)flagsProp.GetValue(null) : 0;
            try
            {
                // Show every level, uncollapsed, so indexes cover everything.
                if (flagsProp != null) flagsProp.SetValue(null, (saved | 128 | 256 | 512) & ~1);
                var count = (int)start.Invoke(null, null);
                var entry = Activator.CreateInstance(Entry);
                for (var i = 0; i < count; i++)
                {
                    if (!(bool)get.Invoke(null, new[] { i, entry })) continue;
                    var mode = (int)fMode.GetValue(entry);
                    list.Add(new Line
                    {
                        Kind = (mode & ErrorBits) != 0 ? "error" : (mode & WarningBits) != 0 ? "warning" : "log",
                        Message = (string)fMessage.GetValue(entry) ?? "",
                        File = fFile != null ? (string)fFile.GetValue(entry) : null,
                        Number = fLine != null ? (int)fLine.GetValue(entry) : 0,
                        Mode = mode,
                    });
                }
            }
            finally
            {
                end.Invoke(null, null);
                if (flagsProp != null) flagsProp.SetValue(null, saved);
            }
            return list;
        }

        public static List<Line> CompileErrors() => Lines().Where(l => (l.Mode & CompileErrorBit) != 0).ToList();

        public static string Format(Line l, bool stack)
        {
            var msg = l.Message.TrimEnd();
            if (!stack)
            {
                var nl = msg.IndexOf('\n');
                if (nl >= 0) msg = msg.Substring(0, nl).TrimEnd();
            }
            var tag = l.Kind == "error" ? "[E] " : l.Kind == "warning" ? "[W] " : "[L] ";
            var where = !string.IsNullOrEmpty(l.File) && l.Number > 0 && !msg.Contains(l.File) ? "  (" + l.File + ":" + l.Number + ")" : "";
            return tag + msg + where;
        }

        static object Read(Args a)
        {
            var level = a.Str("level", "warning");
            var limit = Math.Max(1, a.Int("limit", 30));
            var contains = a.Str("contains");
            var stack = a.Bool("include_stack");

            var all = Lines();
            var picked = all.Where(l =>
                    level == "all" || l.Kind == "error" || level == "warning" && l.Kind == "warning")
                .Where(l => string.IsNullOrEmpty(contains) || l.Message.IndexOf(contains, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();

            Count(out var e, out var w, out var lg);
            var sb = new StringBuilder();
            sb.Append("Console: ").Append(e).Append(" errors, ").Append(w).Append(" warnings, ").Append(lg).Append(" logs.");
            if (picked.Count > limit) sb.Append(" Showing last ").Append(limit).Append(" of ").Append(picked.Count).Append(" matching.");
            sb.Append('\n');
            foreach (var l in picked.Skip(Math.Max(0, picked.Count - limit))) sb.Append(Format(l, stack)).Append('\n');
            if (picked.Count == 0) sb.Append("(nothing matching)\n");

            if (a.Bool("clear")) Entries?.GetMethod("Clear", S)?.Invoke(null, null);
            return sb.ToString().TrimEnd();
        }
    }
}

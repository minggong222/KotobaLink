using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Mirven.UnityMcp
{
    /// <summary>One MCP tool. Exactly one of Run / RunAsync is set. Both are called on the main thread.</summary>
    public sealed class Tool
    {
        public string Name;
        public string Title;
        public string Description;
        public Schema Input = new Schema();
        public bool ReadOnly;
        public bool Destructive;
        public Func<Args, object> Run;
        public Action<Args, Action<ToolResult>> RunAsync;

        public Dictionary<string, object> Describe() => new Dictionary<string, object>
        {
            ["name"] = Name,
            ["title"] = Title,
            ["description"] = Description,
            ["inputSchema"] = Input.Build(),
            ["annotations"] = new Dictionary<string, object>
            {
                ["title"] = Title,
                ["readOnlyHint"] = ReadOnly,
                ["destructiveHint"] = Destructive,
                ["idempotentHint"] = ReadOnly,
                ["openWorldHint"] = false,
            },
        };
    }

    /// <summary>The content of a tools/call result.</summary>
    public sealed class ToolResult
    {
        public readonly List<object> Content = new List<object>();
        public bool IsError;

        public static ToolResult Text(string text, bool error = false)
        {
            var r = new ToolResult { IsError = error };
            r.AddText(text);
            return r;
        }

        public static ToolResult Error(string text) => Text(text, true);

        public static ToolResult From(object value)
        {
            if (value is ToolResult r) return r;
            if (value is string s) return Text(s);
            return Text(Json.Write(value));
        }

        public ToolResult AddText(string text)
        {
            Content.Add(new Dictionary<string, object> { ["type"] = "text", ["text"] = text });
            return this;
        }

        public ToolResult AddImage(byte[] png)
        {
            Content.Add(new Dictionary<string, object>
            {
                ["type"] = "image",
                ["data"] = Convert.ToBase64String(png),
                ["mimeType"] = "image/png",
            });
            return this;
        }

        public Dictionary<string, object> ToJson() => new Dictionary<string, object>
        {
            ["content"] = Content,
            ["isError"] = IsError,
        };
    }

    /// <summary>Thrown by tools for a problem the caller can fix; reported as a tool error, not a protocol error.</summary>
    public sealed class ToolException : Exception
    {
        public ToolException(string message) : base(message) { }
    }

    /// <summary>Typed access to tool arguments.</summary>
    public sealed class Args
    {
        readonly Dictionary<string, object> d;

        public Args(Dictionary<string, object> values) { d = values ?? new Dictionary<string, object>(); }

        public bool Has(string key) => d.TryGetValue(key, out var v) && v != null;
        public object Raw(string key) => d.TryGetValue(key, out var v) ? v : null;
        public IEnumerable<string> Keys => d.Keys;

        public string Str(string key, string fallback = null)
        {
            if (!d.TryGetValue(key, out var v) || v == null) return fallback;
            return v is double n ? n.ToString(CultureInfo.InvariantCulture) : v.ToString();
        }

        public string Need(string key)
        {
            var s = Str(key);
            if (string.IsNullOrEmpty(s)) throw new ToolException("Missing argument '" + key + "'.");
            return s;
        }

        public int Int(string key, int fallback = 0)
        {
            var v = Raw(key);
            if (v is double n) return (int)n;
            if (v is string s && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return i;
            return fallback;
        }

        public float Float(string key, float fallback = 0)
        {
            var v = Raw(key);
            if (v is double n) return (float)n;
            if (v is string s && float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) return f;
            return fallback;
        }

        public bool Bool(string key, bool fallback = false)
        {
            var v = Raw(key);
            if (v is bool b) return b;
            if (v is string s && bool.TryParse(s, out var p)) return p;
            return fallback;
        }

        public Vector3? Vec3(string key) => Has(key) ? Values.ToVector3(Raw(key)) : (Vector3?)null;

        public List<string> List(string key)
        {
            var v = Raw(key);
            var l = new List<string>();
            if (v is List<object> items) foreach (var x in items) { if (x != null) l.Add(x.ToString()); }
            else if (v is string s && s.Length > 0) l.AddRange(s.Split(','));
            return l;
        }

        public Dictionary<string, object> Obj(string key) => Raw(key) as Dictionary<string, object>;
    }

    /// <summary>Builds a JSON Schema object for a tool's input.</summary>
    public sealed class Schema
    {
        readonly Dictionary<string, object> props = new Dictionary<string, object>();
        readonly List<object> required = new List<object>();

        Schema Add(string name, Dictionary<string, object> p, string description, bool need)
        {
            p["description"] = description;
            props[name] = p;
            if (need) required.Add(name);
            return this;
        }

        public Schema Str(string name, string description, bool need = false) =>
            Add(name, new Dictionary<string, object> { ["type"] = "string" }, description, need);

        public Schema Enum(string name, string description, string[] values, bool need = false) =>
            Add(name, new Dictionary<string, object> { ["type"] = "string", ["enum"] = values }, description, need);

        public Schema Int(string name, string description, bool need = false) =>
            Add(name, new Dictionary<string, object> { ["type"] = "integer" }, description, need);

        public Schema Num(string name, string description, bool need = false) =>
            Add(name, new Dictionary<string, object> { ["type"] = "number" }, description, need);

        public Schema Bool(string name, string description, bool need = false) =>
            Add(name, new Dictionary<string, object> { ["type"] = "boolean" }, description, need);

        public Schema Vec3(string name, string description) =>
            Add(name, new Dictionary<string, object>
            {
                ["type"] = "array",
                ["items"] = new Dictionary<string, object> { ["type"] = "number" },
                ["minItems"] = 3,
                ["maxItems"] = 3,
            }, description, false);

        public Schema Strings(string name, string description, bool need = false) =>
            Add(name, new Dictionary<string, object>
            {
                ["type"] = "array",
                ["items"] = new Dictionary<string, object> { ["type"] = "string" },
            }, description, need);

        public Schema Any(string name, string description, bool need = false) =>
            Add(name, new Dictionary<string, object>(), description, need);

        public Schema Map(string name, string description, bool need = false) =>
            Add(name, new Dictionary<string, object> { ["type"] = "object" }, description, need);

        public Dictionary<string, object> Build()
        {
            var s = new Dictionary<string, object> { ["type"] = "object", ["properties"] = props };
            if (required.Count > 0) s["required"] = required;
            return s;
        }
    }
}

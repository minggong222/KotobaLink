using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Mirven.UnityMcp
{
    [Serializable]
    public class McpSettings
    {
        public bool enabled = true;
        public int port = 8765;
        public bool readOnly;

        const string FilePath = "UserSettings/UnityMcp.json";

        public static McpSettings Load()
        {
            var s = new McpSettings();
            try { if (File.Exists(FilePath)) JsonUtility.FromJsonOverwrite(File.ReadAllText(FilePath), s); }
            catch (Exception e) { Debug.LogWarning("[Unity MCP] Ignoring unreadable " + FilePath + ": " + e.Message); }
            return s;
        }

        public void Save()
        {
            Directory.CreateDirectory("UserSettings");
            File.WriteAllText(FilePath, JsonUtility.ToJson(this, true));
        }
    }

    public sealed class CallRecord
    {
        public DateTime Time;
        public string Tool;
        public long Ms;
        public bool Ok;
        public string Note;
    }

    /// <summary>
    /// MCP server (Streamable HTTP, JSON-RPC 2.0) running inside the editor.
    /// A background thread accepts connections; every request is handled on the main thread.
    /// </summary>
    [InitializeOnLoad]
    public static class McpServer
    {
        public const string Version = "0.1.0";
        static readonly string[] Protocols = { "2025-06-18", "2025-03-26", "2024-11-05" };

        const string Instructions =
            "Unity MCP controls the open Unity Editor. Tips: edit C# files with your own file tools, then call `compile` " +
            "to get errors with file:line (Unity reloads scripts for a few seconds after a successful compile; retry if a call is refused). " +
            "Address objects by scene path like 'Environment/Ground' or by instance id. Call `hierarchy` before guessing names, " +
            "`inspect` before `set_property`, and `screenshot` to see the result. Every change is one undo step.";

        sealed class Job
        {
            public HttpListenerContext Ctx;
            public string Body;
            public bool Replied;
        }

        public static McpSettings Settings { get; private set; }
        public static string Status { get; private set; } = "Stopped";
        public static bool Running => listener != null;
        public static int Port { get; private set; }
        public static string Url => "http://127.0.0.1:" + Port + "/mcp";
        public static IReadOnlyList<Tool> Tools => tools;
        public static event Action Changed;

        static readonly List<CallRecord> recent = new List<CallRecord>();
        public static List<CallRecord> Recent { get { lock (recent) return recent.ToList(); } }

        static readonly ConcurrentQueue<Job> queue = new ConcurrentQueue<Job>();
        static readonly HashSet<Job> waiting = new HashSet<Job>();
        static Job current;
        static bool wrote;
        static List<Tool> tools;
        static Dictionary<string, Tool> byName;
        static HttpListener listener;
        static Thread thread;

        static McpServer()
        {
            tools = ToolRegistry.Build();
            byName = tools.ToDictionary(t => t.Name);
            Settings = McpSettings.Load();
            EditorApplication.update += Pump;
            AssemblyReloadEvents.beforeAssemblyReload += BeforeReload;
            EditorApplication.quitting += Stop;
            // Batch mode (CI, headless servers) defers the reload after a compile until the next import,
            // which then lands in the middle of an unrelated call. Load new code right away instead.
            if (Application.isBatchMode)
            {
                var failed = false;
                CompilationPipeline.compilationStarted += _ => failed = false;
                CompilationPipeline.assemblyCompilationFinished += (_, m) => failed |= m.Any(x => x.type == CompilerMessageType.Error);
                CompilationPipeline.compilationFinished += _ =>
                {
                    if (!failed) EditorUtility.RequestScriptReload();
                };
            }
            if (Settings.enabled) Start();
        }

        public static void Apply(McpSettings s)
        {
            Settings = s;
            s.Save();
            Stop();
            if (s.enabled) Start();
            Changed?.Invoke();
        }

        public static void Start()
        {
            if (listener != null) return;
            Port = Settings.port;
            var env = Environment.GetEnvironmentVariable("UNITY_MCP_PORT");
            if (int.TryParse(env, out var p) && p > 0) Port = p;

            var l = new HttpListener();
            l.Prefixes.Add("http://127.0.0.1:" + Port + "/");
            l.Prefixes.Add("http://localhost:" + Port + "/");
            try
            {
                l.Start();
            }
            catch (Exception e)
            {
                Status = "Port " + Port + " unavailable: " + e.Message;
                Debug.LogWarning("[Unity MCP] Could not listen on port " + Port + " (" + e.Message + "). Change the port in Window > Unity MCP.");
                Changed?.Invoke();
                return;
            }
            listener = l;
            thread = new Thread(() => Listen(l)) { IsBackground = true, Name = "Unity MCP" };
            thread.Start();
            Status = "Listening on " + Url;
            if (!SessionState.GetBool("UnityMcp.Announced", false))
            {
                SessionState.SetBool("UnityMcp.Announced", true);
                Debug.Log("[Unity MCP] Listening on " + Url + (Settings.readOnly ? " (read-only)" : ""));
            }
            Changed?.Invoke();
        }

        public static void Stop()
        {
            var l = listener;
            listener = null;
            if (l != null)
            {
                try { l.Close(); } catch { }
            }
            thread = null;
            Status = "Stopped";
            Changed?.Invoke();
        }

        static void BeforeReload()
        {
            // Answer every open request before closing the listener: closing it first would send them empty 200s.
            const string msg = "Unity is reloading scripts; retry in a few seconds.";
            if (current != null) Fail(current, msg);
            while (queue.TryDequeue(out var job)) Fail(job, msg);
            foreach (var job in waiting.ToList()) Fail(job, msg);
            waiting.Clear();
            Stop();
        }

        static void Fail(Job job, string message)
        {
            try
            {
                var msg = Json.Parse(job.Body);
                if (msg is Dictionary<string, object> d && d.ContainsKey("id"))
                    Write(job, 200, Response(d["id"], ToolResult.Error(message).ToJson()));
                else Write(job, 503, null);
            }
            catch { Write(job, 503, null); }
        }

        // ---- network thread ----

        static void Listen(HttpListener l)
        {
            while (l.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = l.GetContext(); }
                catch { return; }
                ThreadPool.QueueUserWorkItem(_ => Accept(ctx));
            }
        }

        static void Accept(HttpListenerContext ctx)
        {
            var job = new Job { Ctx = ctx };
            try
            {
                var req = ctx.Request;
                var origin = req.Headers["Origin"];
                if (!string.IsNullOrEmpty(origin) && !LocalOrigin(origin)) { Write(job, 403, null); return; }
                var path = req.Url.AbsolutePath.TrimEnd('/');
                if (path != "/mcp" && path != "") { Write(job, 404, null); return; }

                switch (req.HttpMethod)
                {
                    case "POST":
                        using (var r = new StreamReader(req.InputStream, Encoding.UTF8)) job.Body = r.ReadToEnd();
                        queue.Enqueue(job);
                        return;
                    case "DELETE":
                        Write(job, 200, null);
                        return;
                    case "GET":
                        // No server-initiated messages, so no SSE stream.
                        ctx.Response.AddHeader("Allow", "POST, DELETE");
                        Write(job, 405, null);
                        return;
                    default:
                        Write(job, 405, null);
                        return;
                }
            }
            catch
            {
                Write(job, 500, null);
            }
        }

        static bool LocalOrigin(string origin)
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var u)) return false;
            return u.Host == "localhost" || u.Host == "127.0.0.1" || u.Host == "[::1]" || u.Host == "::1";
        }

        static void Write(Job job, int status, object body, string session = null)
        {
            if (job.Replied) return;
            job.Replied = true;
            try
            {
                var res = job.Ctx.Response;
                res.StatusCode = status;
                if (session != null) res.AddHeader("Mcp-Session-Id", session);
                if (body != null)
                {
                    var bytes = Encoding.UTF8.GetBytes(Json.Write(body));
                    res.ContentType = "application/json";
                    res.ContentLength64 = bytes.Length;
                    res.OutputStream.Write(bytes, 0, bytes.Length);
                }
                else res.ContentLength64 = 0;
                res.Close();
            }
            catch
            {
                try { job.Ctx.Response.Abort(); } catch { }
            }
        }

        // ---- main thread ----

        static void Pump()
        {
            var budget = 32;
            while (budget-- > 0 && queue.TryDequeue(out var job))
            {
                current = job;
                try { Handle(job); }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    Write(job, 500, null);
                }
                finally { current = null; }
                // Unity marks scenes dirty at the end of the frame. Run the next call in a new frame, or a
                // 'save' right after a change would save first and leave the scene dirty.
                if (wrote) { wrote = false; break; }
            }
        }

        static void Handle(Job job)
        {
            object parsed;
            try { parsed = Json.Parse(job.Body); }
            catch (FormatException e)
            {
                Write(job, 400, Error(null, -32700, "Parse error: " + e.Message));
                return;
            }

            var messages = parsed is List<object> batch ? batch : new List<object> { parsed };
            var batched = parsed is List<object>;
            if (batched && messages.Count == 0)
            {
                Write(job, 400, Error(null, -32600, "Empty batch."));
                return;
            }

            var results = new object[messages.Count];
            var pending = 0;
            string session = null;
            var sync = true;

            void Finish()
            {
                waiting.Remove(job);
                var replies = results.Where(r => r != null).ToList();
                if (replies.Count == 0) Write(job, 202, null);
                else Write(job, 200, batched ? (object)replies : replies[0], session);
            }

            for (var i = 0; i < messages.Count; i++)
            {
                var index = i;
                if (!(messages[i] is Dictionary<string, object> msg) || !msg.ContainsKey("method"))
                {
                    // A response from the client (we never send requests) or garbage.
                    if (!(messages[i] is Dictionary<string, object> m2) || !m2.ContainsKey("result") && !m2.ContainsKey("error"))
                        results[i] = Error(null, -32600, "Invalid request.");
                    continue;
                }
                var method = msg["method"] as string;
                var hasId = msg.ContainsKey("id");
                var id = hasId ? msg["id"] : null;
                var prms = msg.TryGetValue("params", out var pv) ? pv as Dictionary<string, object> : null;
                if (!hasId) continue; // notification

                if (method == "initialize") session = Guid.NewGuid().ToString("N");
                pending++;
                Dispatch(method, prms, res =>
                {
                    results[index] = res is RpcError err ? Error(id, err.Code, err.Message) : Response(id, res);
                    if (--pending == 0 && !sync) Finish();
                });
            }

            sync = false;
            if (pending == 0) Finish();
            else waiting.Add(job);
        }

        sealed class RpcError
        {
            public int Code;
            public string Message;
        }

        static void Dispatch(string method, Dictionary<string, object> prms, Action<object> done)
        {
            switch (method)
            {
                case "initialize":
                {
                    var asked = prms != null && prms.TryGetValue("protocolVersion", out var v) ? v as string : null;
                    done(new Dictionary<string, object>
                    {
                        ["protocolVersion"] = Protocols.Contains(asked) ? asked : Protocols[0],
                        ["capabilities"] = new Dictionary<string, object>
                        {
                            ["tools"] = new Dictionary<string, object> { ["listChanged"] = false },
                        },
                        ["serverInfo"] = new Dictionary<string, object>
                        {
                            ["name"] = "unity-mcp",
                            ["title"] = "Unity MCP",
                            ["version"] = Version,
                        },
                        ["instructions"] = Instructions,
                    });
                    return;
                }
                case "ping":
                    done(new Dictionary<string, object>());
                    return;
                case "tools/list":
                    done(new Dictionary<string, object>
                    {
                        ["tools"] = tools.Where(t => t.ReadOnly || !Settings.readOnly).Select(t => (object)t.Describe()).ToList(),
                    });
                    return;
                case "resources/list":
                    done(new Dictionary<string, object> { ["resources"] = new List<object>() });
                    return;
                case "resources/templates/list":
                    done(new Dictionary<string, object> { ["resourceTemplates"] = new List<object>() });
                    return;
                case "prompts/list":
                    done(new Dictionary<string, object> { ["prompts"] = new List<object>() });
                    return;
                case "tools/call":
                    Call(prms, done);
                    return;
                default:
                    done(new RpcError { Code = -32601, Message = "Method not found: " + method });
                    return;
            }
        }

        static void Call(Dictionary<string, object> prms, Action<object> done)
        {
            var name = prms != null && prms.TryGetValue("name", out var n) ? n as string : null;
            if (name == null || !byName.TryGetValue(name, out var tool))
            {
                done(new RpcError { Code = -32602, Message = "Unknown tool: " + name });
                return;
            }
            if (Settings.readOnly && !tool.ReadOnly)
            {
                done(ToolResult.Error("Unity MCP is in read-only mode; '" + name + "' changes the project. Turn it off in Window > Unity MCP.").ToJson());
                return;
            }

            var args = new Args(prms.TryGetValue("arguments", out var a) ? a as Dictionary<string, object> : null);
            if (!tool.ReadOnly) wrote = true;
            var watch = Stopwatch.StartNew();
            var finished = false;

            void Complete(ToolResult r)
            {
                if (finished) return;
                finished = true;
                Record(name, watch.ElapsedMilliseconds, r);
                done(r.ToJson());
            }

            try
            {
                if (tool.RunAsync != null) tool.RunAsync(args, Complete);
                else Complete(ToolResult.From(tool.Run(args)));
            }
            catch (ToolException e)
            {
                Complete(ToolResult.Error(e.Message));
            }
            catch (Exception e)
            {
                Complete(ToolResult.Error(e.GetType().Name + ": " + e.Message));
            }
        }

        static void Record(string tool, long ms, ToolResult r)
        {
            var first = r.Content.Count > 0 && r.Content[0] is Dictionary<string, object> c && c.TryGetValue("text", out var t) ? t as string : "image";
            first = first ?? "";
            var line = first.Split('\n')[0];
            lock (recent)
            {
                recent.Insert(0, new CallRecord { Time = DateTime.Now, Tool = tool, Ms = ms, Ok = !r.IsError, Note = line.Length > 120 ? line.Substring(0, 120) + "…" : line });
                if (recent.Count > 50) recent.RemoveAt(recent.Count - 1);
            }
            Changed?.Invoke();
        }

        static Dictionary<string, object> Response(object id, object result) => new Dictionary<string, object>
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["result"] = result,
        };

        static Dictionary<string, object> Error(object id, int code, string message) => new Dictionary<string, object>
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["error"] = new Dictionary<string, object> { ["code"] = code, ["message"] = message },
        };
    }
}

using System;
using System.Collections.Generic;
#if UNITY_MCP_TESTS
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;
using UnityEngine.SceneManagement;
#endif

namespace Mirven.UnityMcp
{
    /// <summary>Runs EditMode tests through the Test Framework package, when it is installed.</summary>
    static class TestTool
    {
        public static void Register(List<Tool> t)
        {
#if UNITY_MCP_TESTS
            t.Add(new Tool
            {
                Name = "run_tests",
                Title = "Run tests",
                Description = "Run EditMode tests and wait for the result. Returns pass/fail counts and each failure's message.",
                Input = new Schema()
                    .Str("filter", "Only tests whose full name matches this regex, e.g. 'Inventory'.")
                    .Int("timeout_s", "Give up waiting after this many seconds (default 300)."),
                RunAsync = Run,
            });
#endif
        }

#if UNITY_MCP_TESTS
        static void Run(Args a, Action<ToolResult> done)
        {
            // The Test Runner asks "save modified scenes?" in a modal dialog, which would hang the call.
            var dirty = Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt).Where(s => s.isDirty).ToList();
            if (dirty.Count > 0)
                throw new ToolException("Unsaved changes in " + string.Join(", ", dirty.Select(s => string.IsNullOrEmpty(s.path) ? "(untitled)" : s.path)) +
                                        ". Save them first (scene action 'save') or discard them (scene action 'open' with discard), then run tests.");
            var api = ScriptableObject.CreateInstance<TestRunnerApi>();
            var timeout = Math.Max(5, a.Int("timeout_s", 300));
            var t0 = EditorApplication.timeSinceStartup;
            Callbacks cb = null;
            EditorApplication.CallbackFunction tick = null;
            tick = () =>
            {
                if (cb.Done) EditorApplication.update -= tick;
                else if (EditorApplication.timeSinceStartup - t0 > timeout)
                    cb.Finish(ToolResult.Error("Tests did not finish within " + timeout + " s. Check the console for what stopped them."));
            };
            cb = new Callbacks(api, done);
            api.RegisterCallbacks(cb);
            EditorApplication.update += tick;
            var filter = new Filter { testMode = TestMode.EditMode };
            if (a.Has("filter")) filter.groupNames = new[] { a.Str("filter") };
            api.Execute(new ExecutionSettings(filter));
        }

        sealed class Callbacks : ICallbacks
        {
            readonly TestRunnerApi api;
            readonly Action<ToolResult> done;

            public Callbacks(TestRunnerApi api, Action<ToolResult> done)
            {
                this.api = api;
                this.done = done;
            }

            public void RunStarted(ITestAdaptor testsToRun) { }
            public void TestStarted(ITestAdaptor test) { }
            public void TestFinished(ITestResultAdaptor result) { }

            public bool Done { get; private set; }

            public void Finish(ToolResult r)
            {
                if (Done) return;
                Done = true;
                api.UnregisterCallbacks(this);
                done(r);
            }

            public void RunFinished(ITestResultAdaptor result)
            {
                var failures = new List<ITestResultAdaptor>();
                Collect(result, failures);
                var sb = new StringBuilder();
                sb.Append(result.PassCount).Append(" passed, ").Append(result.FailCount).Append(" failed, ")
                  .Append(result.SkipCount).Append(" skipped (").Append(Values.F((float)Math.Round(result.Duration, 1))).Append(" s).\n");
                foreach (var f in failures.Take(30))
                {
                    sb.Append("FAIL ").Append(f.FullName).Append('\n');
                    if (!string.IsNullOrEmpty(f.Message)) sb.Append("  ").Append(f.Message.Trim().Replace("\r\n", "\n").Replace("\n", "\n  ")).Append('\n');
                    var at = FirstFrame(f.StackTrace);
                    if (at != null) sb.Append("  at ").Append(at).Append('\n');
                }
                if (result.PassCount + result.FailCount + result.SkipCount == 0) sb.Append("No tests matched.");
                var r = result.FailCount > 0 ? ToolResult.Error(sb.ToString().TrimEnd()) : ToolResult.Text(sb.ToString().TrimEnd());

                // The runner reopens the user's scenes a few frames after RunFinished. Answering earlier lets the
                // next call edit a scene that is about to be replaced, and the edit is lost.
                var quietFrom = EditorApplication.timeSinceStartup;
                UnityEditor.SceneManagement.EditorSceneManager.SceneOpenedCallback opened = (s, m) => quietFrom = EditorApplication.timeSinceStartup;
                EditorApplication.CallbackFunction settle = null;
                settle = () =>
                {
                    if (EditorApplication.isUpdating || EditorApplication.timeSinceStartup - quietFrom < 0.5) return;
                    EditorApplication.update -= settle;
                    UnityEditor.SceneManagement.EditorSceneManager.sceneOpened -= opened;
                    Finish(r);
                };
                UnityEditor.SceneManagement.EditorSceneManager.sceneOpened += opened;
                EditorApplication.update += settle;
            }

            static void Collect(ITestResultAdaptor r, List<ITestResultAdaptor> into)
            {
                if (!r.HasChildren)
                {
                    if (r.TestStatus == TestStatus.Failed) into.Add(r);
                    return;
                }
                foreach (var c in r.Children) Collect(c, into);
            }

            static string FirstFrame(string stack)
            {
                if (string.IsNullOrEmpty(stack)) return null;
                var line = stack.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Contains("(at Assets/") || l.Contains(".cs:"));
                if (line == null) return null;
                if (line.StartsWith("at ")) line = line.Substring(3);
                // "Foo () [0x0000b] in C:\Project\Assets\FooTests.cs:18" -> "Foo () in Assets/FooTests.cs:18"
                var root = System.IO.Path.GetDirectoryName(Application.dataPath).Replace('\\', '/') + "/";
                line = Regex.Replace(line.Replace('\\', '/'), @" \[0x[0-9a-f]+\] in ", " in ");
                return line.Replace(root, "");
            }
        }
#endif
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Mirven.UnityMcp
{
    static class EditorTools
    {
        public static void Register(List<Tool> t)
        {
            t.Add(new Tool
            {
                Name = "editor_state",
                Title = "Editor state",
                Description = "Unity version, project, render pipeline, play/compile state, open scenes, selection and console counts. Call this first.",
                ReadOnly = true,
                Run = State,
            });

            t.Add(new Tool
            {
                Name = "compile",
                Title = "Compile scripts",
                Description = "Import changed files and compile. Waits for the result and returns compiler errors and warnings with file(line,col). " +
                              "Call after editing any .cs file.",
                Input = new Schema()
                    .Bool("force", "Recompile even if no file changed.")
                    .Int("timeout_s", "Give up waiting after this many seconds (default 180)."),
                RunAsync = Compile,
            });

            t.Add(new Tool
            {
                Name = "play",
                Title = "Play mode",
                Description = "Enter, exit, pause, resume or step play mode. Entering may reload scripts; check console afterwards.",
                Input = new Schema().Enum("action", "What to do.", new[] { "enter", "exit", "pause", "resume", "step" }, true),
                Run = Play,
            });

            t.Add(new Tool
            {
                Name = "menu",
                Title = "Run menu item",
                Description = "Run any editor menu item by path, e.g. 'GameObject/Align With View' or 'Assets/Reimport All'.",
                Input = new Schema().Str("path", "Menu path.", true),
                Run = a =>
                {
                    var path = a.Need("path");
                    if (!EditorApplication.ExecuteMenuItem(path)) throw new ToolException("No menu item '" + path + "' (or it is disabled right now).");
                    return "Ran '" + path + "'.";
                },
            });

            t.Add(new Tool
            {
                Name = "undo",
                Title = "Undo / redo",
                Description = "Undo (or redo) the last changes. Every Unity MCP write is one undo step.",
                Input = new Schema().Int("steps", "How many steps (default 1).").Bool("redo", "Redo instead of undo."),
                Run = a =>
                {
                    var steps = Math.Max(1, a.Int("steps", 1));
                    var redo = a.Bool("redo");
                    for (var i = 0; i < steps; i++)
                    {
                        if (redo) Undo.PerformRedo(); else Undo.PerformUndo();
                    }
                    return (redo ? "Redid " : "Undid ") + steps + " step(s).";
                },
            });

            t.Add(new Tool
            {
                Name = "select",
                Title = "Select objects",
                Description = "Select GameObjects or assets in the editor (and optionally frame them in the Scene view), so the user sees what you mean.",
                ReadOnly = true,
                Input = new Schema()
                    .Strings("targets", "Scene paths, instance ids or asset paths. Empty clears the selection.")
                    .Bool("frame", "Frame the selection in the Scene view."),
                Run = a =>
                {
                    var list = new List<UnityEngine.Object>();
                    foreach (var s in a.List("targets"))
                    {
                        if (s.StartsWith("Assets/") || s.StartsWith("Packages/"))
                        {
                            var asset = AssetDatabase.LoadMainAssetAtPath(s);
                            if (asset == null) throw new ToolException("No asset at '" + s + "'.");
                            list.Add(asset);
                        }
                        else list.Add(Values.Find(s));
                    }
                    Selection.objects = list.ToArray();
                    if (a.Bool("frame") && SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.FrameSelected();
                    return list.Count == 0 ? "Selection cleared." : "Selected " + string.Join(", ", list.Select(Values.Reference)) + ".";
                },
            });
        }

        static object State(Args a)
        {
            var sb = new StringBuilder();
            var rp = GraphicsSettings.currentRenderPipeline;
            sb.Append("Unity ").Append(Application.unityVersion)
              .Append(" | project ").Append(Application.productName)
              .Append(" (").Append(System.IO.Path.GetDirectoryName(Application.dataPath)?.Replace('\\', '/')).Append(")\n");
            sb.Append("Render pipeline: ").Append(rp == null ? "Built-in" : rp.GetType().Name + " (" + rp.name + ")")
              .Append(" | build target ").Append(EditorUserBuildSettings.activeBuildTarget)
              .Append(" | color space ").Append(PlayerSettings.colorSpace).Append('\n');
            sb.Append("State: ")
              .Append(EditorApplication.isPlaying ? (EditorApplication.isPaused ? "playing (paused)" : "playing") : "edit mode")
              .Append(EditorApplication.isCompiling ? ", compiling" : "")
              .Append(EditorApplication.isUpdating ? ", importing" : "")
              .Append(Application.isBatchMode ? ", batch mode" : "").Append('\n');

            sb.Append("Scenes:");
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                sb.Append(i == 0 ? " " : ", ").Append(string.IsNullOrEmpty(s.path) ? "(untitled)" : s.path)
                  .Append(s.isDirty ? " *unsaved*" : "")
                  .Append(s == SceneManager.GetActiveScene() && SceneManager.sceneCount > 1 ? " [active]" : "")
                  .Append(" (").Append(s.rootCount).Append(" roots)");
            }
            sb.Append('\n');

            var sel = Selection.objects;
            sb.Append("Selection: ").Append(sel.Length == 0 ? "none" : string.Join(", ", sel.Take(10).Select(Values.Reference))).Append('\n');
            ConsoleTool.Count(out var e, out var w, out var l);
            sb.Append("Console: ").Append(e).Append(" errors, ").Append(w).Append(" warnings, ").Append(l).Append(" logs");
            var compileErrors = ConsoleTool.CompileErrors().Count(x => x.Kind == "error");
            if (compileErrors > 0) sb.Append(" — ").Append(compileErrors).Append(" COMPILE ERRORS (call compile or console)");
            sb.Append('\n');
            sb.Append("Unity MCP ").Append(McpServer.Version).Append(McpServer.Settings.readOnly ? " (read-only)" : "");
            return sb.ToString();
        }

        static void Compile(Args a, Action<ToolResult> done)
        {
            if (EditorApplication.isPlaying) throw new ToolException("Exit play mode before compiling.");
            var timeout = Math.Max(5, a.Int("timeout_s", 180));
            var messages = new List<CompilerMessage>();
            var started = false;
            var t0 = EditorApplication.timeSinceStartup;
            var before = ConsoleTool.Lines().Count;
            Action<object> onStart = null, onFinish = null;
            Action<string, CompilerMessage[]> onAssembly = null;
            EditorApplication.CallbackFunction tick = null;

            void Unhook()
            {
                CompilationPipeline.compilationStarted -= onStart;
                CompilationPipeline.compilationFinished -= onFinish;
                CompilationPipeline.assemblyCompilationFinished -= onAssembly;
                EditorApplication.update -= tick;
            }

            onStart = _ => started = true;
            onAssembly = (_, m) => messages.AddRange(m);
            onFinish = _ =>
            {
                Unhook();
                done(Report(messages, EditorApplication.timeSinceStartup - t0));
            };
            tick = () =>
            {
                var waited = EditorApplication.timeSinceStartup - t0;
                if (!started && !EditorApplication.isCompiling && !EditorApplication.isUpdating && waited > 1.0)
                {
                    Unhook();
                    // Broken .asmdef files and import failures stop compilation before it starts; surface them.
                    var fresh = ConsoleTool.Lines().Skip(before).Where(l => l.Kind == "error").ToList();
                    var errors = ConsoleTool.CompileErrors();
                    if (fresh.Count > 0)
                    {
                        done(ToolResult.Error("Compilation did not start. Unity reported " + fresh.Count + " error(s) while importing:\n" +
                                              string.Join("\n", fresh.Take(50).Select(l => ConsoleTool.Format(l, false)))));
                        return;
                    }
                    var r = errors.Count == 0
                        ? ToolResult.Text("Nothing to compile: scripts are up to date and there are no compile errors.")
                        : ToolResult.Error("Nothing new to compile, but the project still has " + errors.Count + " compile error(s):\n" +
                                           string.Join("\n", errors.Take(50).Select(l => ConsoleTool.Format(l, false))));
                    done(r);
                }
                else if (waited > timeout)
                {
                    Unhook();
                    done(ToolResult.Error("Still compiling after " + timeout + " s. Call editor_state or console to check later."));
                }
            };

            // Hook before Refresh: in batch mode Refresh can compile synchronously.
            CompilationPipeline.compilationStarted += onStart;
            CompilationPipeline.compilationFinished += onFinish;
            CompilationPipeline.assemblyCompilationFinished += onAssembly;
            EditorApplication.update += tick;
            if (a.Bool("force")) CompilationPipeline.RequestScriptCompilation();
            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
        }

        static ToolResult Report(List<CompilerMessage> messages, double seconds)
        {
            var errors = messages.Where(m => m.type == CompilerMessageType.Error).Select(m => m.message).Distinct().ToList();
            var warnings = messages.Where(m => m.type == CompilerMessageType.Warning).Select(m => m.message).Distinct().ToList();
            var took = " (" + Values.F((float)Math.Round(seconds, 1)) + " s)";
            if (errors.Count > 0)
            {
                var sb = new StringBuilder();
                sb.Append("Compile failed: ").Append(errors.Count).Append(" error(s)").Append(took).Append('\n');
                foreach (var e in errors.Take(50)) sb.Append(e).Append('\n');
                if (warnings.Count > 0) sb.Append("+ ").Append(warnings.Count).Append(" warning(s); call console for them.");
                return ToolResult.Error(sb.ToString().TrimEnd());
            }
            var ok = "Compiled OK" + took + (warnings.Count > 0 ? " with " + warnings.Count + " warning(s):\n" + string.Join("\n", warnings.Take(20)) : ".");
            return ToolResult.Text(ok + "\nScripts reload next; calls in the next few seconds may be refused.");
        }

        static object Play(Args a)
        {
            var action = a.Need("action");
            switch (action)
            {
                case "enter":
                    if (EditorApplication.isPlaying) return "Already in play mode.";
                    if (ConsoleTool.CompileErrors().Any(l => l.Kind == "error")) throw new ToolException("Fix compile errors before entering play mode (call compile).");
                    EditorApplication.isPlaying = true;
                    return "Entering play mode. Scripts may reload; call editor_state in a moment.";
                case "exit":
                    if (!EditorApplication.isPlaying) return "Not in play mode.";
                    EditorApplication.isPlaying = false;
                    return "Exiting play mode.";
                case "pause":
                    EditorApplication.isPaused = true;
                    return "Paused.";
                case "resume":
                    EditorApplication.isPaused = false;
                    return "Resumed.";
                case "step":
                    EditorApplication.Step();
                    return "Stepped one frame.";
                default:
                    throw new ToolException("Unknown action '" + action + "'.");
            }
        }
    }
}

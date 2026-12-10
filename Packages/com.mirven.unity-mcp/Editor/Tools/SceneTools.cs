using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Mirven.UnityMcp
{
    static class SceneTools
    {
        public static void Register(List<Tool> t)
        {
            t.Add(new Tool
            {
                Name = "hierarchy",
                Title = "Scene hierarchy",
                Description = "Compact tree of the open scenes (or of one object): name, components, instance id. Inactive objects are marked (off).",
                ReadOnly = true,
                Input = new Schema()
                    .Str("root", "Only list under this object (scene path or instance id).")
                    .Int("depth", "Levels to expand (default 4).")
                    .Int("limit", "Max lines (default 200)."),
                Run = Hierarchy,
            });

            t.Add(new Tool
            {
                Name = "scene",
                Title = "Scenes",
                Description = "List, open, save, create or save-as scenes. Opening refuses to throw away unsaved changes unless discard=true.",
                Input = new Schema()
                    .Enum("action", "What to do.", new[] { "list", "open", "save", "new", "save_as" }, true)
                    .Str("path", "Scene asset path, e.g. 'Assets/Scenes/Level1.unity'.")
                    .Bool("additive", "Open additively.")
                    .Bool("discard", "Throw away unsaved changes in the current scene."),
                Run = Scene,
            });

            t.Add(new Tool
            {
                Name = "save_prefab",
                Title = "Save as prefab",
                Description = "Save a scene object as a prefab asset and connect the scene object to it.",
                Input = new Schema()
                    .Str("target", "Scene path or instance id.", true)
                    .Str("path", "Prefab path, e.g. 'Assets/Prefabs/Enemy.prefab'.", true),
                Run = a =>
                {
                    var go = Values.Find(a.Need("target"));
                    var path = a.Need("path");
                    if (!path.EndsWith(".prefab")) path += ".prefab";
                    Directory.CreateDirectory(Path.GetDirectoryName(path) ?? "Assets");
                    var prefab = PrefabUtility.SaveAsPrefabAssetAndConnect(go, path, InteractionMode.UserAction, out var ok);
                    if (!ok || prefab == null) throw new ToolException("Unity refused to save the prefab at '" + path + "'.");
                    return "Saved " + Values.PathOf(go) + " as " + path + ".";
                },
            });
        }

        static object Hierarchy(Args a)
        {
            var depth = a.Int("depth", 4);
            var limit = a.Int("limit", 200);
            var sb = new StringBuilder();
            var lines = 0;
            var cut = false;

            void Walk(Transform t, int level)
            {
                if (lines >= limit) { cut = true; return; }
                var go = t.gameObject;
                sb.Append(' ', level * 2).Append(go.name);
                var comps = Values.ComponentNames(go);
                if (comps.Length > 0) sb.Append("  [").Append(comps).Append(']');
                if (!go.activeSelf) sb.Append(" (off)");
                sb.Append("  #").Append(Values.IdOf(go)).Append('\n');
                lines++;
                if (level + 1 >= depth && t.childCount > 0)
                {
                    sb.Append(' ', level * 2 + 2).Append("… ").Append(t.childCount).Append(" children\n");
                    return;
                }
                for (var i = 0; i < t.childCount; i++) Walk(t.GetChild(i), level + 1);
            }

            if (a.Has("root"))
            {
                Walk(Values.Find(a.Str("root")).transform, 0);
            }
            else
            {
                var stage = PrefabStageUtility.GetCurrentPrefabStage();
                if (stage != null)
                {
                    sb.Append("Prefab mode: ").Append(stage.assetPath).Append('\n');
                    Walk(stage.prefabContentsRoot.transform, 0);
                }
                else
                {
                    for (var i = 0; i < SceneManager.sceneCount; i++)
                    {
                        var s = SceneManager.GetSceneAt(i);
                        sb.Append("# ").Append(string.IsNullOrEmpty(s.path) ? "(untitled)" : s.path).Append(s.isDirty ? " *unsaved*" : "").Append('\n');
                        if (!s.isLoaded) continue;
                        foreach (var root in s.GetRootGameObjects()) Walk(root.transform, 0);
                    }
                }
            }
            if (cut) sb.Append("… stopped at ").Append(limit).Append(" lines; pass root or a higher limit.\n");
            return sb.ToString().TrimEnd();
        }

        static object Scene(Args a)
        {
            var action = a.Need("action");
            switch (action)
            {
                case "list":
                {
                    var sb = new StringBuilder();
                    sb.Append("Open: ").Append(string.Join(", ", Enumerable.Range(0, SceneManager.sceneCount).Select(i =>
                    {
                        var s = SceneManager.GetSceneAt(i);
                        return (string.IsNullOrEmpty(s.path) ? "(untitled)" : s.path) + (s.isDirty ? " *unsaved*" : "");
                    }))).Append('\n');
                    var build = EditorBuildSettings.scenes;
                    if (build.Length > 0)
                        sb.Append("Build settings: ").Append(string.Join(", ", build.Select(s => s.path + (s.enabled ? "" : " (disabled)")))).Append('\n');
                    var all = AssetDatabase.FindAssets("t:Scene", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath).ToList();
                    sb.Append("Scene assets (").Append(all.Count).Append("): ").Append(string.Join(", ", all.Take(40)));
                    if (all.Count > 40) sb.Append(", …");
                    return sb.ToString();
                }
                case "open":
                {
                    var path = a.Need("path");
                    if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null) throw new ToolException("No scene at '" + path + "'.");
                    var additive = a.Bool("additive");
                    if (!additive) RefuseDirty(a);
                    EditorSceneManager.OpenScene(path, additive ? OpenSceneMode.Additive : OpenSceneMode.Single);
                    return "Opened " + path + (additive ? " (additive)." : ".");
                }
                case "save":
                {
                    var dirty = 0;
                    for (var i = 0; i < SceneManager.sceneCount; i++)
                    {
                        var s = SceneManager.GetSceneAt(i);
                        if (string.IsNullOrEmpty(s.path)) throw new ToolException("The scene is untitled; use action 'save_as' with a path.");
                        if (s.isDirty) dirty++;
                    }
                    if (!EditorSceneManager.SaveOpenScenes()) throw new ToolException("Unity could not save the open scenes.");
                    return dirty == 0 ? "Nothing to save." : "Saved " + dirty + " scene(s).";
                }
                case "save_as":
                {
                    var path = a.Need("path");
                    if (!path.EndsWith(".unity")) path += ".unity";
                    Directory.CreateDirectory(Path.GetDirectoryName(path) ?? "Assets");
                    if (!EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), path)) throw new ToolException("Unity could not save to '" + path + "'.");
                    return "Saved active scene as " + path + ".";
                }
                case "new":
                {
                    RefuseDirty(a);
                    EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                    var path = a.Str("path");
                    if (!string.IsNullOrEmpty(path))
                    {
                        if (!path.EndsWith(".unity")) path += ".unity";
                        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? "Assets");
                        EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), path);
                        return "Created " + path + " with a camera and a light.";
                    }
                    return "Created an untitled scene with a camera and a light.";
                }
                default:
                    throw new ToolException("Unknown action '" + action + "'.");
            }
        }

        static void RefuseDirty(Args a)
        {
            if (a.Bool("discard")) return;
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (s.isDirty)
                    throw new ToolException("'" + (string.IsNullOrEmpty(s.path) ? "(untitled)" : s.path) +
                                            "' has unsaved changes. Save it first (scene action 'save') or pass discard=true.");
            }
        }
    }
}

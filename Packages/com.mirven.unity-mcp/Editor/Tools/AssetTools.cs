using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Mirven.UnityMcp
{
    static class AssetTools
    {
        public static void Register(List<Tool> t)
        {
            t.Add(new Tool
            {
                Name = "find_assets",
                Title = "Find assets",
                Description = "Search the AssetDatabase like the Project window: 't:Material red', 't:Prefab', 'l:Enemy', 'Player t:Script'.",
                ReadOnly = true,
                Input = new Schema()
                    .Str("query", "Search filter.", true)
                    .Str("folder", "Only under this folder, e.g. 'Assets/Art'.")
                    .Int("limit", "Max results (default 50)."),
                Run = a =>
                {
                    var folder = a.Str("folder");
                    var guids = folder != null ? AssetDatabase.FindAssets(a.Need("query"), new[] { folder }) : AssetDatabase.FindAssets(a.Need("query"));
                    var limit = a.Int("limit", 50);
                    var paths = guids.Select(AssetDatabase.GUIDToAssetPath).Distinct().ToList();
                    if (paths.Count == 0) return "No assets match '" + a.Str("query") + "'.";
                    var sb = new StringBuilder();
                    sb.Append(paths.Count).Append(" match").Append(paths.Count == 1 ? "" : "es").Append(paths.Count > limit ? ", first " + limit : "").Append(":\n");
                    foreach (var p in paths.Take(limit))
                        sb.Append(p).Append("  (").Append(AssetDatabase.GetMainAssetTypeAtPath(p)?.Name ?? "?").Append(")\n");
                    return sb.ToString().TrimEnd();
                },
            });

            t.Add(new Tool
            {
                Name = "create_material",
                Title = "Create material",
                Description = "Create (or update) a material asset using the project's render pipeline default shader.",
                Input = new Schema()
                    .Str("path", "e.g. 'Assets/Materials/Red.mat'.", true)
                    .Any("color", "Base color: '#ff3b30', 'orange' or [r, g, b, a].")
                    .Num("metallic", "0..1.")
                    .Num("smoothness", "0..1.")
                    .Any("emission", "Emission color; [r, g, b] above 1 for HDR glow.")
                    .Str("shader", "Shader name instead of the default, e.g. 'Universal Render Pipeline/Unlit'."),
                Run = CreateMaterial,
            });
        }

        static object CreateMaterial(Args a)
        {
            var path = a.Need("path");
            if (!path.EndsWith(".mat")) path += ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            var created = mat == null;

            Shader shader = null;
            if (a.Has("shader"))
            {
                shader = Shader.Find(a.Str("shader"));
                if (shader == null) throw new ToolException("No shader '" + a.Str("shader") + "'.");
            }
            if (created)
            {
                shader = shader ?? GraphicsSettings.currentRenderPipeline?.defaultMaterial?.shader ?? Shader.Find("Standard");
                mat = new Material(shader);
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? "Assets");
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                Undo.RecordObject(mat, "MCP: material");
                if (shader != null) mat.shader = shader;
            }

            if (a.Has("color")) mat.color = Values.ToColor(a.Raw("color"));
            if (a.Has("metallic") && mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", a.Float("metallic"));
            if (a.Has("smoothness"))
            {
                if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", a.Float("smoothness"));
                if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", a.Float("smoothness"));
            }
            if (a.Has("emission") && mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                mat.SetColor("_EmissionColor", Values.ToColor(a.Raw("emission")));
            }
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssetIfDirty(mat);
            return (created ? "Created " : "Updated ") + path + " (" + mat.shader.name + ", color " + Values.F(mat.color) + ").";
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mirven.UnityMcp
{
    /// <summary>Renders a camera into a PNG and returns it as MCP image content, so the agent can see the scene.</summary>
    static class ScreenshotTool
    {
        public static void Register(List<Tool> t)
        {
            t.Add(new Tool
            {
                Name = "screenshot",
                Title = "Screenshot",
                Description = "Render the scene to an image you can look at. By default frames everything from a 3/4 view; " +
                              "or frame one object (target), use a scene camera (camera: 'Main Camera'), or the Scene view (view: 'scene').",
                ReadOnly = true,
                Input = new Schema()
                    .Str("target", "Frame this object (scene path or id).")
                    .Str("camera", "Render through this camera object instead of auto-framing ('main' = Camera.main).")
                    .Enum("view", "'auto' (default) frames the scene; 'scene' uses the open Scene view camera.", new[] { "auto", "scene" })
                    .Num("yaw", "Auto-frame orbit angle around Y in degrees (default 35).")
                    .Num("pitch", "Auto-frame angle above the horizon (default 25).")
                    .Int("width", "Pixels (default 960). Larger sizes are scaled down to fit 1920x1080, keeping the aspect ratio.")
                    .Int("height", "Pixels (default 540).")
                    .Str("save_path", "Also save the PNG here (relative to the project)."),
                Run = Shoot,
            });
        }

        static object Shoot(Args a)
        {
            float w = Mathf.Max(64, a.Int("width", 960)), h = Mathf.Max(64, a.Int("height", 540));
            var fit = Mathf.Min(1f, 1920f / w, 1080f / h);
            var width = Mathf.Max(64, Mathf.RoundToInt(w * fit));
            var height = Mathf.Max(64, Mathf.RoundToInt(h * fit));
            Camera cam;
            string from;
            GameObject temp = null;

            var camName = a.Str("camera");
            if (!string.IsNullOrEmpty(camName))
            {
                cam = camName == "main" ? Camera.main : Values.Find(camName).GetComponent<Camera>();
                if (cam == null) throw new ToolException(camName == "main" ? "No camera tagged MainCamera." : "'" + camName + "' has no Camera.");
                from = "camera " + Values.PathOf(cam.gameObject);
            }
            else if (a.Str("view") == "scene")
            {
                var sv = SceneView.lastActiveSceneView;
                if (sv == null || sv.camera == null) throw new ToolException("No Scene view is open.");
                cam = sv.camera;
                from = "Scene view";
            }
            else
            {
                temp = new GameObject("Unity MCP Screenshot") { hideFlags = HideFlags.HideAndDontSave };
                cam = temp.AddComponent<Camera>();
                cam.enabled = false;
                var main = Camera.main;
                if (main != null)
                {
                    cam.clearFlags = main.clearFlags;
                    cam.backgroundColor = main.backgroundColor;
                }
                from = Frame(cam, a, (float)width / height);
            }

            try
            {
                var png = Render(cam, width, height);
                var r = new ToolResult();
                r.AddImage(png);
                var note = width + "x" + height + " from " + from + ".";
                var save = a.Str("save_path");
                if (!string.IsNullOrEmpty(save))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(save)) ?? ".");
                    File.WriteAllBytes(save, png);
                    note += " Saved to " + save + ".";
                }
                r.AddText(note);
                return r;
            }
            finally
            {
                if (temp != null) Object.DestroyImmediate(temp);
            }
        }

        static string Frame(Camera cam, Args a, float aspect)
        {
            Bounds b;
            string what;
            if (a.Has("target"))
            {
                var go = Values.Find(a.Str("target"));
                b = BoundsOf(go.GetComponentsInChildren<Renderer>(), go.transform.position);
                what = Values.PathOf(go);
            }
            else
            {
                var renderers = Values.All().Where(g => g.activeInHierarchy).SelectMany(g => g.GetComponents<Renderer>()).ToArray();
                b = BoundsOf(renderers, Vector3.zero);
                what = "whole scene";
            }

            var yaw = a.Float("yaw", 35f);
            var pitch = a.Float("pitch", 25f);
            cam.fieldOfView = 40f;
            cam.nearClipPlane = 0.05f;
            var radius = Mathf.Max(b.extents.magnitude, 0.5f);
            var vfov = cam.fieldOfView * Mathf.Deg2Rad * 0.5f;
            var hfov = Mathf.Atan(Mathf.Tan(vfov) * aspect);
            var dist = radius / Mathf.Sin(Mathf.Min(vfov, hfov)) * 1.05f;
            var rot = Quaternion.Euler(pitch, yaw + 180f, 0f);
            cam.transform.SetPositionAndRotation(b.center - rot * Vector3.forward * dist, rot);
            cam.farClipPlane = dist + radius * 4f + 100f;
            return "auto camera framing " + what + " (yaw " + Values.F(yaw) + ", pitch " + Values.F(pitch) + ")";
        }

        static Bounds BoundsOf(Renderer[] renderers, Vector3 fallback)
        {
            var list = renderers.Where(r => r.enabled && !(r is ParticleSystemRenderer)).ToList();
            if (list.Count == 0) return new Bounds(fallback, Vector3.one * 4f);
            var b = list[0].bounds;
            foreach (var r in list.Skip(1)) b.Encapsulate(r.bounds);
            return b;
        }

        static byte[] Render(Camera cam, int w, int h)
        {
            var rt = RenderTexture.GetTemporary(new RenderTextureDescriptor(w, h, RenderTextureFormat.ARGB32, 24) { msaaSamples = 4, sRGB = true });
            var prevTarget = cam.targetTexture;
            var prevActive = RenderTexture.active;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            try
            {
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tex.Apply();
                return tex.EncodeToPNG();
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                RenderTexture.ReleaseTemporary(rt);
                Object.DestroyImmediate(tex);
            }
        }
    }
}

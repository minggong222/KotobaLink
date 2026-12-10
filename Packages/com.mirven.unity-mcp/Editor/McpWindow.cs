using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Mirven.UnityMcp
{
    /// <summary>Window > Unity MCP: status, settings, client setup snippets and a log of recent calls.</summary>
    public sealed class McpWindow : EditorWindow
    {
        Vector2 scroll;
        int port;

        [MenuItem("Window/Unity MCP")]
        public static void Open() => GetWindow<McpWindow>("Unity MCP").minSize = new Vector2(420, 360);

        void OnEnable()
        {
            port = McpServer.Settings.port;
            McpServer.Changed += Repaint;
        }

        void OnDisable() => McpServer.Changed -= Repaint;

        void OnGUI()
        {
            var s = McpServer.Settings;
            scroll = EditorGUILayout.BeginScrollView(scroll);

            EditorGUILayout.Space(6);
            var style = new GUIStyle(EditorStyles.boldLabel) { fontSize = 13 };
            var dot = McpServer.Running ? "<color=#3fb950>●</color>" : "<color=#f85149>●</color>";
            style.richText = true;
            EditorGUILayout.LabelField(dot + "  " + McpServer.Status, style);

            if (McpServer.Running)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.SelectableLabel(McpServer.Url, EditorStyles.textField, GUILayout.Height(EditorGUIUtility.singleLineHeight));
                if (GUILayout.Button("Copy", GUILayout.Width(60))) EditorGUIUtility.systemCopyBuffer = McpServer.Url;
                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.Space(8);
            EditorGUI.BeginChangeCheck();
            var enabled = EditorGUILayout.Toggle("Server enabled", s.enabled);
            var readOnly = EditorGUILayout.Toggle(new GUIContent("Read-only", "Hide every tool that changes the project."), s.readOnly);
            if (EditorGUI.EndChangeCheck())
                McpServer.Apply(new McpSettings { enabled = enabled, port = s.port, readOnly = readOnly });

            EditorGUILayout.BeginHorizontal();
            port = EditorGUILayout.IntField("Port", port);
            GUI.enabled = port != s.port && port > 0 && port < 65536;
            if (GUILayout.Button("Apply", GUILayout.Width(60)))
                McpServer.Apply(new McpSettings { enabled = s.enabled, port = port, readOnly = s.readOnly });
            GUI.enabled = true;
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField("Connect a client", EditorStyles.boldLabel);
            var url = McpServer.Url;
            Snippet("Claude Code", "claude mcp add --transport http unity " + url);
            Snippet("Cursor (.cursor/mcp.json)", "{ \"mcpServers\": { \"unity\": { \"url\": \"" + url + "\" } } }");
            Snippet("VS Code (.vscode/mcp.json)", "{ \"servers\": { \"unity\": { \"type\": \"http\", \"url\": \"" + url + "\" } } }");
            Snippet("Codex (~/.codex/config.toml)", "[mcp_servers.unity]\nurl = \"" + url + "\"");
            Snippet("Claude Desktop (via mcp-remote)", "{ \"mcpServers\": { \"unity\": { \"command\": \"npx\", \"args\": [\"mcp-remote\", \"" + url + "\"] } } }");

            EditorGUILayout.Space(10);
            var tools = McpServer.Tools.Count(t => t.ReadOnly || !s.readOnly);
            EditorGUILayout.LabelField("Recent calls", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(tools + " tools exposed", EditorStyles.miniLabel);
            var recent = McpServer.Recent;
            if (recent.Count == 0) EditorGUILayout.LabelField("No calls yet.", EditorStyles.miniLabel);
            foreach (var r in recent.Take(25))
            {
                var color = r.Ok ? "#8b949e" : "#f85149";
                var line = r.Time.ToString("HH:mm:ss") + "  <b>" + r.Tool + "</b>  " + r.Ms + " ms  <color=" + color + ">" + Escape(r.Note) + "</color>";
                EditorGUILayout.LabelField(line, new GUIStyle(EditorStyles.label) { richText = true, wordWrap = false });
            }

            EditorGUILayout.EndScrollView();
        }

        static void Snippet(string label, string text)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(label, GUILayout.Width(200));
            if (GUILayout.Button("Copy config", GUILayout.Width(100))) EditorGUIUtility.systemCopyBuffer = text;
            EditorGUILayout.EndHorizontal();
        }

        static string Escape(string s) => s.Replace("<", "‹").Replace(">", "›");
    }
}

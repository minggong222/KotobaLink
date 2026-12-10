using System.Collections.Generic;

namespace Mirven.UnityMcp
{
    static class ToolRegistry
    {
        public static List<Tool> Build()
        {
            var t = new List<Tool>();
            EditorTools.Register(t);
            ConsoleTool.Register(t);
            SceneTools.Register(t);
            ObjectTools.Register(t);
            AssetTools.Register(t);
            ScreenshotTool.Register(t);
            TestTool.Register(t);
            return t;
        }
    }
}

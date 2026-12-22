// Web build, from the Tools > KotobaLink menu. Needs the Web Build Support module.
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class WebBuild
{
    private const string OutputFolder = "Builds/Web";

    [MenuItem("Tools/KotobaLink/Web/웹 빌드")]
    public static void Build()
    {
        if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.WebGL, BuildTarget.WebGL))
        {
            Debug.LogWarning("[WebBuild] Web Build Support 모듈이 없습니다.");
            return;
        }
        // Gzip with the fallback loads from any host, even one that does not send compression headers.
        PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
        PlayerSettings.WebGL.decompressionFallback = true;
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray(),
            locationPathName = OutputFolder,
            target = BuildTarget.WebGL,
            targetGroup = BuildTargetGroup.WebGL,
            options = BuildOptions.None,
        });
        if (report.summary.result != BuildResult.Succeeded)
        {
            Debug.LogWarning($"[WebBuild] 빌드 실패 ({report.summary.totalErrors}개 오류)");
            if (Application.isBatchMode)
                EditorApplication.Exit(1);
            return;
        }
        Debug.Log($"[WebBuild] {OutputFolder} ({report.summary.totalSize / (1024f * 1024f):0.0} MB)");
    }
}

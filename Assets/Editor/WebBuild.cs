// Web build, from the Tools > KotobaLink menu. Needs the Web Build Support module.
using System.Collections.Generic;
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
        var mipmapped = Shrink();
        // The game opens on its own menu, without the engine's logo first.
        PlayerSettings.SplashScreen.show = false;
        // Gzip with the fallback loads from any host, even one that does not send compression headers.
        PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
        PlayerSettings.WebGL.decompressionFallback = true;
        // The page that talks to ONE store's app when the game runs inside it.
        PlayerSettings.WebGL.template = "PROJECT:OneStore";
        // Phones are where the web game is played, and they read ASTC textures as they are.
        EditorUserBuildSettings.webGLBuildSubtarget = WebGLTextureSubtarget.ASTC;
        BuildReport report;
        try
        {
            report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray(),
                locationPathName = OutputFolder,
                target = BuildTarget.WebGL,
                targetGroup = BuildTargetGroup.WebGL,
                options = BuildOptions.None,
            });
        }
        finally
        {
            // Mipmaps are a setting for every platform, so they come back once the web build has its files.
            foreach (var importer in mipmapped)
            {
                importer.mipmapEnabled = true;
                importer.SaveAndReimport();
            }
        }
        if (report.summary.result != BuildResult.Succeeded)
        {
            Debug.LogWarning($"[WebBuild] 빌드 실패 ({report.summary.totalErrors}개 오류)");
            if (Application.isBatchMode)
                EditorApplication.Exit(1);
            return;
        }
        Debug.Log($"[WebBuild] {OutputFolder} ({report.summary.totalSize / (1024f * 1024f):0.0} MB)");
    }

    // A web game is downloaded every time it is opened, so its pictures and music are stored compressed.
    // Only the web settings change: the other platforms keep theirs.
    private static List<TextureImporter> Shrink()
    {
        var mipmapped = new List<TextureImporter>();
        foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/KotobaLink/Main", "Assets/KotobaLink/Prefabs" }))
        {
            if (AssetImporter.GetAtPath(AssetDatabase.GUIDToAssetPath(guid)) is not TextureImporter importer)
                continue;
            importer.GetSourceTextureWidthAndHeight(out var width, out var height);
            // Large backdrops take the smaller blocks' share of the download; small interface art keeps its edges.
            var format = Mathf.Max(width, height) > 1500 ? TextureImporterFormat.ASTC_6x6 : TextureImporterFormat.ASTC_5x5;
            var settings = importer.GetPlatformTextureSettings("WebGL");
            // A browser cannot take a compressed picture that has mipmaps unless its sides are powers of two:
            // Unity would store it uncompressed instead. At these sizes the web game does not need them.
            var needsMipmapsOff = importer.mipmapEnabled && !(Mathf.IsPowerOfTwo(width) && Mathf.IsPowerOfTwo(height));
            if (needsMipmapsOff)
            {
                importer.mipmapEnabled = false;
                mipmapped.Add(importer);
            }
            if (!needsMipmapsOff && settings.overridden && settings.format == format && settings.maxTextureSize == 2048)
                continue;
            settings.overridden = true;
            settings.format = format;
            settings.maxTextureSize = 2048;
            settings.compressionQuality = 50;
            importer.SetPlatformTextureSettings(settings);
            importer.SaveAndReimport();
        }
        foreach (var guid in AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/KotobaLink" }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (AssetImporter.GetAtPath(path) is not AudioImporter importer || new System.IO.FileInfo(path).Length < 1024 * 1024)
                continue;
            var settings = importer.GetOverrideSampleSettings("WebGL");
            if (importer.ContainsSampleSettingsOverride("WebGL") && settings.compressionFormat == AudioCompressionFormat.AAC)
                continue;
            settings.compressionFormat = AudioCompressionFormat.AAC;
            settings.quality = .5f;
            settings.loadType = AudioClipLoadType.CompressedInMemory;
            importer.SetOverrideSampleSettings("WebGL", settings);
            importer.SaveAndReimport();
        }
        return mipmapped;
    }
}

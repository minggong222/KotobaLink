// Android release setup and builds, from the Tools > KotobaLink menu.
// Needs the Android Build Support module (with OpenJDK and the Android SDK & NDK tools) in Unity Hub.
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class AndroidBuild
{
    private const string PackageName = "com.minggong.kotobalink";
    private const string DisplayName = "Kotoba Link";
    private const string IconFolder = "Assets/KotobaLink/Icon/";
    private const string OutputFolder = "Builds/Android";

    [MenuItem("Tools/KotobaLink/Android/1. 출시 설정 적용")]
    public static void Apply()
    {
        var android = NamedBuildTarget.Android;
        PlayerSettings.productName = DisplayName;
        // The game opens on its own menu, without the engine's logo first.
        PlayerSettings.SplashScreen.show = false;
        PlayerSettings.SetApplicationIdentifier(android, PackageName);
        // Google Play takes only 64-bit, IL2CPP builds.
        PlayerSettings.SetScriptingBackend(android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
        // The newest SDK installed, which keeps up with Play's target level requirement.
        PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
        // Online play goes through Unity Relay.
        PlayerSettings.Android.forceInternetPermission = true;
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
        PlayerSettings.allowedAutorotateToPortrait = false;
        PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
        PlayerSettings.allowedAutorotateToLandscapeLeft = true;
        PlayerSettings.allowedAutorotateToLandscapeRight = true;
        if (string.IsNullOrEmpty(PlayerSettings.bundleVersion) || PlayerSettings.bundleVersion == "1.0")
            PlayerSettings.bundleVersion = "1.0.0";
        ApplyIcons();
        AssetDatabase.SaveAssets();
        Debug.Log($"[AndroidBuild] {DisplayName} ({PackageName}) v{PlayerSettings.bundleVersion}, " +
                  $"version code {PlayerSettings.Android.bundleVersionCode}");
    }

    private static void ApplyIcons()
    {
        var icon = Icon("AppIcon");
        if (icon == null)
            return;
        // The default icon covers every size; Android 8+ launchers use the adaptive layers below.
        PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
#if UNITY_ANDROID
        var background = Icon("IconBackground");
        var foreground = Icon("IconForeground");
        var adaptive = PlayerSettings.GetPlatformIcons(NamedBuildTarget.Android, UnityEditor.Android.AndroidPlatformIconKind.Adaptive);
        foreach (var slot in adaptive)
            // Background, foreground and, where the slot has one, the single-colour layer for themed icons.
            slot.SetTextures(slot.maxLayerCount >= 3 ? new[] { background, foreground, foreground } : new[] { background, foreground });
        PlayerSettings.SetPlatformIcons(NamedBuildTarget.Android, UnityEditor.Android.AndroidPlatformIconKind.Adaptive, adaptive);
#endif
    }

    // Icons are read at full quality, so their import must not compress or shrink them.
    private static Texture2D Icon(string name)
    {
        var path = IconFolder + name + ".png";
        if (AssetImporter.GetAtPath(path) is TextureImporter importer &&
            (importer.textureCompression != TextureImporterCompression.Uncompressed || importer.maxTextureSize < 1024 || importer.mipmapEnabled))
        {
            importer.textureType = TextureImporterType.Default;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.maxTextureSize = 1024;
            importer.mipmapEnabled = false;
            importer.SaveAndReimport();
        }
        var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        if (texture == null)
            Debug.LogWarning("[AndroidBuild] Missing icon: " + path);
        return texture;
    }

    /// <summary>Google Play upload: a signed app bundle. Each successful build moves the version code up by one.</summary>
    [MenuItem("Tools/KotobaLink/Android/2. 출시 빌드 (AAB, Google Play용)")]
    public static void BuildBundle() => Build(true, true);

    /// <summary>An APK to install directly on a phone, for testing.</summary>
    [MenuItem("Tools/KotobaLink/Android/3. 테스트 빌드 (APK, 직접 설치용)")]
    public static void BuildApk() => Build(false, false);

    /// <summary>Stores that take an APK, such as ONE store: signed with the upload key. The version code moves up as for a bundle.</summary>
    [MenuItem("Tools/KotobaLink/Android/4. 출시 빌드 (APK, 원스토어용)")]
    public static void BuildReleaseApk() => Build(false, true);

    private static void Build(bool bundle, bool release)
    {
        if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
        {
            Fail("Android Build Support 모듈이 없습니다.\nUnity Hub > 설치 > 이 버전의 ⚙ > 모듈 추가에서 Android Build Support " +
                 "(OpenJDK, Android SDK & NDK Tools 포함)를 설치하세요.");
            return;
        }
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
        {
            // Switching reloads scripts, so the build itself is a second click once it is done.
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);
            Fail("플랫폼을 Android로 전환했습니다. 전환이 끝나면 메뉴를 한 번 더 눌러 빌드하세요.");
            return;
        }
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            Fail("스크립트를 컴파일하는 중입니다. 오른쪽 아래의 진행 표시가 사라진 뒤 다시 누르세요.");
            return;
        }
        Apply();
        if (release && !Signing())
            return;

        EditorUserBuildSettings.buildAppBundle = bundle;
        Directory.CreateDirectory(OutputFolder);
        var code = PlayerSettings.Android.bundleVersionCode;
        var file = $"{OutputFolder}/KotobaLink-{PlayerSettings.bundleVersion}-{code}{(release ? "" : "-test")}.{(bundle ? "aab" : "apk")}";
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray(),
            locationPathName = file,
            target = BuildTarget.Android,
            targetGroup = BuildTargetGroup.Android,
            options = BuildOptions.None,
        });
        if (report.summary.result != BuildResult.Succeeded)
        {
            Fail($"빌드 실패 ({report.summary.totalErrors}개 오류). Console을 확인하세요.");
            return;
        }
        if (release)
        {
            // Google Play refuses a version code it has already seen.
            PlayerSettings.Android.bundleVersionCode = code + 1;
            AssetDatabase.SaveAssets();
        }
        var megabytes = report.summary.totalSize / (1024f * 1024f);
        Debug.Log($"[AndroidBuild] {file} ({megabytes:0.0} MB)");
        EditorUtility.RevealInFinder(file);
    }

    // Play needs every update signed with the same upload key. The passwords are never stored in the project:
    // they come from the Publishing Settings fields (kept only for this editor session) or environment variables.
    private static bool Signing()
    {
        var keystore = PlayerSettings.Android.keystoreName;
        if (!PlayerSettings.Android.useCustomKeystore || string.IsNullOrEmpty(keystore) || !File.Exists(keystore))
        {
            Fail("업로드 키(keystore)가 없습니다.\nProject Settings > Player > Android > Publishing Settings에서 " +
                 "Keystore Manager로 새 키를 만드세요. 만든 .keystore 파일과 비밀번호는 잃어버리면 앱을 업데이트할 수 없으니 따로 백업하세요.");
            return false;
        }
        if (string.IsNullOrEmpty(PlayerSettings.Android.keystorePass))
            PlayerSettings.Android.keystorePass = Environment.GetEnvironmentVariable("KOTOBA_KEYSTORE_PASS") ?? "";
        if (string.IsNullOrEmpty(PlayerSettings.Android.keyaliasPass))
            PlayerSettings.Android.keyaliasPass = Environment.GetEnvironmentVariable("KOTOBA_KEY_PASS") ?? PlayerSettings.Android.keystorePass;
        if (string.IsNullOrEmpty(PlayerSettings.Android.keystorePass))
        {
            Fail("키 비밀번호가 비어 있습니다. Publishing Settings에 Keystore와 Key 비밀번호를 입력한 뒤 다시 빌드하세요.");
            return false;
        }
        return true;
    }

    private static void Fail(string message)
    {
        Debug.LogWarning("[AndroidBuild] " + message);
        if (!Application.isBatchMode)
            EditorUtility.DisplayDialog("Android 빌드", message, "확인");
    }
}

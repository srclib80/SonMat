using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SonMat.Tank.EditorTools
{
    /// <summary>
    /// 명령줄(batchmode) 빌드:
    ///   Unity.exe -batchmode -quit -projectPath client -executeMethod SonMat.Tank.EditorTools.BuildTools.BuildWindows
    ///   Unity.exe -batchmode -quit -projectPath client -executeMethod SonMat.Tank.EditorTools.BuildTools.BuildAndroid
    /// </summary>
    public static class BuildTools
    {
        const string ScenePath = "Assets/SonMat/Scenes/Tank.unity";

        [MenuItem("SonMat/Build/Windows")]
        public static void BuildWindows() =>
            Build(BuildTarget.StandaloneWindows64, "Builds/Windows/SonMat.exe");

        [MenuItem("SonMat/Build/Android APK")]
        public static void BuildAndroid()
        {
            PlayerSettings.SetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Android, "com.sonmat.poc");
            EditorUserBuildSettings.buildAppBundle = false;
            // 가로·세로 화면 모두 지원 (휴대폰 방향에 따라 화면 구성이 바뀐다. 거꾸로 든 세로는 제외)
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.allowedAutorotateToPortrait = true; // 가로·세로 모두 지원
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.forceInternetPermission = true; // 추론 서버 통신
            Build(BuildTarget.Android, "Builds/Android/SonMat.apk");
        }

        static void Build(BuildTarget target, string output)
        {
            EnsureScene();
            PlayerSettings.productName = target == BuildTarget.Android ? "손맛" : "SonMat"; // 폰 홈 화면 앱 이름
            PlayerSettings.companyName = "SonMat";
            PlayerSettings.defaultIsNativeResolution = false;
            // Windows 는 창 모드(자동 캡처용), 폰은 시스템 바를 숨긴 전체 화면
            PlayerSettings.fullScreenMode = target == BuildTarget.Android ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1600;
            PlayerSettings.defaultScreenHeight = 900;

            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = output,
                target = target,
                options = BuildOptions.None,
            });

            var s = report.summary;
            Debug.Log($"[SonMat] 빌드 결과: {s.result}, {s.totalErrors} errors, {s.totalSize / 1048576f:F1} MB → {output}");
            if (Application.isBatchMode)
                EditorApplication.Exit(s.result == BuildResult.Succeeded ? 0 : 1);
        }

        /// <summary>수조 씬이 없으면 만든다 (대화상자 없이).</summary>
        public static void EnsureScene()
        {
            if (!File.Exists(ScenePath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
                camGo.AddComponent<Camera>();
                camGo.AddComponent<AudioListener>();
                new GameObject("FishTank").AddComponent<FishTank>();
                EditorSceneManager.SaveScene(scene, ScenePath);
                AssetDatabase.Refresh();
            }
            if (!EditorBuildSettings.scenes.Any(x => x.path == ScenePath))
                EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }
    }
}

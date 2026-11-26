using System.Collections;
using System.IO;
using UnityEngine;

namespace SonMat.Tank
{
    /// <summary>
    /// 자동 확인용: 실행 인자에 -screenshot &lt;경로&gt; 가 있으면
    /// 일정 시간 간격으로 화면을 캡처(경로_1.png, 경로_2.png …)한 뒤 종료한다.
    ///   SonMat.exe -screen-width 1600 -screen-height 900 -screenshot C:\tmp\tank
    /// </summary>
    public static class ScreenshotCapture
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Init()
        {
            string path = null, times = null;
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-screenshot") path = args[i + 1];
                if (args[i] == "-shotTimes") times = args[i + 1]; // 예: 5,5.1,5.2
            }
            if (path == null) return;
            // 자동 확인 중에는 창이 포커스를 잃어도 멈추지 않게 (평소 앱 설정은 그대로)
            Application.runInBackground = true;

            var go = new GameObject("ScreenshotCapture");
            Object.DontDestroyOnLoad(go);
            var runner = go.AddComponent<Runner>();
            runner.basePath = path;
            if (times != null)
                runner.times = System.Array.ConvertAll(times.Split(','),
                    t => float.Parse(t, System.Globalization.CultureInfo.InvariantCulture));
        }

        class Runner : MonoBehaviour
        {
            public string basePath;
            public float[] times = { 3f, 6f, 9f };

            IEnumerator Start()
            {
                var dir = Path.GetDirectoryName(basePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                for (int i = 0; i < times.Length; i++)
                {
                    while (Time.timeSinceLevelLoad < times[i]) yield return null;
                    yield return new WaitForEndOfFrame();
                    var tex = ScreenCapture.CaptureScreenshotAsTexture();
                    File.WriteAllBytes($"{basePath}_{i + 1}.png", tex.EncodeToPNG());
                    Destroy(tex);
                    Debug.Log($"[SonMat] screenshot {basePath}_{i + 1}.png ({Time.frameCount / Mathf.Max(Time.realtimeSinceStartup, 0.01f):F0} fps avg)");
                }
                Application.Quit();
            }
        }
    }
}

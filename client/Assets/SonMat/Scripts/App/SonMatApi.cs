using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;

namespace SonMat.App
{
    /// <summary>
    /// 서버 접속 설정. 우선순위: 실행 인자(-serverUrl/-serverToken) > 앱 설정(PlayerPrefs) > 빌드 포함 기본값.
    /// 빌드 포함 기본값은 Resources/server_config.json (git 제외, 로컬에서만 생성).
    /// </summary>
    public static class AppConfig
    {
        const string KeyUrl = "sonmat.serverUrl";
        const string KeyToken = "sonmat.token";

        [Serializable] class FileConfig { public string serverUrl; public string token; }

        public static string ServerUrl
        {
            get => Arg("-serverUrl") ?? NonEmpty(PlayerPrefs.GetString(KeyUrl, "")) ?? Bundled().serverUrl ?? "";
            set { PlayerPrefs.SetString(KeyUrl, value?.Trim().TrimEnd('/') ?? ""); PlayerPrefs.Save(); }
        }

        public static string Token
        {
            get => Arg("-serverToken") ?? NonEmpty(PlayerPrefs.GetString(KeyToken, "")) ?? Bundled().token ?? "";
            set { PlayerPrefs.SetString(KeyToken, value?.Trim() ?? ""); PlayerPrefs.Save(); }
        }

        static FileConfig bundled;
        static FileConfig Bundled()
        {
            if (bundled != null) return bundled;
            var ta = Resources.Load<TextAsset>("server_config");
            bundled = ta != null ? JsonUtility.FromJson<FileConfig>(ta.text) : new FileConfig();
            return bundled;
        }

        static string NonEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s;

        public static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == name) return args[i + 1];
            return null;
        }

        public static bool HasFlag(string name) => Array.IndexOf(Environment.GetCommandLineArgs(), name) >= 0;
    }

    // ---- 서버 응답 (ml/src/sonmat_ml/server.py) ----

    [Serializable]
    public class SpeciesProb
    {
        public string key;
        public string name_ko;
        public float prob;
    }

    [Serializable]
    public class CatchResult
    {
        public string id;
        public string status;          // ok | retake
        public SpeciesProb[] species;  // 상위 3개
        public SpeciesProb[] all_species;
        public string archetype;
        public int default_length_cm;
        public string cutout_url;
        public float aspect;
        public string reason_code;     // not_found | low_quality | edge_cut | too_small | tail_missing
        public string title;
        public string message;
        public string[] edges;         // edge_cut 일 때 잘린 변 (left/right/top/bottom)
        public float[] box;            // 물고기 영역 (정규화 x0,y0,x1,y1)
        public float elapsed_sec;

        public bool Ok => status == "ok";
    }

    // ---- 날씨·물때 (GET /v1/conditions, ml/src/sonmat_ml/conditions.py) ----

    [Serializable]
    public class WeatherNow
    {
        public float temp = -999;        // °C
        public string precip = "none";   // none | rain | sleet | snow
        public float rain_mm;
        public float cloud;              // 0~1
        public float wind_speed;         // m/s
        public float wind_dir;           // 불어오는 방향 (도, 북=0)
        public float humidity = -999;
        public bool lightning;
        public float wave_height = -999; // m
        public string source;
    }

    [Serializable]
    public class TideExtreme
    {
        public long t;      // unix 초
        public float h;     // cm
        public string type; // high | low
        public bool High => type == "high";
    }

    [Serializable]
    public class TideData
    {
        public string source;
        public string datum;   // 기본수준면 | 평균해면
        public string station;
        public long[] t;
        public float[] h;      // cm
        public TideExtreme[] extremes;
    }

    [Serializable]
    public class Mulddae
    {
        public string name;   // 7물, 조금, 무시 ...
        public string system; // 7물때식 | 8물때식
        public string tag;    // 사리 | 조금 무렵 | ""
    }

    [Serializable]
    public class Conditions
    {
        public long now;
        public float lat, lon;
        public WeatherNow weather;
        public TideData tide;
        public int lunar_day;
        public Mulddae mulddae;
        public string[] errors;
    }

    public static class SonMatApi
    {
        public static IEnumerator GetConditions(float lat, float lon, Action<Conditions> onDone, Action<string> onError)
        {
            string baseUrl = AppConfig.ServerUrl.TrimEnd('/');
            if (string.IsNullOrEmpty(baseUrl)) { onError("서버 주소가 설정되지 않았어요"); yield break; }
            string url = $"{baseUrl}/v1/conditions?lat={lat.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)}&lon={lon.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)}";
            using var req = UnityWebRequest.Get(url);
            req.SetRequestHeader("X-SonMat-Token", AppConfig.Token);
            req.timeout = 40;
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success)
            {
                onError(req.responseCode == 401 ? "서버 접근 토큰이 맞지 않아요" : $"날씨·물때를 받지 못했어요 ({req.error})");
                yield break;
            }
            Conditions c;
            try { c = JsonUtility.FromJson<Conditions>(req.downloadHandler.text); }
            catch (Exception e) { onError("날씨·물때 응답을 읽지 못했어요: " + e.Message); yield break; }
            onDone(c);
        }

        public static IEnumerator UploadCatch(byte[] jpg, Action<CatchResult> onDone, Action<string> onError, Action<float> onUpload = null)
        {
            string baseUrl = AppConfig.ServerUrl.TrimEnd('/');
            if (string.IsNullOrEmpty(baseUrl)) { onError("서버 주소가 설정되지 않았어요"); yield break; }

            var form = new List<IMultipartFormSection> { new MultipartFormFileSection("image", jpg, "catch.jpg", "image/jpeg") };
            using var req = UnityWebRequest.Post(baseUrl + "/v1/catches", form);
            req.SetRequestHeader("X-SonMat-Token", AppConfig.Token);
            req.timeout = 120; // CPU 추론은 PC가 바쁘면 1분을 넘기기도 한다
            var op = req.SendWebRequest();
            while (!op.isDone) { onUpload?.Invoke(req.uploadProgress); yield return null; }
            onUpload?.Invoke(1f);

            if (req.result != UnityWebRequest.Result.Success)
            {
                onError(req.responseCode == 401 ? "서버 접근 토큰이 맞지 않아요" : $"서버에 연결하지 못했어요 ({req.error})");
                yield break;
            }
            CatchResult result;
            try { result = JsonUtility.FromJson<CatchResult>(req.downloadHandler.text); }
            catch (Exception e) { onError("서버 응답을 읽지 못했어요: " + e.Message); yield break; }
            onDone(result);
        }

        public static IEnumerator Health(Action<bool, string> onDone)
        {
            string baseUrl = AppConfig.ServerUrl.TrimEnd('/');
            if (string.IsNullOrEmpty(baseUrl)) { onDone(false, "서버 주소가 비어 있어요"); yield break; }
            using var req = UnityWebRequest.Get(baseUrl + "/health");
            req.timeout = 10;
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success) onDone(false, req.error);
            else onDone(req.downloadHandler.text.Contains("\"models_loaded\": true") || req.downloadHandler.text.Contains("\"models_loaded\":true"), req.downloadHandler.text);
        }

        public static IEnumerator DownloadCutout(string path, Action<Texture2D> onDone, Action<string> onError)
        {
            using var req = UnityWebRequestTexture.GetTexture(AppConfig.ServerUrl.TrimEnd('/') + path, nonReadable: false);
            req.SetRequestHeader("X-SonMat-Token", AppConfig.Token);
            req.timeout = 60;
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success) { onError($"물고기 이미지를 받지 못했어요 ({req.error})"); yield break; }
            var tex = DownloadHandlerTexture.GetContent(req);
            tex.wrapMode = TextureWrapMode.Clamp;
            onDone(tex);
        }
    }
}

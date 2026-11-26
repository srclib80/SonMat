using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SonMat.Tank
{
    /// <summary>
    /// 수조 장식 목록 (상점에서 고르는 항목). ml/scripts/prepare_decor_assets.py 가
    /// Resources/Decor/decor_catalog.json 과 컷아웃 PNG를 만든다.
    /// 텍스처는 바닥에 닿는 쪽이 아래(uv.y = 0)다.
    /// </summary>
    [Serializable]
    public class DecorEntry
    {
        public string id;
        public string nameKo;
        public string category;  // branch_coral, soft_coral, kelp, rock, ...
        public string texture;   // Resources/Decor/<texture>
        public float heightCm;   // 수조에 놓았을 때 높이
        public float aspect;     // 텍스처 가로/세로
        public float sway;       // 0 = 고정(바위·산호), 1 = 크게 흔들림(해초)
        public bool shelter;     // 우럭(볼락형)이 곁에 머무는 곳
        public bool bubbles;     // 기포가 나온다 (에어스톤)
        public float tilt;       // 뒤로 눕히는 각도(도). 위에서 찍은 불가사리·조개를 바닥에 누운 것처럼
        public string credit;
        public string license;
    }

    [Serializable]
    public class DecorCatalog
    {
        public DecorEntry[] decor;

        static DecorCatalog cached;

        public static DecorCatalog Load()
        {
            if (cached != null) return cached;
            var asset = Resources.Load<TextAsset>("Decor/decor_catalog");
            cached = asset != null ? JsonUtility.FromJson<DecorCatalog>(asset.text) : null;
            if (cached?.decor == null)
            {
                Debug.LogWarning("[SonMat] 장식 카탈로그 없음: Resources/Decor/decor_catalog.json");
                cached = new DecorCatalog { decor = Array.Empty<DecorEntry>() };
            }
            return cached;
        }

        public DecorEntry Find(string id) => Array.Find(decor, d => d.id == id);
    }

    /// <summary>수조에 놓인 장식 하나의 저장 형식.</summary>
    [Serializable]
    public class PlacedDecor
    {
        public string uid;
        public string decorId;
        public float x, z;
        public bool flip;
        public float scale = 1f;

        public const float MinScale = 0.4f, MaxScale = 2.5f;
        /// <summary>예전 저장 파일에는 scale이 없다(0) → 1로 본다.</summary>
        public float Scale => scale > 0.01f ? Mathf.Clamp(scale, MinScale, MaxScale) : 1f;
    }

    /// <summary>놓인 장식 배치 (기기 로컬 저장: persistentDataPath/decor.json).</summary>
    public static class DecorLayout
    {
        [Serializable] class Data { public List<PlacedDecor> items = new(); }

        static string PathOnDisk => System.IO.Path.Combine(Application.persistentDataPath, "decor.json");

        public static List<PlacedDecor> Load()
        {
            try
            {
                if (!File.Exists(PathOnDisk)) return new List<PlacedDecor>();
                return JsonUtility.FromJson<Data>(File.ReadAllText(PathOnDisk))?.items ?? new List<PlacedDecor>();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SonMat] 장식 배치를 읽지 못함: " + e.Message);
                return new List<PlacedDecor>();
            }
        }

        public static void Save(IEnumerable<PlacedDecor> items)
        {
            try
            {
                File.WriteAllText(PathOnDisk, JsonUtility.ToJson(new Data { items = new List<PlacedDecor>(items) }, true));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SonMat] 장식 배치 저장 실패: " + e.Message);
            }
        }

        public static void Clear()
        {
            if (File.Exists(PathOnDisk)) File.Delete(PathOnDisk);
        }
    }
}

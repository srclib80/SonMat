using System;
using UnityEngine;

namespace SonMat.Tank
{
    /// <summary>
    /// ml/scripts/prepare_tank_assets.py 가 생성하는 Resources/Fish/fish_catalog.json 형식.
    /// 텍스처는 머리가 +x(오른쪽), 등이 위를 향하도록 정규화되어 있다.
    /// </summary>
    [Serializable]
    public class FishEntry
    {
        public string id;
        public string species;   // gamseongdom, ureok, gwangeo, godeungeo, nongeo
        public string archetype; // compressed, fusiform, rockfish, flatfish
        public string texture;   // Resources/Fish/<texture>
        public float lengthCm;
        public float aspect;     // 텍스처 가로/세로
        public string credit;
    }

    [Serializable]
    public class FishCatalog
    {
        public FishEntry[] fish;

        public static FishCatalog Load(string resourcePath = "Fish/fish_catalog")
        {
            var asset = Resources.Load<TextAsset>(resourcePath);
            if (asset == null)
            {
                Debug.LogError($"[SonMat] 카탈로그를 찾을 수 없음: Resources/{resourcePath}.json");
                return new FishCatalog { fish = Array.Empty<FishEntry>() };
            }
            return JsonUtility.FromJson<FishCatalog>(asset.text);
        }
    }

    public enum Archetype
    {
        Compressed, // 측편 타원형: 감성돔, 참돔
        Fusiform,   // 방추형: 고등어, 농어
        Rockfish,   // 볼락형: 우럭, 볼락
        Flatfish,   // 넙치형: 광어, 도다리
    }

    public static class ArchetypeUtil
    {
        public static Archetype Parse(string s) => s switch
        {
            "compressed" => Archetype.Compressed,
            "fusiform" => Archetype.Fusiform,
            "rockfish" => Archetype.Rockfish,
            "flatfish" => Archetype.Flatfish,
            _ => Archetype.Compressed,
        };
    }
}

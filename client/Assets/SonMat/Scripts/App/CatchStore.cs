using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SonMat.App
{
    /// <summary>내가 잡은 물고기 기록 (기기 로컬 저장: persistentDataPath/catches).</summary>
    [Serializable]
    public class CatchRecord
    {
        public string id;
        public string species;
        public string nameKo;
        public string archetype;
        public float lengthCm;
        public float aspect;
        public string caughtAt; // ISO 8601
        public string File => id + ".png";

        public string DateText()
        {
            return DateTime.TryParse(caughtAt, out var d) ? $"{d.Month}월 {d.Day}일" : "";
        }
    }

    public static class CatchStore
    {
        [Serializable] class Index { public List<CatchRecord> catches = new(); }

        static string Dir => Path.Combine(Application.persistentDataPath, "catches");
        static string IndexPath => Path.Combine(Dir, "index.json");

        public static List<CatchRecord> LoadAll()
        {
            try
            {
                if (!System.IO.File.Exists(IndexPath)) return new List<CatchRecord>();
                return JsonUtility.FromJson<Index>(System.IO.File.ReadAllText(IndexPath))?.catches ?? new List<CatchRecord>();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SonMat] 기록을 읽지 못함: " + e.Message);
                return new List<CatchRecord>();
            }
        }

        public static Texture2D LoadTexture(CatchRecord r)
        {
            var path = Path.Combine(Dir, r.File);
            if (!System.IO.File.Exists(path)) return null;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = r.id };
            tex.LoadImage(System.IO.File.ReadAllBytes(path));
            return tex;
        }

        public static void Save(CatchRecord record, Texture2D cutout)
        {
            Directory.CreateDirectory(Dir);
            System.IO.File.WriteAllBytes(Path.Combine(Dir, record.File), cutout.EncodeToPNG());
            var all = LoadAll();
            all.RemoveAll(c => c.id == record.id);
            all.Add(record);
            System.IO.File.WriteAllText(IndexPath, JsonUtility.ToJson(new Index { catches = all }, true));
        }

        public static void Clear()
        {
            if (Directory.Exists(Dir)) Directory.Delete(Dir, true);
        }
    }
}

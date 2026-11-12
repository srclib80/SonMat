using UnityEngine;

namespace SonMat.Tank
{
    /// <summary>수조 물고기의 표시용 정보 (탭하면 뜨는 카드).</summary>
    public class FishInfo : MonoBehaviour
    {
        public string species;
        public string nameKo;
        public float lengthCm;
        public string dateText;
        public string catchId;
        public bool caughtByUser;

        public static string NameKo(string species) => species switch
        {
            "gamseongdom" => "감성돔",
            "ureok" => "우럭",
            "gwangeo" => "광어",
            "godeungeo" => "고등어",
            "nongeo" => "농어",
            _ => species,
        };
    }
}

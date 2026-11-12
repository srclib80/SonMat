using UnityEditor;
using UnityEngine;

namespace SonMat.Tank.EditorTools
{
    /// <summary>Resources/Fish 아래 컷아웃 텍스처의 임포트 설정을 자동으로 맞춘다.</summary>
    public class FishTextureImporter : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            if (!assetPath.Replace('\\', '/').Contains("/Resources/Fish/")) return;
            var ti = (TextureImporter)assetImporter;
            ti.textureType = TextureImporterType.Default;
            ti.sRGBTexture = true;
            ti.alphaSource = TextureImporterAlphaSource.FromInput;
            ti.alphaIsTransparency = true; // 투명 영역 색 번짐(검은 테두리) 방지
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.mipmapEnabled = true;
            ti.maxTextureSize = 1024;
            ti.textureCompression = TextureImporterCompression.CompressedHQ;
        }
    }
}

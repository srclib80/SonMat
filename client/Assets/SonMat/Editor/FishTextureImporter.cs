using UnityEditor;
using UnityEngine;

namespace SonMat.Tank.EditorTools
{
    /// <summary>Resources 아래 수조용 텍스처의 임포트 설정을 자동으로 맞춘다.</summary>
    public class FishTextureImporter : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            var path = assetPath.Replace('\\', '/');
            var ti = (TextureImporter)assetImporter;

            if (path.Contains("/Resources/Fish/") || path.Contains("/Resources/Decor/"))
            {
                // 컷아웃: 물고기·장식
                ti.textureType = TextureImporterType.Default;
                ti.sRGBTexture = true;
                ti.alphaSource = TextureImporterAlphaSource.FromInput;
                ti.alphaIsTransparency = true; // 투명 영역 색 번짐(검은 테두리) 방지
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.mipmapEnabled = true;
                ti.maxTextureSize = 1024;
                ti.textureCompression = TextureImporterCompression.CompressedHQ;
                // 장식은 탭한 곳이 투명한지 확인해야 해서 CPU에서 읽을 수 있어야 한다
                ti.isReadable = path.Contains("/Resources/Decor/");
            }
            else if (path.Contains("/Resources/Textures/"))
            {
                // 바닥 자갈모래 등 반복 텍스처 (*_normal 은 노멀맵)
                bool normal = System.IO.Path.GetFileNameWithoutExtension(path).EndsWith("_normal");
                ti.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                ti.sRGBTexture = !normal;
                ti.wrapMode = TextureWrapMode.Repeat;
                ti.mipmapEnabled = true;
                ti.anisoLevel = 4; // 비스듬히 보이는 바닥이 뭉개지지 않게
                ti.maxTextureSize = 2048;
                ti.textureCompression = TextureImporterCompression.CompressedHQ;
            }
        }
    }
}

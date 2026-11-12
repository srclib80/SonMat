using UnityEngine;

namespace SonMat.Tank
{
    /// <summary>
    /// 2.5D 물고기 몸체: 컷아웃 사진을 격자 메시에 입히고 척추 사인파로 굽힌다.
    ///
    /// 메시 로컬 좌표: +x = 머리, +y = 등, z = 좌우(굽힘 방향).
    /// 측면 사진 한 장을 양면으로 렌더링하므로 반대쪽 면은 자동으로 미러링된다.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class FishBody : MonoBehaviour
    {
        [Header("메시 해상도")]
        [SerializeField] int segments = 32; // 머리→꼬리 방향
        [SerializeField] int rows = 6;      // 등→배 방향

        [Header("유영 파형 (몸길이 대비 비율)")]
        [Range(0f, 0.3f)] public float tailAmplitude = 0.14f;
        [Range(0f, 0.1f)] public float headAmplitude = 0.012f;
        [Tooltip("몸길이당 파장 수")] public float wavesPerBody = 0.9f;

        [Header("FishBrain이 매 프레임 설정")]
        public float frequency = 1.5f;     // Hz
        public float amplitudeScale = 1f;  // 0 = 정지, 1 = 순항

        public float Length { get; private set; }
        public float Height { get; private set; }
        public Material Material { get; private set; }

        Mesh mesh;
        Vector3[] baseVerts;
        Vector3[] verts;
        float phase;

        static readonly int WaterFogId = Shader.PropertyToID("_Fog");

        public void Build(Texture2D texture, float length, float aspect, Shader shader)
        {
            Length = length;
            Height = length / Mathf.Max(aspect, 0.01f);

            int cols = segments + 1, rws = rows + 1;
            baseVerts = new Vector3[cols * rws];
            var uvs = new Vector2[baseVerts.Length];
            for (int j = 0; j < rws; j++)
            for (int i = 0; i < cols; i++)
            {
                float u = (float)i / segments, v = (float)j / rows;
                baseVerts[j * cols + i] = new Vector3((u - 0.5f) * Length, (v - 0.5f) * Height, 0f);
                uvs[j * cols + i] = new Vector2(u, v);
            }

            var tris = new int[segments * rows * 6];
            int t = 0;
            for (int j = 0; j < rows; j++)
            for (int i = 0; i < segments; i++)
            {
                int a = j * cols + i, b = a + 1, c = a + cols, d = c + 1;
                tris[t++] = a; tris[t++] = c; tris[t++] = b;
                tris[t++] = b; tris[t++] = c; tris[t++] = d;
            }

            verts = (Vector3[])baseVerts.Clone();
            mesh = new Mesh { name = "FishBody" };
            mesh.MarkDynamic();
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            GetComponent<MeshFilter>().sharedMesh = mesh;

            Material = new Material(shader) { mainTexture = texture, name = "Fish_" + texture.name };
            GetComponent<MeshRenderer>().sharedMaterial = Material;
            phase = Random.value * Mathf.PI * 2f;
        }

        /// <summary>수조 깊이에 따른 물 색 섞임 (0~1).</summary>
        public void SetWaterFog(float fog)
        {
            if (Material != null) Material.SetFloat(WaterFogId, fog);
        }

        void LateUpdate()
        {
            if (mesh == null) return;

            phase += 2f * Mathf.PI * frequency * Time.deltaTime;
            if (phase > 1000f) phase -= 2f * Mathf.PI * 100f;

            int cols = segments + 1;
            float k = 2f * Mathf.PI * wavesPerBody;

            // 척추 굽힘: 머리(s=0)에서 꼬리(s=1)로 진행하는 파형, 진폭은 꼬리로 갈수록 커짐
            for (int i = 0; i < cols; i++)
            {
                float s = 1f - (float)i / segments; // 0 = 머리, 1 = 꼬리
                float amp = Length * Mathf.Lerp(headAmplitude, tailAmplitude, s * s) * amplitudeScale;
                float z = amp * Mathf.Sin(k * s - phase);
                // 꼬리가 옆으로 휘면 그만큼 앞뒤로 살짝 당겨져 보이도록 (길이 보존 근사)
                float pull = amp * amp / Mathf.Max(Length, 1e-4f) * 0.5f * s;
                for (int j = 0; j <= rows; j++)
                {
                    int idx = j * cols + i;
                    var p = baseVerts[idx];
                    verts[idx] = new Vector3(p.x + pull, p.y, z);
                }
            }

            mesh.vertices = verts;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }

        void OnDestroy()
        {
            if (mesh != null) Destroy(mesh);
            if (Material != null) Destroy(Material);
        }
    }
}

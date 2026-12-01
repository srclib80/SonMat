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

        [Header("입 (FishBrain 이 정한다)")]
        [Tooltip("먹이에 다가갈 때 미리 벌리는 정도 0~1")] public float mouthTarget;

        public float Length { get; private set; }
        /// <summary>입끝 위치 (텍스처 uv). 사진의 머리쪽 맨 앞 불투명 픽셀들.</summary>
        public Vector2 MouthUv { get; private set; } = new(1f, 0.5f);
        public float Height { get; private set; }
        public Material Material { get; private set; }

        Mesh mesh;
        Vector3[] baseVerts;
        Vector3[] verts;
        float phase;
        float mouth, mouthVel, breathPhase, breathRate;
        float chompT = -1f; int chompCount;
        float flutterT = -1f;

        static readonly int MouthId = Shader.PropertyToID("_Mouth");
        static readonly int MouthOpenId = Shader.PropertyToID("_MouthOpen");
        static readonly int AspectId = Shader.PropertyToID("_Aspect");
        const float ChompSec = 0.26f;

        /// <summary>먹이를 물어 삼킨다: 입을 크게 벌렸다 닫기를 times 번.</summary>
        public void Chomp(int times = 2) { chompT = 0f; chompCount = times; }

        /// <summary>파닥파닥: 잠깐 몸을 빠르게 크게 턴다 (FishBrain 이 유영 파형 대신 쓴다).</summary>
        public void Flutter(float seconds = 0.9f) { flutterT = seconds; }
        public bool Fluttering => flutterT > 0f;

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
            MouthUv = FindMouth(texture);
            Material.SetVector(MouthId, MouthUv);
            Material.SetFloat(AspectId, Mathf.Max(aspect, 0.01f));
            GetComponent<MeshRenderer>().sharedMaterial = Material;
            phase = Random.value * Mathf.PI * 2f;
            breathPhase = Random.value * Mathf.PI * 2f;
            breathRate = Random.Range(0.7f, 1.1f);
        }

        /// <summary>수조 깊이에 따른 물 색 섞임 (0~1).</summary>
        public void SetWaterFog(float fog)
        {
            if (Material != null) Material.SetFloat(WaterFogId, fog);
        }

        /// <summary>
        /// 입끝 찾기: 머리(+x, uv.x=1)쪽에서부터 열을 훑어 처음 나오는 불투명 픽셀들의 가운데 높이.
        /// 읽기 금지 텍스처도 되도록 작은 렌더 텍스처로 줄여 읽는다.
        /// </summary>
        static Vector2 FindMouth(Texture2D tex)
        {
            try
            {
                const int w = 128;
                int h = Mathf.Clamp(Mathf.RoundToInt(w * (float)tex.height / Mathf.Max(tex.width, 1)), 8, 256);
                var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(tex, rt);
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                var small = new Texture2D(w, h, TextureFormat.RGBA32, false);
                small.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                small.Apply(false);
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                var px = small.GetPixels32();
                Destroy(small);
                // 열마다 불투명 픽셀 수. 낚싯줄·지느러미 끝처럼 가는 돌출은 건너뛰고,
                // 몸 높이의 일정 비율 이상 두께가 3열 이어지는 맨 앞을 입끝으로 본다.
                var count = new int[w];
                int maxC = 1;
                for (int x = 0; x < w; x++)
                {
                    int c = 0;
                    for (int y = 0; y < h; y++) if (px[y * w + x].a > 140) c++;
                    count[x] = c;
                    maxC = Mathf.Max(maxC, c);
                }
                int need = Mathf.Max(3, Mathf.RoundToInt(maxC * 0.12f));
                for (int x = w - 1; x >= w / 2 + 2; x--)
                {
                    if (count[x] < need || count[x - 1] < need || count[x - 2] < need) continue;
                    int n = 0; float sy = 0f;
                    for (int xx = x; xx >= x - 2; xx--)
                        for (int y = 0; y < h; y++)
                            if (px[y * w + xx].a > 140) { n++; sy += y; }
                    return new Vector2((x + 0.5f) / w, (sy / n + 0.5f) / h);
                }
            }
            catch (System.Exception e) { Debug.LogWarning("[SonMat] 입 위치를 찾지 못함: " + e.Message); }
            return new Vector2(0.98f, 0.5f);
        }

        void UpdateMouth(float dt)
        {
            // 평소: 숨쉬듯 천천히 뻐끔뻐끔
            breathPhase += dt * breathRate * Mathf.PI * 2f;
            float want = Mathf.Max(mouthTarget, 0.06f + 0.1f * Mathf.Max(0f, Mathf.Sin(breathPhase)));
            if (flutterT > 0f) want = Mathf.Max(want, 0.35f + 0.25f * Mathf.Sin(Time.time * 30f)); // 파닥일 땐 헐떡
            mouth = Mathf.SmoothDamp(mouth, want, ref mouthVel, 0.12f);
            float open = mouth;
            if (chompT >= 0f)
            {
                chompT += dt;
                float k = chompT / ChompSec;
                if (k >= chompCount) chompT = -1f;
                else open = Mathf.Max(open, Mathf.Sin(Mathf.Repeat(k, 1f) * Mathf.PI)); // 크게 벌렸다 꽉 닫기
            }
            Material.SetFloat(MouthOpenId, Mathf.Clamp01(open));
        }

        void LateUpdate()
        {
            if (mesh == null) return;
            UpdateMouth(Time.deltaTime);
            float freq = frequency, ampScale = amplitudeScale, flop = 0f;
            if (flutterT > 0f)
            {
                // 파닥파닥: 아주 빠르고 크게, 끝으로 갈수록 잦아든다
                flutterT -= Time.deltaTime;
                float fk = Mathf.Clamp01(flutterT / 0.9f);
                freq = Mathf.Lerp(frequency, 7.5f, Mathf.Sqrt(fk));
                ampScale = Mathf.Lerp(amplitudeScale, 1.9f, fk);
                flop = fk; // 화면에서 보이도록 위아래로도 퍼덕인다 (몸 굽힘은 깊이 방향이라 옆에서는 잘 안 보인다)
            }
            float flopPhase = Time.time * 2f * Mathf.PI * 6f;

            phase += 2f * Mathf.PI * freq * Time.deltaTime;
            if (phase > 1000f) phase -= 2f * Mathf.PI * 100f;

            int cols = segments + 1;
            float k = 2f * Mathf.PI * wavesPerBody;

            // 척추 굽힘: 머리(s=0)에서 꼬리(s=1)로 진행하는 파형, 진폭은 꼬리로 갈수록 커짐
            for (int i = 0; i < cols; i++)
            {
                float s = 1f - (float)i / segments; // 0 = 머리, 1 = 꼬리
                float amp = Length * Mathf.Lerp(headAmplitude, tailAmplitude, s * s) * ampScale;
                float z = amp * Mathf.Sin(k * s - phase);
                // 꼬리가 옆으로 휘면 그만큼 앞뒤로 살짝 당겨져 보이도록 (길이 보존 근사)
                float pull = amp * amp / Mathf.Max(Length, 1e-4f) * 0.5f * s;
                float dy = flop > 0f ? flop * Length * 0.13f * Mathf.Sin(flopPhase - s * 2.4f) * (0.2f + s * s) : 0f;
                for (int j = 0; j <= rows; j++)
                {
                    int idx = j * cols + i;
                    var p = baseVerts[idx];
                    verts[idx] = new Vector3(p.x + pull, p.y + dy, z);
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

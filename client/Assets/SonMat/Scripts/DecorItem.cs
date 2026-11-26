using UnityEngine;

namespace SonMat.Tank
{
    /// <summary>
    /// 수조 바닥에 세운 장식 하나: 컷아웃을 세로 격자 메시에 입히고(위쪽이 흔들림), 아래에 그림자를 깐다.
    /// 피벗은 바닥 가운데. 좌우 뒤집기는 x 스케일 -1 (양면 렌더링).
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class DecorItem : MonoBehaviour
    {
        Vector3 shadowScale, shadowOffset;
        public DecorEntry Entry { get; private set; }
        public PlacedDecor Placed { get; private set; }
        public Texture2D Texture { get; private set; }
        public float Width { get; private set; }
        public float Height { get; private set; }
        /// <summary>크기 조절을 반영한 실제 폭·높이 (월드).</summary>
        public float WorldWidth => Width * Placed.Scale;
        public float WorldHeight => Height * Placed.Scale;

        Material mat;
        Transform shadow;
        ParticleSystem bubbles;

        static readonly int FogId = Shader.PropertyToID("_Fog");
        static readonly int HighlightId = Shader.PropertyToID("_Highlight");

        const int Cols = 6, Rows = 14;
        const float SinkRatio = 0.04f; // 아래쪽 일부를 모래에 묻는다

        public void Build(DecorEntry entry, PlacedDecor placed, Texture2D tex, Shader shader, Shader shadowShader, Color waterColor)
        {
            Entry = entry;
            Placed = placed;
            Texture = tex;
            Height = entry.heightCm * 0.1f;
            Width = Height * Mathf.Max(entry.aspect, 0.05f);

            var verts = new Vector3[(Cols + 1) * (Rows + 1)];
            var uvs = new Vector2[verts.Length];
            for (int j = 0; j <= Rows; j++)
            for (int i = 0; i <= Cols; i++)
            {
                float u = (float)i / Cols, v = (float)j / Rows;
                verts[j * (Cols + 1) + i] = new Vector3((u - 0.5f) * Width, v * Height - Height * SinkRatio, 0f);
                uvs[j * (Cols + 1) + i] = new Vector2(u, v);
            }
            var tris = new int[Cols * Rows * 6];
            int t = 0;
            for (int j = 0; j < Rows; j++)
            for (int i = 0; i < Cols; i++)
            {
                int a = j * (Cols + 1) + i, b = a + 1, c = a + Cols + 1, d = c + 1;
                tris[t++] = a; tris[t++] = c; tris[t++] = b;
                tris[t++] = b; tris[t++] = c; tris[t++] = d;
            }
            var mesh = new Mesh { name = "Decor_" + entry.id, vertices = verts, uv = uvs, triangles = tris };
            mesh.RecalculateBounds();
            // 흔들림으로 경계 밖으로 나가도 잘리지 않게
            mesh.bounds = new Bounds(mesh.bounds.center, mesh.bounds.size + new Vector3(Height * 0.3f, 0f, Height * 0.2f));
            GetComponent<MeshFilter>().sharedMesh = mesh;

            mat = new Material(shader) { name = "Decor_" + entry.id };
            mat.mainTexture = tex;
            mat.SetColor("_WaterColor", waterColor);
            mat.SetFloat("_Height", Height);
            mat.SetFloat("_Sway", Mathf.Clamp01(entry.sway));
            mat.SetFloat("_SwayPhase", Random.Range(0f, 6.28f));
            GetComponent<MeshRenderer>().sharedMaterial = mat;

            // 그림자: 바닥 위에 눕힌 타원
            var sh = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(sh.GetComponent<Collider>());
            sh.name = "Shadow";
            shadow = sh.transform;
            shadow.SetParent(transform, false);
            float depth = entry.tilt > 1f ? Height * Mathf.Sin(entry.tilt * Mathf.Deg2Rad) : 0f; // 누운 것은 앞뒤로 길다
            shadowScale = new Vector3(Width * 1.15f, Mathf.Clamp(Width * 0.45f, 0.8f, 3.2f) + depth, 1f);
            shadowOffset = new Vector3(0f, 0.02f, 0.1f + depth * 0.5f);

            // 뒤로 눕히기 (위쪽이 +z, 카메라 반대쪽으로)
            transform.localRotation = Quaternion.Euler(Mathf.Clamp(entry.tilt, 0f, 85f), 0f, 0f);
            sh.GetComponent<MeshRenderer>().sharedMaterial = new Material(shadowShader);

            if (entry.bubbles) bubbles = FishTank.Instance != null ? FishTank.Instance.CreateBubbles(transform, new Vector3(0f, Height * 0.6f, 0f)) : null;

            ApplyTransform();
        }

        /// <summary>뒤집기·크기를 반영한다.</summary>
        public void ApplyTransform()
        {
            float s = Placed.Scale;
            transform.localScale = new Vector3(Placed.flip ? -s : s, s, s);
            PlaceShadow();
        }

        /// <summary>그림자는 장식이 기울거나 뒤집혀도 바닥에 수평으로 깐다.</summary>
        public void PlaceShadow()
        {
            if (shadow == null) return;
            shadow.rotation = Quaternion.Euler(90f, 0f, 0f);
            float s = Placed.Scale;
            shadow.position = transform.position + shadowOffset * s;
            var ls = transform.lossyScale;
            shadow.localScale = new Vector3(shadowScale.x * s / Mathf.Abs(ls.x), shadowScale.y * s / Mathf.Abs(ls.y), 1f);
        }

        public void SetFog(float fog) => mat.SetFloat(FogId, fog);

        public void SetHighlight(bool on) => mat.SetFloat(HighlightId, on ? 1f : 0f);

        /// <summary>시선이 장식 면의 불투명한 곳에 닿는지 (닿으면 거리 t).</summary>
        public bool Raycast(Ray ray, out float t)
        {
            var plane = new Plane(transform.forward, transform.position);
            if (!plane.Raycast(ray, out t)) return false;
            return HitsOpaque(ray.GetPoint(t));
        }

        /// <summary>월드 점을 텍스처 uv로 바꿔 알파를 본다 (텍스처가 읽기 가능해야 함).</summary>
        public bool HitsOpaque(Vector3 worldPoint)
        {
            Vector3 local = transform.InverseTransformPoint(worldPoint);
            float u = local.x / Width + 0.5f;
            float v = (local.y + Height * SinkRatio) / Height;
            if (u < 0f || u > 1f || v < 0f || v > 1f) return false;
            if (!Texture.isReadable) return true;
            return Texture.GetPixelBilinear(u, v).a > 0.3f;
        }

        void OnDestroy()
        {
            if (mat != null) Destroy(mat);
            var mf = GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) Destroy(mf.sharedMesh);
            if (bubbles != null) Destroy(bubbles.gameObject);
        }
    }
}

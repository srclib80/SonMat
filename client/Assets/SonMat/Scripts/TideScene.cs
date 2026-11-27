using System;
using System.Collections.Generic;
using SonMat.App;
using UnityEngine;
using Random = UnityEngine.Random;

namespace SonMat.Tank
{
    /// <summary>
    /// '물때' 화면: 바닷가 단면. 지금 조위에 맞춰 물이 차오르고 빠지며(썰물이면 바닥이 드러남),
    /// 날씨(비·눈·바람·구름·번개)와 낮·밤(해·노을·별·음력에 맞춘 달 모양)을 보여준다.
    /// 수조와 같은 카메라를 쓰되 멀리 떨어진 곳(x=1000)에 만들어, 켜져 있는 동안 카메라를 가져온다.
    /// </summary>
    public class TideScene : MonoBehaviour
    {
        public static TideScene Instance { get; private set; }

        static readonly Vector3 Origin = new(1000f, 0f, 0f);
        const float ViewW = 24f, ViewH = 12f, Fov = 38f, CamPitch = 9f, CamYLand = 2.6f;
        const float LowY = -2.9f, HighY = 0.7f; // 하루 간조·만조가 화면에서 오는 높이

        Transform root;
        Camera cam;
        Material skyMat, waterMat, bedMat;
        Transform water;
        Mesh frontMesh;
        readonly List<Vector3> frontVerts = new();
        readonly List<Material> decorMats = new();
        ParticleSystem rain, snow, streaks, spray;
        readonly List<float> decorSway = new();                 // decorMats 와 같은 순서, 기본 흔들림
        readonly List<Vector3> sprayRocks = new();              // 파도가 부딪히는 바위 (x, z, 높이)
        readonly List<float> sprayLastPhase = new();
        Material staffMat;
        float staffBottom;
        float unitsPerM = 1f;   // 화면 단위 / 실제 m (눈금 막대·물높이·파도에 같이 쓴다)
        float tideRangeM = 1.8f;

        Conditions data;
        float camY = CamYLand, viewTopY = 8f;

        /// <summary>세로 화면에서 위·아래 UI 가 덮는 비율. 물가를 남는 영역에 둔다.</summary>
        public float PortraitTopInset01 = 0.38f, PortraitBottomInset01 = 0.24f;
        float levelY = (LowY + HighY) * 0.5f, levelVel;
        float flashT = -10f, nextFlash;

        // 테스트·미리보기용 강제 값 (실행 인자 -testTide 0~1, -testWeather rain|snow|sleet|wind|storm, -testHour 0~24)
        public float? ForceLevel01;
        public string ForceWeather;
        public float? ForceHour;
        public int? ForceLunarDay;
        public float? ForceWaveH, ForceWind; // -testWave m, -testWind m/s

        /// <summary>파고 표현 (m 기준).</summary>
        public static string SeaStateName(float waveH) =>
            waveH < 0.5f ? "잔잔" : waveH < 1.5f ? "보통" : waveH < 3f ? "높음" : "매우 높음";

        /// <summary>기상청 바람 세기 구분 (m/s).</summary>
        public static string WindStrengthName(float ms) =>
            ms < 4f ? "약함" : ms < 9f ? "약간 강함" : ms < 14f ? "강함" : "매우 강함";

        /// <summary>파고 → 바다 상태 0(잔잔)..1(폭풍)</summary>
        static float SeaState(float waveH) => Mathf.Clamp01(Mathf.Sqrt(Mathf.Max(waveH, 0f) / 3.5f));

        public bool Visible => root != null && root.gameObject.activeSelf;
        public Conditions Data => data;

        void Awake() => Instance = this;

        public static TideScene Ensure()
        {
            if (Instance != null) return Instance;
            var go = new GameObject("TideScene");
            var s = go.AddComponent<TideScene>();
            s.Build();
            return s;
        }

        public void Show(bool on)
        {
            root.gameObject.SetActive(on);
            var tank = FishTank.Instance;
            if (tank != null)
            {
                if (on) tank.ClearFocus(instant: true);
                tank.OwnsCamera = !on;
            }
        }

        public void SetData(Conditions c) => data = c;

        // ================================================================ 조위 계산 (UI 도 쓴다)

        public static long NowUnix => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        /// <summary>그 시각 조위(cm). 만조·간조 사이는 코사인으로 잇는다 (실제 조석 곡선에 가깝다).</summary>
        public static bool HeightAt(Conditions c, long t, out float h)
        {
            h = 0f;
            if (c?.tide == null) return false;
            var ex = c.tide.extremes;
            if (ex != null)
                for (int i = 0; i + 1 < ex.Length; i++)
                    if (ex[i].t <= t && t <= ex[i + 1].t)
                    {
                        float f = (t - ex[i].t) / (float)Mathf.Max(1, ex[i + 1].t - ex[i].t);
                        h = Mathf.Lerp(ex[i].h, ex[i + 1].h, (1f - Mathf.Cos(f * Mathf.PI)) * 0.5f);
                        return true;
                    }
            var ts = c.tide.t; var hs = c.tide.h;
            if (ts == null || hs == null || ts.Length < 2) return false;
            for (int i = 0; i + 1 < ts.Length; i++)
                if (ts[i] <= t && t <= ts[i + 1])
                {
                    h = Mathf.Lerp(hs[i], hs[i + 1], (t - ts[i]) / (float)Mathf.Max(1, ts[i + 1] - ts[i]));
                    return true;
                }
            return false;
        }

        /// <summary>지금 전후 만조·간조로 정한 하루 물높이 범위(cm).</summary>
        public static void DayRange(Conditions c, long t, out float lo, out float hi)
        {
            lo = float.MaxValue; hi = float.MinValue;
            if (c?.tide?.extremes != null)
                foreach (var e in c.tide.extremes)
                    if (Math.Abs(e.t - t) < 15 * 3600) { lo = Mathf.Min(lo, e.h); hi = Mathf.Max(hi, e.h); }
            if (lo > hi && c?.tide?.h != null)
                foreach (var v in c.tide.h) { lo = Mathf.Min(lo, v); hi = Mathf.Max(hi, v); }
            if (lo > hi) { lo = 0; hi = 1; }
            if (hi - lo < 20f) { float m = (hi + lo) * 0.5f; lo = m - 10f; hi = m + 10f; }
        }

        public static float Level01(Conditions c, long t)
        {
            if (!HeightAt(c, t, out float h)) return 0.5f;
            DayRange(c, t, out float lo, out float hi);
            return Mathf.Clamp01((h - lo) / (hi - lo));
        }

        /// <summary>밀물(물이 들어오는 중)이면 true.</summary>
        public static bool Rising(Conditions c, long t)
        {
            HeightAt(c, t - 600, out float a);
            HeightAt(c, t + 600, out float b);
            return b >= a;
        }

        public static TideExtreme NextExtreme(Conditions c, long t, string type = null, int skip = 0)
        {
            if (c?.tide?.extremes == null) return null;
            foreach (var e in c.tide.extremes)
                if (e.t > t && (type == null || e.type == type))
                {
                    if (skip-- > 0) continue;
                    return e;
                }
            return null;
        }

        // ================================================================ 해·달

        /// <summary>해 고도(도). NOAA 간이식.</summary>
        public static float SunElevation(DateTimeOffset utc, float lat, float lon, out float hourAngle)
        {
            double jd = utc.ToUnixTimeSeconds() / 86400.0 + 2440587.5;
            double n = jd - 2451545.0;
            double L = (280.46 + 0.9856474 * n) % 360.0;
            double g = (357.528 + 0.9856003 * n) % 360.0 * Mathf.Deg2Rad;
            double lambda = (L + 1.915 * Math.Sin(g) + 0.02 * Math.Sin(2 * g)) * Mathf.Deg2Rad;
            double eps = 23.439 * Mathf.Deg2Rad;
            double dec = Math.Asin(Math.Sin(eps) * Math.Sin(lambda));
            double ra = Math.Atan2(Math.Cos(eps) * Math.Sin(lambda), Math.Cos(lambda));
            double gmst = (280.46061837 + 360.98564736629 * n) % 360.0;
            double ha = (gmst + lon) * Mathf.Deg2Rad - ra;
            ha = Math.Atan2(Math.Sin(ha), Math.Cos(ha));
            hourAngle = (float)(ha * Mathf.Rad2Deg);
            double la = lat * Mathf.Deg2Rad;
            double el = Math.Asin(Math.Sin(la) * Math.Sin(dec) + Math.Cos(la) * Math.Cos(dec) * Math.Cos(ha));
            return (float)(el * Mathf.Rad2Deg);
        }

        static float SunDeclination(DateTimeOffset utc)
        {
            double n = utc.ToUnixTimeSeconds() / 86400.0 + 2440587.5 - 2451545.0;
            double L = (280.46 + 0.9856474 * n) % 360.0, g = (357.528 + 0.9856003 * n) % 360.0 * Mathf.Deg2Rad;
            double lam = (L + 1.915 * Math.Sin(g) + 0.02 * Math.Sin(2 * g)) * Mathf.Deg2Rad;
            return (float)(Math.Asin(Math.Sin(23.439 * Mathf.Deg2Rad) * Math.Sin(lam)) * Mathf.Rad2Deg);
        }

        /// <summary>음력 날짜 → 달 위상 0(삭)~0.5(망)~1.</summary>
        public static float MoonPhase(int lunarDay, float hourOfDay) =>
            Mathf.Repeat((lunarDay - 1 + hourOfDay / 24f) / 29.53f, 1f);

        public static string MoonName(int lunarDay) => lunarDay switch
        {
            <= 1 => "삭 (달이 안 보여요)",
            <= 6 => "초승달",
            <= 9 => "상현달",
            <= 13 => "차오르는 달",
            <= 16 => "보름달",
            <= 21 => "기우는 달",
            <= 24 => "하현달",
            <= 28 => "그믐달",
            _ => "삭 무렵",
        };

        // ================================================================ 만들기

        static float BedBase(float x) => -2.1f + 3.7f * (float)Math.Tanh((x - 3.5f) / 6.5f);
        const float ShoreSlope = 0.32f; // 뒤로 갈수록 해안선이 오른쪽으로 비껴간다
        static float BedY(float x, float z) =>
            BedBase(x - ShoreSlope * z) + (Mathf.PerlinNoise(x * 0.35f + 3.3f, z * 0.35f + 1.7f) - 0.5f) * 0.5f;

        /// <summary>물높이 y 에서 z=0 의 해안선 x (BedBase 역함수).</summary>
        static float ShoreX(float y)
        {
            float t = Mathf.Clamp((y + 2.1f) / 3.7f, -0.995f, 0.995f);
            return 3.5f + 6.5f * 0.5f * Mathf.Log((1f + t) / (1f - t));
        }

        void Build()
        {
            cam = Camera.main;
            root = new GameObject("TideRoot").transform;
            root.SetParent(transform, false);
            root.position = Origin;

            var gravel = Resources.Load<Texture2D>("Textures/gravel");
            var gravelN = Resources.Load<Texture2D>("Textures/gravel_normal");

            // 하늘
            skyMat = new Material(Shader.Find("SonMat/TideSky"));
            var sky = Quad("Sky", new Vector3(0f, 10f, 160f), new Vector3(520f, 240f, 1f));
            sky.GetComponent<MeshRenderer>().sharedMaterial = skyMat;

            // 바닥 (윗면 + 앞 단면)
            bedMat = new Material(Shader.Find("SonMat/TideBed"));
            bedMat.SetTexture("_MainTex", gravel);
            bedMat.SetTexture("_BumpMap", gravelN);
            BuildBed();

            // 물 (수면 + 앞 단면). 높이는 transform.y 로 움직인다.
            waterMat = new Material(Shader.Find("SonMat/TideWater"));
            water = new GameObject("Water").transform;
            water.SetParent(root, false);
            AddMesh("Surface", water, BuildWaterSurface(), waterMat);
            frontMesh = BuildWaterFront();
            AddMesh("Front", water, frontMesh, waterMat);

            // 바위·해초·불가사리 (장식 사진 재사용). 물이 빠지면 드러난다.
            PlaceDecor("rock_standing", 9.6f, 0.7f, 2.6f, 0f);
            PlaceDecor("rock_basalt", 3.2f, 1.6f, 1.7f, 0f);
            PlaceDecor("rock_round", -3.5f, 2.6f, 2.0f, 0f);
            PlaceDecor("sargassum_bead", 1.2f, 0.9f, 2.2f, 0.7f);
            PlaceDecor("kelp_palm", -6.5f, 1.2f, 3.2f, 0.6f);
            PlaceDecor("sargassum_branch", 4.6f, 2.3f, 1.6f, 0.6f);
            PlaceDecor("starfish_orange", 5.4f, 0.5f, 0.55f, 0f);
            PlaceDecor("urchin_red", 2.2f, 0.4f, 0.45f, 0f);
            PlaceDecor("scallop_white", 6.6f, 0.4f, 0.4f, 0f);
            BuildTideStaff(3.0f, 0.4f);

            // 날씨 입자
            rain = MakeParticles("Rain", 5000);
            snow = MakeParticles("Snow", 6000);
            streaks = MakeParticles("WindStreaks", 300);
            spray = MakeParticles("Spray", 1500);
            {
                var main = spray.main;
                main.gravityModifier = 1.1f;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.7f, 1.5f);
                var col = spray.colorOverLifetime;
                col.enabled = true;
                var g = new Gradient();
                g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                          new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.5f), new GradientAlphaKey(0f, 1f) });
                col.color = g;
                var sz = spray.sizeOverLifetime;
                sz.enabled = true;
                sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 1.6f));
                spray.GetComponent<ParticleSystemRenderer>().renderMode = ParticleSystemRenderMode.Billboard;
                spray.Play();
            }

            root.gameObject.SetActive(false);
        }

        GameObject Quad(string name, Vector3 pos, Vector3 scale)
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(q.GetComponent<Collider>());
            q.name = name;
            q.transform.SetParent(root, false);
            q.transform.localPosition = pos;
            q.transform.localScale = scale;
            return q;
        }

        static void AddMesh(string name, Transform parent, Mesh mesh, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        void BuildBed()
        {
            const int nx = 200, nz = 46;
            float x0 = -34f, x1 = 34f;
            var v = new List<Vector3>();
            var tris = new List<int>();
            for (int j = 0; j < nz; j++)
            {
                float zt = j / (float)(nz - 1);
                float z = Mathf.Pow(zt, 1.8f) * 70f; // 앞쪽에 정점을 몰아서
                for (int i = 0; i < nx; i++)
                {
                    float x = Mathf.Lerp(x0, x1, i / (float)(nx - 1)) + z * ShoreSlope * 0.5f;
                    v.Add(new Vector3(x, BedY(x, z), z));
                }
            }
            for (int j = 0; j + 1 < nz; j++)
                for (int i = 0; i + 1 < nx; i++)
                {
                    int a = j * nx + i, b = a + 1, c = a + nx, d = c + 1;
                    tris.AddRange(new[] { a, c, b, b, c, d });
                }
            var top = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            top.SetVertices(v); top.SetTriangles(tris, 0); top.RecalculateNormals();
            AddMesh("BedTop", root, top, bedMat);

            // 앞 단면
            v.Clear(); tris.Clear();
            var nrm = new List<Vector3>();
            for (int i = 0; i < nx; i++)
            {
                float x = Mathf.Lerp(x0, x1, i / (float)(nx - 1));
                v.Add(new Vector3(x, -40f, 0f)); v.Add(new Vector3(x, BedY(x, 0f), 0f));
                nrm.Add(Vector3.back); nrm.Add(Vector3.back);
            }
            for (int i = 0; i + 1 < nx; i++)
            {
                int a = i * 2;
                tris.AddRange(new[] { a, a + 1, a + 2, a + 2, a + 1, a + 3 });
            }
            var front = new Mesh();
            front.SetVertices(v); front.SetNormals(nrm); front.SetTriangles(tris, 0);
            AddMesh("BedFront", root, front, bedMat);
        }

        static Mesh BuildWaterSurface()
        {
            const int nx = 160, nz = 50;
            var v = new List<Vector3>(); var col = new List<Color>(); var tris = new List<int>();
            for (int j = 0; j < nz; j++)
            {
                float z = Mathf.Pow(j / (float)(nz - 1), 2f) * 150f;
                for (int i = 0; i < nx; i++)
                {
                    v.Add(new Vector3(Mathf.Lerp(-60f, 60f, i / (float)(nx - 1)) + z * 0.6f * (i / (float)(nx - 1) - 0.5f) * 2f, 0f, z));
                    col.Add(new Color(1f, 0f, 0f, 1f));
                }
            }
            for (int j = 0; j + 1 < nz; j++)
                for (int i = 0; i + 1 < nx; i++)
                {
                    int a = j * nx + i, b = a + 1, c = a + nx, d = c + 1;
                    tris.AddRange(new[] { a, c, b, b, c, d });
                }
            var m = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            m.SetVertices(v); m.SetColors(col); m.SetTriangles(tris, 0);
            m.bounds = new Bounds(new Vector3(0, 0, 75), new Vector3(400, 20, 160));
            return m;
        }

        /// <summary>앞 단면의 물은 바닥 단면 위쪽(물속 부분)에만 그린다. 물높이가 바뀔 때마다 아래 정점을 바닥선에 맞춘다.</summary>
        void UpdateWaterFront()
        {
            frontMesh.GetVertices(frontVerts);
            for (int i = 0; i < frontVerts.Count; i += 2)
            {
                float x = frontVerts[i].x;
                float bed = BedY(x, 0f) - levelY; // 물 기준 바닥 높이
                frontVerts[i] = new Vector3(x, Mathf.Min(bed, 0f), -0.02f);
            }
            frontMesh.SetVertices(frontVerts);
        }

        static Mesh BuildWaterFront()
        {
            const int nx = 240;
            var v = new List<Vector3>(); var col = new List<Color>(); var tris = new List<int>();
            for (int i = 0; i < nx; i++)
            {
                float x = Mathf.Lerp(-60f, 60f, i / (float)(nx - 1));
                v.Add(new Vector3(x, -16f, -0.02f)); col.Add(new Color(0f, 1f, 0f, 1f));
                v.Add(new Vector3(x, 0f, -0.02f)); col.Add(new Color(1f, 1f, 0f, 1f));
            }
            for (int i = 0; i + 1 < nx; i++)
            {
                int a = i * 2;
                tris.AddRange(new[] { a, a + 1, a + 2, a + 2, a + 1, a + 3 });
            }
            var m = new Mesh();
            m.SetVertices(v); m.SetColors(col); m.SetTriangles(tris, 0);
            m.bounds = new Bounds(new Vector3(0, -6, 0), new Vector3(200, 30, 2));
            return m;
        }

        void PlaceDecor(string id, float x, float z, float height, float sway)
        {
            var tex = Resources.Load<Texture2D>("Decor/" + id);
            if (tex == null) return;
            float w = height * tex.width / (float)tex.height;
            var mesh = new Mesh();
            mesh.SetVertices(new List<Vector3> { new(-w / 2, 0, 0), new(w / 2, 0, 0), new(-w / 2, height, 0), new(w / 2, height, 0) });
            mesh.SetUVs(0, new List<Vector2> { new(0, 0), new(1, 0), new(0, 1), new(1, 1) });
            mesh.SetTriangles(new[] { 0, 2, 1, 1, 2, 3 }, 0);
            var mat = new Material(Shader.Find("SonMat/DecorUnlit"));
            mat.SetTexture("_MainTex", tex);
            mat.SetFloat("_Height", height);
            mat.SetFloat("_Sway", sway);
            mat.SetFloat("_SwayPhase", Random.Range(0f, 6f));
            mat.SetFloat("_CausticStrength", 0f);
            decorMats.Add(mat);
            decorSway.Add(sway);
            if (id.StartsWith("rock")) { sprayRocks.Add(new Vector3(x, z, height)); sprayLastPhase.Add(0f); }
            var go = new GameObject("Decor_" + id);
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(x, BedY(x, z) - height * 0.08f, z);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        }

        /// <summary>조위 눈금 막대 (빨강·흰 띠, 50cm 간격처럼 보이게).</summary>
        void BuildTideStaff(float x, float z)
        {
            var tex = new Texture2D(8, 64, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
            for (int y = 0; y < 64; y++)
                for (int i = 0; i < 8; i++)
                {
                    bool red = (y / 8) % 2 == 0;
                    bool edge = i == 0 || i == 7;
                    var c = red ? new Color(0.85f, 0.18f, 0.15f) : new Color(0.95f, 0.95f, 0.92f);
                    tex.SetPixel(i, y, edge ? c * 0.7f : c);
                }
            tex.Apply();
            float bottom = BedY(x, z) - 0.3f, top = HighY + 1.6f, h = top - bottom;
            var mesh = new Mesh();
            float w = 0.16f;
            mesh.SetVertices(new List<Vector3> { new(-w, 0, 0), new(w, 0, 0), new(-w, h, 0), new(w, h, 0) });
            mesh.SetUVs(0, new List<Vector2> { new(0, 0), new(1, 0), new(0, h), new(1, h) }); // v = 높이(단위), 눈금 간격은 매 프레임 실제 m 에 맞춘다
            mesh.SetTriangles(new[] { 0, 2, 1, 1, 2, 3 }, 0);
            var mat = new Material(Shader.Find("SonMat/DecorUnlit"));
            mat.SetTexture("_MainTex", tex);
            mat.SetFloat("_Height", h);
            mat.SetFloat("_CausticStrength", 0f);
            decorMats.Add(mat);
            decorSway.Add(0f);
            staffMat = mat;
            staffBottom = bottom;
            var go = new GameObject("TideStaff");
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(x, bottom, z);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        }

        ParticleSystem MakeParticles(string name, int max)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(0f, 12f, 8f);
            go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f); // 로컬 +z → 아래
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.maxParticles = max;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.playOnAwake = false;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(70f, 22f, 0.5f); // x 폭, y=깊이(z방향), 아래로 방출
            var em = ps.emission; em.rateOverTime = 0f;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = new Material(Shader.Find("SonMat/WeatherParticle"));
            return ps;
        }

        // ================================================================ 매 프레임

        void LateUpdate()
        {
            if (cam == null) cam = Camera.main;
            if (!Visible || cam == null) return;
            FitCamera();

            long now = NowUnix;
            var w = data?.weather;
            float lat = data != null && data.lat != 0 ? data.lat : 35f, lon = data != null && data.lon != 0 ? data.lon : 128f;

            // ---- 날씨 값 (테스트용 강제 값 우선)
            string precip = w?.precip ?? "none";
            float rainMm = w != null ? Mathf.Max(0f, w.rain_mm) : 0f;
            float wind = w != null ? Mathf.Max(0f, w.wind_speed) : 2f;
            float windDir = w?.wind_dir ?? 270f;
            float cloud = w?.cloud ?? 0.3f;
            float waveH = w != null && w.wave_height > -100 ? w.wave_height : 0.4f;
            bool lightning = w != null && w.lightning;
            switch (ForceWeather)
            {
                case "rain": precip = "rain"; rainMm = 4f; cloud = 0.95f; wind = 4f; break;
                case "storm": precip = "rain"; rainMm = 12f; cloud = 1f; wind = 14f; windDir = 270f; waveH = 2.5f; lightning = true; break;
                case "snow": precip = "snow"; rainMm = 1.5f; cloud = 0.9f; wind = 2.5f; break;
                case "sleet": precip = "sleet"; rainMm = 2f; cloud = 0.95f; wind = 5f; break;
                case "wind": precip = "none"; cloud = 0.4f; wind = 13f; windDir = 280f; waveH = 2f; break;
                case "clear": precip = "none"; cloud = 0.05f; wind = 1.5f; waveH = 0.2f; break;
            }
            if (ForceWaveH.HasValue) waveH = ForceWaveH.Value;
            if (ForceWind.HasValue) wind = ForceWind.Value;
            // 바람 동서 성분 (+ 면 화면 오른쪽으로 분다: 서풍). 풍향은 '불어오는' 방향.
            float u = -Mathf.Sin(windDir * Mathf.Deg2Rad) * wind;
            if (Mathf.Abs(u) < wind * 0.35f) u = Mathf.Sign(u == 0 ? 1 : u) * wind * 0.35f; // 남·북풍도 조금은 옆으로 보이게

            // ---- 시간·해·달
            var utc = DateTimeOffset.UtcNow;
            if (ForceHour.HasValue)
            {
                var k = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(9));
                utc = new DateTimeOffset(k.Year, k.Month, k.Day, 0, 0, 0, TimeSpan.FromHours(9)).AddHours(ForceHour.Value).ToUniversalTime();
            }
            float sunEl = SunElevation(utc, lat, lon, out float sunHa);
            float kstHour = (float)utc.ToOffset(TimeSpan.FromHours(9)).TimeOfDay.TotalHours;
            int lday = ForceLunarDay ?? (data != null && data.lunar_day > 0 ? data.lunar_day : 15);
            float phase = MoonPhase(lday, kstHour);
            // 달은 해보다 위상각만큼 늦게 뜬다 (같은 적위로 근사)
            float moonHa = Mathf.Repeat(sunHa - phase * 360f + 180f, 360f) - 180f;
            float la = lat * Mathf.Deg2Rad, dec = SunDeclination(utc) * Mathf.Deg2Rad;
            float moonEl = Mathf.Asin(Mathf.Sin(la) * Mathf.Sin(dec) + Mathf.Cos(la) * Mathf.Cos(dec) * Mathf.Cos(moonHa * Mathf.Deg2Rad)) * Mathf.Rad2Deg;

            float day = Mathf.Clamp01((sunEl + 4f) / 14f);            // 0 밤 ~ 1 낮
            float golden = Mathf.Clamp01(1f - Mathf.Abs(sunEl - 2f) / 9f); // 해 뜰·질 무렵
            float wetSky = precip != "none" ? 1f : 0f;
            float overcast = Mathf.Clamp01(Mathf.Max(cloud, wetSky * 0.9f));

            // 하늘 색
            Color dayTop = new(0.22f, 0.5f, 0.88f), dayHor = new(0.72f, 0.86f, 0.96f);
            Color nightTop = new(0.015f, 0.03f, 0.08f), nightHor = new(0.05f, 0.09f, 0.17f);
            Color goldTop = new(0.32f, 0.36f, 0.62f), goldHor = new(1f, 0.62f, 0.38f);
            Color greyTop = new(0.42f, 0.46f, 0.52f), greyHor = new(0.62f, 0.66f, 0.7f);
            Color top = Color.Lerp(nightTop, dayTop, day), hor = Color.Lerp(nightHor, dayHor, day);
            top = Color.Lerp(top, goldTop, golden * 0.6f * (1f - overcast * 0.7f));
            hor = Color.Lerp(hor, goldHor, golden * 0.75f * (1f - overcast * 0.7f));
            float greyK = overcast * 0.75f;
            top = Color.Lerp(top, greyTop * Mathf.Lerp(0.12f, 1f, day), greyK);
            hor = Color.Lerp(hor, greyHor * Mathf.Lerp(0.12f, 1f, day), greyK);

            // 번개
            if (lightning)
            {
                if (Time.time > nextFlash) { flashT = Time.time; nextFlash = Time.time + Random.Range(3f, 9f); }
            }
            float sinceFlash = Time.time - flashT;
            float flash = sinceFlash < 0.5f ? (sinceFlash < 0.08f || (sinceFlash > 0.16f && sinceFlash < 0.22f) ? 1f : 0.25f) : 0f;

            Vector3 rootPos = root.position;
            float horizonY = rootPos.y + camY; // 눈높이
            skyMat.SetColor("_Top", top);
            skyMat.SetColor("_Horizon", hor);
            skyMat.SetFloat("_HorizonY", horizonY);
            skyMat.SetFloat("_CloudCover", overcast);
            Color cloudLit = Color.Lerp(new Color(0.16f, 0.18f, 0.24f), Color.white, day);
            cloudLit = Color.Lerp(cloudLit, new Color(1f, 0.78f, 0.62f), golden * 0.5f);
            skyMat.SetColor("_CloudColor", Color.Lerp(cloudLit, cloudLit * 0.78f, wetSky));
            skyMat.SetColor("_CloudShade", Color.Lerp(new Color(0.08f, 0.09f, 0.12f), new Color(0.55f, 0.58f, 0.64f), day) * Mathf.Lerp(1f, 0.75f, wetSky));
            skyMat.SetFloat("_WindX", u * 0.004f);
            skyMat.SetFloat("_Stars", Mathf.Clamp01(1f - day * 1.6f) * (1f - overcast));
            skyMat.SetFloat("_Flash", flash * 0.6f);

            // 해·달 하늘 위치: 남쪽을 바라본다고 보고 동쪽(뜨는 쪽)이 왼쪽
            float spread = cam.aspect >= 1f ? 55f : 26f, sx0 = cam.aspect >= 1f ? 0f : 2.5f;
            Vector2 SkyPos(float ha, float el) => new(rootPos.x + sx0 + Mathf.Clamp(ha / 90f, -1.4f, 1.4f) * spread, horizonY + Mathf.Clamp(el, -10f, 70f) * 0.42f);
            var sp = SkyPos(sunHa, sunEl);
            skyMat.SetVector("_SunPos", new Vector4(sp.x, sp.y, 0, 0));
            skyMat.SetFloat("_SunAmt", Mathf.Clamp01((sunEl + 2f) / 6f) * (1f - overcast * 0.9f));
            var mp = SkyPos(moonHa, moonEl);
            skyMat.SetVector("_MoonPos", new Vector4(mp.x, mp.y, 0, 0));
            skyMat.SetFloat("_MoonPhase", phase);
            skyMat.SetFloat("_MoonAmt", Mathf.Clamp01((moonEl + 1f) / 4f) * Mathf.Lerp(1f, 0.25f, day) * (1f - overcast * 0.85f));

            // ---- 장면 밝기
            float moonLight = Mathf.Clamp01(moonEl / 15f) * (1f - Mathf.Abs(phase - 0.5f) * 2f) * (1f - overcast);
            float light = Mathf.Lerp(0.3f + 0.12f * moonLight, 1f, day) * Mathf.Lerp(1f, 0.72f, overcast) + flash * 0.4f;
            var sunDir = new Vector4(Mathf.Clamp(-sunHa / 90f, -1f, 1f), Mathf.Max(0.25f, Mathf.Sin(Mathf.Max(sunEl, 5f) * Mathf.Deg2Rad)), -0.6f,
                                     day * (1f - overcast));

            // ---- 물높이
            // 실제 m ↔ 화면 단위: 오늘 조차가 물높이 범위(LowY..HighY)를 채우게 하되, 조차가 아주 작은 곳(동해)이나
            // 아주 큰 곳(서해)도 눈금·파도와 비율이 맞도록 배율을 제한한다.
            if (data?.tide != null && ((data.tide.extremes?.Length ?? 0) > 0 || (data.tide.h?.Length ?? 0) > 0))
            {
                DayRange(data, now, out float lo, out float hi);
                tideRangeM = Mathf.Max((hi - lo) / 100f, 0.05f);
            }
            else tideRangeM = 1.8f;
            unitsPerM = Mathf.Clamp((HighY - LowY) / tideRangeM, 0.45f, 2.4f);
            float LevelYAt(float l01) => (LowY + HighY) * 0.5f + (l01 - 0.5f) * tideRangeM * unitsPerM;
            float lvl01 = ForceLevel01 ?? Level01(data, now);
            float targetY = ForceLevel01.HasValue ? Mathf.Lerp(LowY, HighY, lvl01) : LevelYAt(lvl01);
            levelY = Mathf.SmoothDamp(levelY, targetY, ref levelVel, 1.2f);
            water.localPosition = new Vector3(0f, levelY, 0f);
            UpdateWaterFront();
            float levelWorld = rootPos.y + levelY;
            // 젖은 자리: 최근 3시간 중 가장 높았던 물높이까지
            float wetTop = levelY;
            if (ForceLevel01 == null && data != null)
                for (int k = 1; k <= 6; k++)
                    wetTop = Mathf.Max(wetTop, LevelYAt(Level01(data, now - k * 1800)));
            else wetTop = Mathf.Max(levelY, levelY + 0.8f * (1f - lvl01));

            // ---- 파도: 높이는 실제 파고를 눈금 막대와 같은 배율로 (너울 반높이 = 파고/2),
            //      길이·속도·물가에 밀려오는 높이·부서지는 파도는 바다 상태로.
            float sea = SeaState(waveH);
            float amp = Mathf.Clamp(waveH * 0.5f * unitsPerM * 0.9f, 0.015f, 1.7f);
            float freq = Mathf.Lerp(1.7f, 0.5f, sea);                         // 잔잔하면 짧은 물결, 거칠면 긴 너울
            float speed = Mathf.Sqrt(freq) * (0.8f + Mathf.Min(wind, 20f) * 0.045f); // 바람이 셀수록 빠르게
            float runup = Mathf.Clamp(waveH * 0.3f * unitsPerM + 0.03f, 0.03f, 1.3f);
            float surgeW = Mathf.Lerp(1.1f, 0.6f, sea);                       // 큰 파도는 주기가 길다
            float shoreX = ShoreX(levelY);
            float bedSlope = Mathf.Max(0.15f, (BedY(shoreX + 0.5f, 0f) - BedY(shoreX - 0.5f, 0f)));
            waterMat.SetFloat("_Level", levelWorld);
            waterMat.SetFloat("_Amp", amp);
            waterMat.SetFloat("_Freq", freq);
            waterMat.SetFloat("_Speed", speed);
            waterMat.SetFloat("_Sea", sea);
            waterMat.SetFloat("_Runup", runup);
            waterMat.SetFloat("_SurgeW", surgeW);
            waterMat.SetFloat("_BedSlope", bedSlope);
            waterMat.SetFloat("_Dir", Mathf.Sign(u));
            waterMat.SetFloat("_Choppy", Mathf.Clamp01((wind - 2f) / 12f));
            waterMat.SetFloat("_ShoreX", rootPos.x + ShoreX(levelY));
            waterMat.SetFloat("_ShoreSlope", ShoreSlope);
            waterMat.SetFloat("_Light", light);
            waterMat.SetVector("_SunDir", sunDir);
            waterMat.SetFloat("_Rain", precip == "rain" || precip == "sleet" ? Mathf.Clamp01(rainMm / 3f + 0.4f) : 0f);
            Color shallow = Color.Lerp(new Color(0.2f, 0.56f, 0.6f), new Color(0.3f, 0.42f, 0.45f), overcast * 0.6f);
            Color deep = Color.Lerp(new Color(0.03f, 0.2f, 0.32f), new Color(0.06f, 0.15f, 0.2f), overcast * 0.6f);
            waterMat.SetColor("_Shallow", shallow);
            waterMat.SetColor("_Deep", deep);
            waterMat.SetColor("_SkyRefl", Color.Lerp(hor, top, 0.3f));

            bedMat.SetFloat("_Light", light);
            bedMat.SetFloat("_WaterY", levelWorld);
            bedMat.SetFloat("_WetY", rootPos.y + wetTop + 0.15f);
            bedMat.SetVector("_SunDir", sunDir);
            for (int i = 0; i < decorMats.Count; i++)
            {
                decorMats[i].SetColor("_Tint", new Color(light, light, light * 1.02f, 1f));
                if (decorSway[i] > 0f) decorMats[i].SetFloat("_Sway", decorSway[i] * (0.5f + sea * 2.6f)); // 파도가 셀수록 해초가 크게 흔들린다
            }
            if (staffMat != null)
            {
                // 눈금 한 칸 = 실제 50cm, 오늘 간조 높이에 칸 경계를 맞춘다
                float sc = 1f / (4f * unitsPerM);
                staffMat.mainTextureScale = new Vector2(1f, sc);
                staffMat.mainTextureOffset = new Vector2(0f, -(LevelYAt(0f) - staffBottom) * sc);
            }

            // ---- 비·눈·바람 줄기
            UpdateRain(precip == "rain" || precip == "sleet" ? Mathf.Clamp(rainMm, 0.3f, 15f) : 0f, u, light);
            UpdateSnow(precip == "snow" || precip == "sleet" ? Mathf.Clamp(rainMm, 0.3f, 5f) * (precip == "sleet" ? 0.5f : 1f) : 0f, u, light);
            UpdateStreaks(wind, u, light);
            UpdateSpray(sea, runup, surgeW, u, light, shoreX);
        }

        /// <summary>
        /// 거친 날 물보라: 밀려온 파도가 가장 높이 올라올 때 물가·바위·눈금 막대에서 튄다.
        /// 물결 위상은 TideWater 셰이더의 surge01(z, t) 과 같은 식.
        /// </summary>
        void UpdateSpray(float sea, float runup, float surgeW, float u, float light, float shoreX)
        {
            if (sea < 0.3f) return;
            if (!spray.isPlaying) spray.Play(); // 숨겨져 있다가 켜지면 멈춰 있을 수 있다
            float t = Time.timeSinceLevelLoad;
            float k = Mathf.InverseLerp(0.3f, 1f, sea);
            float top = levelY + runup; // 밀려온 물 꼭대기 높이

            void Burst(float x, float y, float z, float width, int count)
            {
                var ep = new ParticleSystem.EmitParams();
                for (int i = 0; i < count; i++)
                {
                    ep.position = root.TransformPoint(new Vector3(x + Random.Range(-width, width), y + Random.Range(-0.1f, 0.2f), z - 0.3f + Random.Range(-0.3f, 0.3f)));
                    float up = Random.Range(2f, 3.5f + 5f * k);
                    ep.velocity = new Vector3(Random.Range(-1.2f, 1.2f) - 1.0f + u * 0.08f, up, Random.Range(-0.6f, 0.2f));
                    ep.startSize = Random.Range(0.12f, 0.3f + 0.35f * k);
                    float b = Mathf.Max(light, 0.85f);
                    ep.startColor = new Color(0.97f * b, 0.98f * b, b, Random.Range(0.75f, 1f));
                    spray.Emit(ep, 1);
                }
            }

            // 물가: 파도가 밀려 올라오는 동안 계속 부서지며 튄다 (z 를 따라 몇 군데)
            for (int j = 0; j < 4; j++)
            {
                float z = 0.2f + j * 0.9f;
                float s01 = 0.5f + 0.5f * Mathf.Sin(t * surgeW + z * 0.3f);
                float rate = s01 < 0.55f ? 0f : (60f + 320f * k) * (s01 - 0.55f) / 0.45f;
                int n = Mathf.FloorToInt(rate * Time.deltaTime + Random.value);
                if (n > 0) Burst(shoreX + ShoreSlope * z - 0.3f + runup * s01 / 0.5f * 0.5f, levelY + runup * s01, z, 0.8f, n);
            }
            // 바위·눈금 막대: 물 꼭대기가 바위 중간쯤에 걸려 있을 때
            for (int i = 0; i < sprayRocks.Count; i++)
            {
                var r = sprayRocks[i];
                float baseY = BedY(r.x, r.y), rockTop = baseY + r.z * 0.85f;
                if (top < baseY + 0.1f || levelY - runup > rockTop) { sprayLastPhase[i] = 0f; continue; }
                float ph = Mathf.Repeat(t * surgeW + r.y * 0.3f, Mathf.PI * 2f);
                if (sprayLastPhase[i] < Mathf.PI * 0.5f && ph >= Mathf.PI * 0.5f)
                    Burst(r.x - r.z * 0.25f, Mathf.Min(top, rockTop), r.y, r.z * 0.3f, Mathf.RoundToInt(15 + 60 * k));
                sprayLastPhase[i] = ph;
            }
        }

        void FitCamera()
        {
            float halfV = Mathf.Tan(Fov * 0.5f * Mathf.Deg2Rad);
            float tanP = Mathf.Tan(CamPitch * Mathf.Deg2Rad);
            float x = 0f, dist;
            if (cam.aspect >= 1f)
            {
                dist = Mathf.Max(ViewW * 0.5f / (halfV * cam.aspect), ViewH * 0.5f / halfV);
                camY = CamYLand;
            }
            else
            {
                // 세로 화면: 바다와 해변이 함께 보이게 물가 쪽을 가운데로, 물높이 범위가 UI 사이 빈 곳에 오게
                const float viewW = 14f;
                dist = viewW * 0.5f / (halfV * cam.aspect);
                x = 2.5f;
                float H = 2f * dist * halfV;
                float target01 = (PortraitTopInset01 + (1f - PortraitBottomInset01)) * 0.5f;
                float yC = (LowY + HighY) * 0.5f + (target01 - 0.5f) * H; // 화면 가운데의 유리면 y
                camY = yC + dist * tanP;
            }
            cam.fieldOfView = Fov;
            cam.transform.SetPositionAndRotation(root.position + new Vector3(x, camY, -dist), Quaternion.Euler(CamPitch, 0f, 0f));
            cam.backgroundColor = Color.black;
            cam.farClipPlane = 400f; // 하늘(z=160)이 세로 화면에서 멀어져도 잘리지 않게
            viewTopY = camY - dist * tanP + dist * halfV + 1f;
            foreach (var ps in new[] { rain, snow })
                ps.transform.localPosition = new Vector3(x, viewTopY + 3f, 8f);
        }

        static void SetRate(ParticleSystem ps, float rate)
        {
            var em = ps.emission;
            em.rateOverTime = rate;
            if (rate > 0.5f) { if (!ps.isPlaying) ps.Play(); }
            else if (ps.isPlaying) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        void UpdateRain(float mm, float u, float light)
        {
            var main = rain.main;
            main.startSpeed = new ParticleSystem.MinMaxCurve(15f, 19f);
            main.startLifetime = (viewTopY + 16f) / 15f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.035f, 0.06f);
            main.startColor = new Color(0.78f * light + 0.1f, 0.84f * light + 0.1f, 0.92f * light + 0.1f, 0.55f);
            var vel = rain.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(u * 0.55f);
            vel.y = new ParticleSystem.MinMaxCurve(0f);
            vel.z = new ParticleSystem.MinMaxCurve(0f);
            var r = rain.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.velocityScale = 0.045f;
            r.lengthScale = 1f;
            SetRate(rain, mm <= 0 ? 0 : Mathf.Lerp(500f, 3200f, Mathf.Clamp01(mm / 10f)));
        }

        void UpdateSnow(float mm, float u, float light)
        {
            var main = snow.main;
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.1f, 1.9f);
            main.startLifetime = (viewTopY + 12f) / 1.4f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.28f);
            float sl = Mathf.Max(light, 0.75f);
            main.startColor = new Color(0.95f * sl, 0.97f * sl, sl, 0.92f);
            var vel = snow.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(u * 0.3f - 0.3f, u * 0.3f + 0.3f);
            vel.y = new ParticleSystem.MinMaxCurve(0f);
            vel.z = new ParticleSystem.MinMaxCurve(0f);
            var noise = snow.noise;
            noise.enabled = true;
            noise.strength = 0.6f;
            noise.frequency = 0.35f;
            snow.GetComponent<ParticleSystemRenderer>().renderMode = ParticleSystemRenderMode.Billboard;
            SetRate(snow, mm <= 0 ? 0 : Mathf.Lerp(120f, 520f, Mathf.Clamp01(mm / 4f)));
        }

        void UpdateStreaks(float wind, float u, float light)
        {
            // 바람이 셀수록 화면을 가로지르는 희미한 바람 줄기
            var t = streaks.transform;
            float side = Mathf.Sign(u);
            t.localPosition = new Vector3(-side * 20f, 1.5f, 3f);
            t.localRotation = Quaternion.Euler(0f, side > 0 ? 90f : -90f, 0f); // 로컬 +z → 바람 방향
            var shape = streaks.shape;
            shape.scale = new Vector3(0.5f, 9f, 0.5f);
            var main = streaks.main;
            main.startSpeed = new ParticleSystem.MinMaxCurve(Mathf.Abs(u) * 1.4f + 6f, Mathf.Abs(u) * 1.8f + 9f);
            main.startLifetime = 3.2f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.07f);
            main.startColor = new Color(1f, 1f, 1f, 0.16f * Mathf.Clamp01(light + 0.3f));
            var r = streaks.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.velocityScale = 0.35f;
            r.lengthScale = 2f;
            SetRate(streaks, wind < 3f ? 0f : Mathf.Lerp(3f, 50f, Mathf.Clamp01((wind - 3f) / 12f)));
        }
    }
}

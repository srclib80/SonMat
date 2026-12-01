using System.Collections.Generic;
using UnityEngine;

namespace SonMat.Tank
{
    /// <summary>
    /// 가상 수조: 환경(배경·빛줄기·모래 바닥·떠다니는 입자)과 카메라를 만들고,
    /// 저장된 장식(상점에서 추가한 산호·해초·바위 등)을 놓은 뒤
    /// Resources/Fish/fish_catalog.json 의 물고기들을 풀어 놓는다.
    ///
    /// 좌표: 1 unit = 10cm. 수조 앞유리 z=0, 뒷벽 z=depth, 바닥 y=-height/2.
    /// 빈 씬에 이 컴포넌트 하나만 두면 된다 (메뉴: SonMat > Create Tank Scene).
    /// </summary>
    public class FishTank : MonoBehaviour
    {
        [Header("수조 크기 (1 unit = 10cm)")]
        public Vector3 size = new(24f, 12f, 8f);

        [Header("물고기")]
        [Tooltip("표시 크기 배율 (실제 길이 대비)")] public float fishScale = 0.8f;
        [Tooltip("방추형(고등어) 군영 개체 수")] public int schoolSize = 7;
        [Tooltip("넙치형이 바닥에서 카메라 쪽으로 기울어지는 각도")] public float flatfishTiltDeg = 50f;

        [Header("물 색")]
        public Color waterTop = new(0.10f, 0.40f, 0.66f);
        public Color waterBottom = new(0.01f, 0.07f, 0.17f);
        [Tooltip("자갈모래 사진 텍스처에 곱하는 색")] public Color sandColor = new(1.12f, 1.1f, 1.06f);
        [Tooltip("모래층 두께: 화면 아래쪽에 단면이 보인다")] public float sandDepth = 1.3f;
        [Tooltip("먼 바닥이 묻히는 물안개 색 (뒷벽 아래쪽과 같은 색)")] public Color hazeColor = new(0.10f, 0.30f, 0.42f);
        [Range(0f, 1f)] public float hazeStrength = 0.55f;
        [Range(0f, 1f)] public float maxDepthFog = 0.45f;

        [Header("카메라")]
        public float cameraFov = 38f;

        public Vector3 SwimMin { get; private set; }
        public Vector3 SwimMax { get; private set; }
        float FloorY => -size.y * 0.5f + sandDepth;

        readonly List<Vector3> rockSpots = new(); // 볼락형이 머무는 곳 (장식 중 shelter 인 것 앞)
        readonly List<DecorItem> decor = new();
        Transform decorRoot;
        Shader decorShader, shadowShader;
        Camera cam;
        TankFocus focus;
        Shader fishShader;
        Transform fishRoot;
        readonly List<FishInfo> fishes = new();

        public static FishTank Instance { get; private set; }
        public bool IsReady { get; private set; }
        public int FishCount => fishes.Count;
        public IReadOnlyList<FishInfo> Fishes => fishes;
        public IReadOnlyList<DecorItem> Decor => decor;

        void Awake() => Instance = this;

        void Start()
        {
            if (Application.isMobilePlatform)
            {
                // 가로·세로 모두 지원 (거꾸로 든 세로는 제외)
                Screen.autorotateToPortrait = true;
                Screen.autorotateToPortraitUpsideDown = false;
                Screen.autorotateToLandscapeLeft = true;
                Screen.autorotateToLandscapeRight = true;
                Screen.orientation = ScreenOrientation.AutoRotation;
            }

            SwimMin = new Vector3(-size.x * 0.5f, FloorY + 0.4f, 0.6f); // 자갈 둔덕 위로
            SwimMax = new Vector3(size.x * 0.5f, size.y * 0.5f - 0.6f, size.z - 0.6f);

            fishShader = LoadShader("SonMat/FishUnlit");
            decorShader = LoadShader("SonMat/DecorUnlit");
            shadowShader = LoadShader("SonMat/ContactShadow");
            SetupCamera();
            BuildEnvironment();
            RestoreDecor();
            fishRoot = new GameObject("Fish").transform;
            fishRoot.SetParent(transform, false);
            SpawnFish();

            // 사료·소리
            Food = gameObject.AddComponent<FishFood>();
            Food.Init(this, LoadShader("SonMat/Pellet"));
            Audio = gameObject.AddComponent<TankAudio>();
            if (FindAnyObjectByType<AudioListener>() == null) cam.gameObject.AddComponent<AudioListener>();
            Food.Plopped += p => Audio.PlayPlop(TankAudio.PanAt(WorldToScreen(p).x));
            FishBrain.AteFood += (f, p) => { if (f != null && f.transform.IsChildOf(transform)) Audio.PlayEat(TankAudio.PanAt(WorldToScreen(p).x)); };
            IsReady = true;
        }

        // ---- 세로 화면 ----
        /// <summary>세로 화면에서 보이는 수조 폭 (유리면 기준 월드 단위).</summary>
        public float PortraitViewWidth = 12f;
        /// <summary>세로 화면에서 위·아래 UI 가 덮는 비율 (화면 높이 기준). 수조를 남는 영역 가운데에 둔다.</summary>
        public float PortraitTopInset01 = 0.15f, PortraitBottomInset01 = 0.12f;
        /// <summary>세로 화면 좌우 둘러보기 위치 (월드 x).</summary>
        public float PanX;
        /// <summary>세로 화면이면 보이는 반너비, 가로 화면이면 0.</summary>
        public float PortraitViewHalfW { get; private set; }
        public bool IsPortrait => cam != null && cam.aspect < 1f;

        /// <summary>화면에서 손가락이 dx 픽셀 움직인 만큼 수조를 반대로 민다 (세로 화면).</summary>
        public void PanByPixels(float dxPixels)
        {
            if (!IsPortrait || Screen.width <= 0) return;
            PanX -= dxPixels / Screen.width * PortraitViewWidth;
        }

        /// <summary>false 면 다른 화면(물때)이 카메라를 쓰는 중이라 건드리지 않는다.</summary>
        public bool OwnsCamera { get; set; } = true;

        void LateUpdate() { if (OwnsCamera) FitCamera(); }

        // ---------------- 카메라 ----------------

        void SetupCamera()
        {
            cam = Camera.main;
            if (cam == null)
            {
                var go = new GameObject("Main Camera") { tag = "MainCamera" };
                cam = go.AddComponent<Camera>();
            }
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = waterBottom;
            cam.fieldOfView = cameraFov;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 200f;
            focus = cam.gameObject.GetComponent<TankFocus>() ?? cam.gameObject.AddComponent<TankFocus>();
            focus.Init(LoadShader("SonMat/FocusLight"), cam.transform);
            FitCamera();
        }

        /// <summary>화면 비율에 맞춰 수조 앞면이 꽉 차도록 카메라 거리 조절.</summary>
        void FitCamera()
        {
            if (cam == null) return;
            float halfV = Mathf.Tan(cameraFov * 0.5f * Mathf.Deg2Rad); // cam.fieldOfView 는 따라가기 확대로 바뀌므로 기본값으로 계산
            float halfH = halfV * cam.aspect;
            Vector3 basePos;
            float dist, limitHalfW;
            if (cam.aspect >= 1f)
            {
                float distW = size.x * 0.5f / halfH;
                float distH = size.y * 0.5f / halfV;
                dist = Mathf.Max(distW, distH); // 수조 앞면 전체가 보이도록 (남는 쪽은 배경이 채움)
                basePos = new Vector3(0f, 0.6f, -dist);
                limitHalfW = dist * halfH;
                PortraitViewHalfW = 0f;
            }
            else
            {
                // 세로 화면: 수조 가운데 일부를 크게 보여 주고 좌우로 밀어서 둘러본다.
                // 위·아래 UI 가 가리는 부분을 피해 수조 높이 가운데가 남는 영역 가운데에 오게.
                float viewHalfW = PortraitViewWidth * 0.5f;
                dist = viewHalfW / halfH;
                float H = 2f * dist * halfV;
                float freeCenter01 = (PortraitTopInset01 + (1f - PortraitBottomInset01)) * 0.5f; // 위에서부터
                float yCenter = -(0.5f - freeCenter01) * H + 3.0f; // 바닥 단면이 너무 크게 보이지 않게 조금 올려 본다
                limitHalfW = size.x * 0.5f + 0.6f;
                PanX = Mathf.Clamp(PanX, -(limitHalfW - viewHalfW), limitHalfW - viewHalfW);
                basePos = new Vector3(PanX, yCenter + dist * Mathf.Tan(2.5f * Mathf.Deg2Rad), -dist);
                PortraitViewHalfW = viewHalfW;
            }
            cam.transform.SetPositionAndRotation(basePos, Quaternion.Euler(2.5f, 0f, 0f));
            cam.fieldOfView = cameraFov;
            cam.farClipPlane = 200f;
            if (focus != null) focus.Apply(cam, basePos, cameraFov, dist, limitHalfW);
            cam.backgroundColor = cam.aspect >= 1f ? waterBottom : waterTop; // 세로 화면은 뒷벽 위쪽이 보여서 위쪽 물빛으로
        }

        // ---------------- 물고기 따라가기 ----------------

        /// <summary>지금 따라가는 물고기 (없으면 null).</summary>
        public FishInfo FocusedFish => focus != null ? focus.Target : null;

        /// <summary>카메라가 이 물고기를 확대해 따라가고, 햇살이 비춘다.</summary>
        public void FocusFish(FishInfo fish) { if (focus != null) focus.Focus(fish); }

        /// <summary>따라가기 끝. instant 면 확대를 바로 되돌린다.</summary>
        public void ClearFocus(bool instant = false) { if (focus != null) focus.Clear(instant); }

        // ---------------- 환경 ----------------

        void BuildEnvironment()
        {
            var env = new GameObject("Environment").transform;
            env.SetParent(transform, false);

            // 뒷벽: 수직 그라데이션 + 빛줄기
            var back = CreateQuad("BackWall", env, new Vector3(0f, 0f, size.z + 0.01f), Quaternion.identity,
                                  new Vector3(size.x * 2.2f, size.y * 1.6f, 1f));
            var backMat = new Material(LoadShader("SonMat/TankBackground"));
            backMat.SetColor("_Top", waterTop);
            backMat.SetColor("_Bottom", waterBottom);
            backMat.SetColor("_Haze", hazeColor);
            backMat.SetFloat("_HazeStrength", hazeStrength);
            // 물안개 띠는 바닥이 뒷벽과 만나는 높이에 (뒷벽 uv y)
            backMat.SetFloat("_HazeY", (FloorY + size.y * 0.8f) / (size.y * 1.6f));
            back.GetComponent<MeshRenderer>().sharedMaterial = backMat;

            // 바닥: 자갈모래 사진(CC0, ambientCG Gravel037) + 노멀맵. 윗면은 완만한 굴곡,
            // 앞쪽(유리 쪽)은 모래층 단면이 화면 아래에 보이게 한다.
            var sandMat = new Material(LoadShader("SonMat/TankSurface"));
            sandMat.SetColor("_Color", sandColor);
            // 뒷벽과 만나는 곳에서 뒷벽 아래쪽 색과 같아지도록 → 경계선이 물에 묻혀 보인다
            sandMat.SetColor("_WaterColor", Color.Lerp(waterBottom, hazeColor, hazeStrength));
            sandMat.SetFloat("_FogDepth", size.z);
            sandMat.SetFloat("_FogMax", 0.55f);
            sandMat.SetFloat("_FogPower", 1.8f);
            var sandTex = Resources.Load<Texture2D>("Textures/gravel");
            var sandNormal = Resources.Load<Texture2D>("Textures/gravel_normal");
            if (sandTex != null) sandMat.SetTexture("_MainTex", sandTex);
            if (sandNormal != null) sandMat.SetTexture("_BumpMap", sandNormal);
            sandMat.SetFloat("_TexWorldSize", 6f); // 수조 자갈 알갱이가 화면에서 보일 만큼 굵게
            sandMat.SetFloat("_BumpScale", 0.9f);
            sandMat.SetFloat("_CausticStrength", 0.14f);
            sandMat.SetFloat("_CausticScale", 1.1f);

            var top = new GameObject("Floor", typeof(MeshFilter), typeof(MeshRenderer));
            top.transform.SetParent(env, false);
            top.GetComponent<MeshFilter>().sharedMesh = BuildSandTop();
            top.GetComponent<MeshRenderer>().sharedMaterial = sandMat;

            sandMat.SetFloat("_FrontTopY", FloorY - LipRadius);
            sandMat.SetFloat("_FrontBottomY", FloorY - LipRadius - 2.2f);
            sandMat.SetFloat("_FrontDark", 0.7f);
            var front = new GameObject("FloorFront", typeof(MeshFilter), typeof(MeshRenderer));
            front.transform.SetParent(env, false);
            front.GetComponent<MeshFilter>().sharedMesh = BuildSandFront();
            front.GetComponent<MeshRenderer>().sharedMaterial = sandMat;

            // 물속에 떠다니는 작은 입자 (깊이감)
            CreateMarineSnow(env);
        }

        const float LipRadius = 0.45f; // 앞 모서리가 둥글게 말려 내려가는 반지름

        /// <summary>자갈 윗면의 자연스러운 굴곡 (펄린 노이즈 두 겹). 앞쪽 모서리가 오르내리고, 뒤로 갈수록 살짝 높아진다.</summary>
        float SandDune(float x, float z)
        {
            float big = (Mathf.PerlinNoise(x * 0.15f + 11.3f, z * 0.22f + 4.1f) - 0.5f) * 2f;  // 큰 둔덕
            float mid = (Mathf.PerlinNoise(x * 0.45f + 2.7f, z * 0.5f + 9.6f) - 0.5f) * 2f;   // 작은 물결
            float front = Mathf.Lerp(1f, 0.7f, Mathf.Clamp01(z / 4f));
            float rise = 0.35f * Mathf.SmoothStep(0f, 1f, z / size.z); // 뒤쪽이 조금 높게 쌓인 수조 바닥
            return front * (0.52f * big + 0.15f * mid) + rise;
        }

        /// <summary>(x, z)의 자갈 윗면 높이 (장식·넙치가 놓이는 높이).</summary>
        public float SandY(float x, float z) => FloorY + SandDune(x, Mathf.Max(z, LipRadius));

        Mesh BuildSandTop()
        {
            // 앞쪽 몇 줄은 4분원으로 말려 내려가는 모서리, 나머지는 뒤까지 고르게
            const int nx = 220, nLip = 10, nBack = 40, nz = nLip + nBack;
            float x0 = -size.x * 1.1f, x1 = size.x * 1.1f, z1 = size.z * 1.6f;
            var v = new Vector3[(nx + 1) * (nz + 1)];
            for (int j = 0; j <= nz; j++)
            for (int i = 0; i <= nx; i++)
            {
                float x = Mathf.Lerp(x0, x1, (float)i / nx), z, y;
                if (j <= nLip)
                {
                    float a = 0.5f * Mathf.PI * j / nLip;
                    z = LipRadius * (1f - Mathf.Cos(a));
                    y = FloorY + SandDune(x, LipRadius) - LipRadius * (1f - Mathf.Sin(a));
                }
                else
                {
                    z = Mathf.Lerp(LipRadius, z1, (float)(j - nLip) / nBack);
                    y = FloorY + SandDune(x, z);
                }
                v[j * (nx + 1) + i] = new Vector3(x, y, z);
            }
            var tris = new int[nx * nz * 6];
            int t = 0;
            for (int j = 0; j < nz; j++)
            for (int i = 0; i < nx; i++)
            {
                int a = j * (nx + 1) + i, b = a + 1, c = a + nx + 1, d = c + 1;
                tris[t++] = a; tris[t++] = c; tris[t++] = b;
                tris[t++] = b; tris[t++] = c; tris[t++] = d;
            }
            var m = new Mesh { name = "SandTop", vertices = v, triangles = tris };
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        /// <summary>유리 바로 뒤 모래층 단면 (z = 0 세로 면). 윗변은 윗면 굴곡과 맞춘다.</summary>
        Mesh BuildSandFront()
        {
            const int nx = 220;
            float x0 = -size.x * 1.1f, x1 = size.x * 1.1f, bottom = -size.y * 1.5f;
            var v = new Vector3[(nx + 1) * 2];
            var n = new Vector3[v.Length];
            for (int i = 0; i <= nx; i++)
            {
                float x = Mathf.Lerp(x0, x1, (float)i / nx);
                v[i * 2] = new Vector3(x, bottom, 0f);
                v[i * 2 + 1] = new Vector3(x, FloorY + SandDune(x, LipRadius) - LipRadius, 0f);
                n[i * 2] = n[i * 2 + 1] = Vector3.back;
            }
            var tris = new int[nx * 6];
            int t = 0;
            for (int i = 0; i < nx; i++)
            {
                int a = i * 2, b = a + 1, c = a + 2, d = a + 3;
                tris[t++] = a; tris[t++] = b; tris[t++] = c;
                tris[t++] = c; tris[t++] = b; tris[t++] = d;
            }
            var m = new Mesh { name = "SandFront", vertices = v, normals = n, triangles = tris };
            m.RecalculateBounds();
            return m;
        }

        void CreateMarineSnow(Transform parent)
        {
            var go = new GameObject("MarineSnow");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, 0f, size.z * 0.5f);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(14f, 22f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.02f, 0.08f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.08f);
            main.startColor = new Color(0.8f, 0.95f, 1f, 0.35f);
            main.maxParticles = 220;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = -0.002f;
            var emission = ps.emission;
            emission.rateOverTime = 10f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(size.x * 1.1f, size.y, size.z);
            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.08f;
            noise.frequency = 0.2f;
            noise.scrollSpeed = 0.05f;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = new Material(LoadShader("SonMat/Bubble"));
            r.renderMode = ParticleSystemRenderMode.Billboard;
            ps.Play();
        }

        GameObject CreateQuad(string name, Transform parent, Vector3 pos, Quaternion rot, Vector3 scale)
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(q.GetComponent<Collider>());
            q.name = name;
            q.transform.SetParent(parent, false);
            q.transform.SetLocalPositionAndRotation(pos, rot);
            q.transform.localScale = scale;
            return q;
        }

        public ParticleSystem CreateBubbles(Transform parent, Vector3 pos)
        {
            var go = new GameObject("Bubbles");
            go.transform.SetParent(parent, false);
            go.transform.SetLocalPositionAndRotation(pos, Quaternion.Euler(-90f, 0f, 0f)); // 로컬 +z → 월드 +y (위로)

            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.loop = true;
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.0f, 1.8f);
            main.startLifetime = size.y / 1.4f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.22f);
            main.startColor = new Color(1f, 1f, 1f, 0.8f);
            main.maxParticles = 150;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = 5f;
            var burst = new ParticleSystem.Burst(0f, 3, 6, 0, Random.Range(2.5f, 4f));
            emission.SetBursts(new[] { burst });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone; // 로컬 +z(=위)로 방출
            shape.angle = 4f;
            shape.radius = 0.2f;

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.35f;
            noise.frequency = 0.4f;
            noise.scrollSpeed = 0.3f;

            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = new Material(LoadShader("SonMat/Bubble"));
            r.renderMode = ParticleSystemRenderMode.Billboard;

            ps.Play();
            return ps;
        }

        // ---------------- 물고기 ----------------

        void SpawnFish()
        {
            var catalog = FishCatalog.Load();
            if (catalog.fish.Length == 0) return;
            var root = fishRoot;

            // 넙치형은 바닥에서 서로 겹치지 않도록 x 위치를 미리 나눠 둔다
            int flatCount = 0, flatIndex = 0;
            foreach (var e in catalog.fish) if (ArchetypeUtil.Parse(e.archetype) == Archetype.Flatfish) flatCount++;

            // 군영 어종(고등어)은 텍스처가 여러 장이어도 한 무리로 섞어서 schoolSize 마리를 만든다
            var schoolEntries = new List<(FishEntry entry, Texture2D tex)>();

            foreach (var entry in catalog.fish)
            {
                var tex = Resources.Load<Texture2D>("Fish/" + entry.texture);
                if (tex == null)
                {
                    Debug.LogWarning($"[SonMat] 텍스처 없음: Resources/Fish/{entry.texture}");
                    continue;
                }
                var archetype = ArchetypeUtil.Parse(entry.archetype);

                if (archetype == Archetype.Fusiform && entry.species == "godeungeo")
                {
                    schoolEntries.Add((entry, tex));
                }
                else
                {
                    float L = entry.lengthCm * 0.1f * fishScale;
                    Vector3 p = archetype switch
                    {
                        Archetype.Flatfish => FloorPoint(Mathf.Lerp(SwimMin.x, SwimMax.x, (flatIndex++ + 0.5f) / flatCount) + Random.Range(-1f, 1f),
                                                         Random.Range(1.2f, 2.6f), L),
                        Archetype.Rockfish when rockSpots.Count > 0 => rockSpots[rockfishCount++ % rockSpots.Count],
                        _ => RandomSwimPoint(L, 0.25f, 0.85f),
                    };
                    SpawnOne(root, entry, tex, archetype, 1f, p, null);
                }
            }

            if (schoolEntries.Count > 0)
            {
                const string school = "school_godeungeo";
                Vector3 c = RandomSwimPoint(schoolEntries[0].entry.lengthCm * 0.1f * fishScale, 0.4f, 0.8f);
                for (int i = 0; i < schoolSize; i++)
                {
                    var (entry, tex) = schoolEntries[i % schoolEntries.Count];
                    float scale = Random.Range(0.85f, 1.1f);
                    var p = c + new Vector3(Random.Range(-3f, 3f), Random.Range(-1.5f, 1.5f), Random.Range(-1.5f, 1.5f));
                    SpawnOne(root, entry, tex, Archetype.Fusiform, scale, ClampInside(p, 1f), school);
                }
            }
        }

        GameObject SpawnOne(Transform parent, FishEntry entry, Texture2D tex, Archetype archetype, float scale, Vector3 pos, string school)
        {
            var go = new GameObject($"{entry.species}_{entry.id}");
            go.transform.SetParent(parent, false);
            go.transform.position = pos;

            var body = go.AddComponent<FishBody>();
            body.Build(tex, entry.lengthCm * 0.1f * fishScale * scale, entry.aspect, fishShader);

            var brain = go.AddComponent<FishBrain>();
            brain.archetype = archetype;
            brain.schoolId = school;
            brain.Init(this);
            ApplyDepthFog(body, pos.z);

            var info = go.AddComponent<FishInfo>();
            info.species = entry.species;
            info.nameKo = FishInfo.NameKo(entry.species);
            info.lengthCm = entry.lengthCm * scale;
            info.caughtByUser = false;
            fishes.Add(info);
            return go;
        }

        // ---------------- 앱에서 호출 ----------------

        /// <summary>사용자가 잡은 물고기를 수조에 넣는다. 화면 밖(왼쪽/오른쪽)에서 헤엄쳐 들어온다.</summary>
        public FishInfo AddCaughtFish(string id, Texture2D tex, string species, string archetypeName, float lengthCm, float aspect, string dateText)
        {
            var archetype = ArchetypeUtil.Parse(archetypeName);
            var entry = new FishEntry { id = id, species = species, archetype = archetypeName, lengthCm = lengthCm, aspect = aspect };
            float L = lengthCm * 0.1f * fishScale;
            Vector3 p = archetype switch
            {
                Archetype.Flatfish => FloorPoint(Random.Range(SwimMin.x * 0.6f, SwimMax.x * 0.6f), Random.Range(1.2f, 2.6f), L),
                Archetype.Rockfish when rockSpots.Count > 0 => rockSpots[rockfishCount++ % rockSpots.Count],
                _ => RandomSwimPoint(L, 0.35f, 0.75f),
            };
            string school = archetype == Archetype.Fusiform && species == "godeungeo" ? "school_godeungeo" : null;
            var go = SpawnOne(fishRoot, entry, tex, archetype, 1f, p, school);
            var info = go.GetComponent<FishInfo>();
            info.caughtByUser = true;
            info.dateText = dateText;
            info.catchId = id;
            return info;
        }

        public FishFood Food { get; private set; }
        public TankAudio Audio { get; private set; }

        /// <summary>누른 물고기가 파닥이며 누른 곳 반대쪽으로 달아난다. 바로 옆 물고기도 덩달아 살짝 피한다.</summary>
        public void StartleFish(FishInfo fish, Vector2 screenPos)
        {
            if (fish == null) return;
            var brain = fish.GetComponent<FishBrain>();
            if (brain == null) return;
            Vector3 fs = WorldToScreen(fish.transform.position);
            float dx = fs.x - screenPos.x, dy = fs.y - screenPos.y;
            var away = new Vector3(Mathf.Abs(dx) < 4f ? (Random.value < 0.5f ? -1f : 1f) : Mathf.Sign(dx), Mathf.Clamp(dy / 200f, -0.4f, 0.6f) + 0.15f, Random.Range(-0.4f, 0.4f));
            brain.Startle(away);
            Audio?.PlayFlutter(TankAudio.PanAt(fs.x));
            float L = fish.GetComponent<FishBody>()?.Length ?? 2f;
            foreach (var other in fishes)
            {
                if (other == null || other == fish) continue;
                Vector3 d = other.transform.position - fish.transform.position;
                if (d.magnitude < L * 1.4f) other.GetComponent<FishBrain>()?.Startle(d, false);
            }
        }

        /// <summary>사료 한 줌을 지금 보이는 곳 위쪽에서 뿌린다.</summary>
        public void DropFood(int count = 12)
        {
            if (Food == null) return;
            float x = IsPortrait ? PanX + Random.Range(-PortraitViewHalfW, PortraitViewHalfW) * 0.55f
                                 : Random.Range(-size.x * 0.33f, size.x * 0.33f);
            Food.Drop(x, count);
        }

        /// <summary>화면 좌표에 있는 물고기 (가장 앞쪽). 없으면 null.</summary>
        public FishInfo PickAt(Vector2 screenPos)
        {
            if (cam == null) return null;
            FishInfo best = null;
            float bestZ = float.MaxValue;
            foreach (var f in fishes)
            {
                if (f == null) continue;
                var r = f.GetComponent<Renderer>() ?? f.GetComponentInChildren<Renderer>();
                if (r == null) continue;
                var b = r.bounds;
                Vector3 c = cam.WorldToScreenPoint(b.center);
                if (c.z <= 0) continue;
                Vector3 e = cam.WorldToScreenPoint(b.center + new Vector3(b.extents.x, b.extents.y, 0f));
                float hx = Mathf.Abs(e.x - c.x) * 0.85f + 12f, hy = Mathf.Abs(e.y - c.y) * 0.85f + 12f;
                if (Mathf.Abs(screenPos.x - c.x) <= hx && Mathf.Abs(screenPos.y - c.y) <= hy && c.z < bestZ)
                {
                    best = f; bestZ = c.z;
                }
            }
            return best;
        }

        // ---------------- 장식 (상점에서 추가) ----------------

        void RestoreDecor()
        {
            decorRoot = new GameObject("Decor").transform;
            decorRoot.SetParent(transform, false);

            var args = System.Environment.GetCommandLineArgs();
            if (System.Array.IndexOf(args, "-testReset") >= 0) DecorLayout.Clear();

            var catalog = DecorCatalog.Load();
            foreach (var p in DecorLayout.Load())
            {
                var entry = catalog.Find(p.decorId);
                if (entry != null) CreateDecor(entry, p);
            }

            // 테스트: -testDecor id1,id2,... 를 자동 배치
            int ti = System.Array.IndexOf(args, "-testDecor");
            if (ti >= 0 && ti + 1 < args.Length)
                foreach (var id in args[ti + 1].Split(','))
                    if (catalog.Find(id.Trim()) != null) AddDecor(id.Trim(), save: false);

            RebuildShelters();
        }

        DecorItem CreateDecor(DecorEntry entry, PlacedDecor placed)
        {
            var tex = Resources.Load<Texture2D>("Decor/" + entry.texture);
            if (tex == null)
            {
                Debug.LogWarning($"[SonMat] 장식 텍스처 없음: Resources/Decor/{entry.texture}");
                return null;
            }
            var go = new GameObject($"decor_{entry.id}_{placed.uid}");
            go.transform.SetParent(decorRoot, false);
            go.transform.position = new Vector3(placed.x, SandY(placed.x, placed.z), placed.z);
            var item = go.AddComponent<DecorItem>();
            item.Build(entry, placed, tex, decorShader, shadowShader, waterBottom);
            item.SetFog(Mathf.Clamp01(placed.z / size.z) * maxDepthFog);
            decor.Add(item);
            return item;
        }

        /// <summary>상점에서 고른 장식을 빈 자리에 놓는다.</summary>
        /// <param name="visibleRight01">화면 오른쪽이 UI로 가려질 때, 보이는 영역의 오른쪽 끝 (화면 폭 비율)</param>
        public DecorItem AddDecor(string decorId, bool save = true, float visibleRight01 = 1f, float visibleBottom01 = 0f)
        {
            var entry = DecorCatalog.Load().Find(decorId);
            if (entry == null) return null;
            Vector2 xz = FindFreeSpot(entry, visibleRight01, visibleBottom01);
            var placed = new PlacedDecor
            {
                uid = System.Guid.NewGuid().ToString("N").Substring(0, 10),
                decorId = decorId, x = xz.x, z = xz.y, flip = Random.value < 0.5f,
            };
            var item = CreateDecor(entry, placed);
            if (item == null) return null;
            if (save) CommitDecor();
            return item;
        }

        Vector2 FindFreeSpot(DecorEntry entry, float visibleRight01, float visibleBottom01)
        {
            float maxScreenX = Screen.width * Mathf.Clamp01(visibleRight01) - 12f;
            float maxScreenY = Screen.height * (1f - visibleBottom01) - 12f; // 아래쪽 패널(세로 화면 상점)에 가리는 높이
            float w = entry.heightCm * 0.1f * Mathf.Max(entry.aspect, 0.05f);
            float hx = Mathf.Max(size.x * 0.5f - w * 0.5f - 0.3f, 0f);
            float tall01 = Mathf.InverseLerp(8f, 60f, entry.heightCm); // 키 큰 것은 뒤쪽
            Vector2 best = new(IsPortrait ? PanX : 0f, size.z * 0.6f);
            float bestScore = float.MinValue;
            for (int k = 0; k < 80; k++)
            {
                float x = Random.Range(-hx, hx);
                float z = Mathf.Lerp(DecorMinZ, DecorMaxZ, Random.Range(tall01 * 0.55f, 1f));
                // 상점 패널에 가려지는 자리는 피한다 (고르고 옮길 수 있게)
                if (cam != null)
                {
                    // 화면에 보이는 자리만 (세로 화면은 수조 일부만 보인다)
                    var sl = cam.WorldToScreenPoint(new Vector3(x - w * 0.3f, FloorY, z));
                    var sr = cam.WorldToScreenPoint(new Vector3(x + w * 0.3f, FloorY, z));
                    if (sr.x > maxScreenX || sl.x < 12f) continue;
                    if (visibleBottom01 > 0f && Screen.height - sr.y > maxScreenY) continue;
                }
                float score = 0f;
                if (decor.Count > 0)
                {
                    score = float.MaxValue;
                    foreach (var d in decor)
                    {
                        float gap = Mathf.Abs(x - d.Placed.x) - (w + d.WorldWidth) * 0.5f;
                        gap += Mathf.Abs(z - d.Placed.z) * 0.35f; // 앞뒤로 떨어져 있으면 조금 겹쳐도 괜찮다
                        score = Mathf.Min(score, gap);
                    }
                }
                score += Random.value * 0.3f;
                if (score > bestScore) { bestScore = score; best = new Vector2(x, z); }
            }
            return best;
        }

        float DecorMinZ => 1.2f;
        float DecorMaxZ => size.z - 0.5f;

        /// <summary>장식 위치를 바꾼다 (끌기 중 매 프레임). 저장은 CommitDecor.</summary>
        public void MoveDecor(DecorItem item, float x, float z)
        {
            float hx = Mathf.Max(size.x * 0.5f - item.WorldWidth * 0.3f, 0f);
            x = Mathf.Clamp(x, -hx, hx);
            z = Mathf.Clamp(z, DecorMinZ, DecorMaxZ);
            item.Placed.x = x;
            item.Placed.z = z;
            item.transform.position = new Vector3(x, SandY(x, z), z);
            item.PlaceShadow();
            item.SetFog(Mathf.Clamp01(z / size.z) * maxDepthFog);
        }

        public void FlipDecor(DecorItem item)
        {
            item.Placed.flip = !item.Placed.flip;
            item.ApplyTransform();
            CommitDecor();
        }

        /// <summary>크기를 factor배 바꾼다 (0.4~2.5배). 핀치 중에는 commit=false, 손을 떼면 CommitDecor.</summary>
        public void ScaleDecor(DecorItem item, float factor, bool commit = true)
        {
            item.Placed.scale = Mathf.Clamp(item.Placed.Scale * factor, PlacedDecor.MinScale, PlacedDecor.MaxScale);
            item.ApplyTransform();
            MoveDecor(item, item.Placed.x, item.Placed.z); // 커져서 벽 밖으로 나가지 않게
            if (commit) CommitDecor();
        }

        /// <summary>놓인 장식을 모두 치운다 (모래만 남김).</summary>
        public void RemoveAllDecor()
        {
            foreach (var d in decor) if (d != null) Destroy(d.gameObject);
            decor.Clear();
            CommitDecor();
        }

        public void RemoveDecor(DecorItem item)
        {
            decor.Remove(item);
            Destroy(item.gameObject);
            CommitDecor();
        }

        /// <summary>배치를 저장하고 볼락형 은신처를 다시 계산한다.</summary>
        public void CommitDecor()
        {
            var list = new List<PlacedDecor>();
            foreach (var d in decor) if (d != null) list.Add(d.Placed);
            DecorLayout.Save(list);
            RebuildShelters();
        }

        void RebuildShelters()
        {
            rockSpots.Clear();
            foreach (var d in decor)
            {
                if (d == null || !d.Entry.shelter) continue;
                float y = FloorY + Mathf.Clamp(d.WorldHeight * 0.55f, 1.2f, 3.2f);
                rockSpots.Add(new Vector3(d.Placed.x, y, Mathf.Max(d.Placed.z - 1.2f, SwimMin.z + 0.3f)));
            }
        }

        /// <summary>화면 좌표에 있는 장식 (불투명한 부분, 가장 앞쪽). 없으면 null.</summary>
        public DecorItem PickDecorAt(Vector2 screenPos)
        {
            if (cam == null) return null;
            var ray = cam.ScreenPointToRay(screenPos);
            DecorItem best = null;
            float bestT = float.MaxValue;
            foreach (var d in decor)
            {
                if (d == null) continue;
                if (d.Raycast(ray, out float t) && t > 0f && t < bestT) { best = d; bestT = t; }
            }
            return best;
        }

        /// <summary>화면 좌표에서 바닥면(y = 바닥)과 만나는 점.</summary>
        public bool FloorPointFromScreen(Vector2 screenPos, out Vector3 point)
        {
            point = default;
            if (cam == null) return false;
            var ray = cam.ScreenPointToRay(screenPos);
            if (ray.direction.y > -1e-4f) return false;
            float t = (FloorY - ray.origin.y) / ray.direction.y;
            if (t <= 0f) return false;
            point = ray.GetPoint(t);
            return true;
        }

        public Vector3 WorldToScreen(Vector3 world) => cam != null ? cam.WorldToScreenPoint(world) : Vector3.zero;

        // ---------------- FishBrain용 질의 ----------------

        public Vector3 RandomSwimPoint(float bodyLength, float minHeight01, float maxHeight01)
        {
            float hx = size.x * 0.5f - bodyLength * 0.7f;
            float y = Mathf.Lerp(FloorY + bodyLength * 0.5f, SwimMax.y - bodyLength * 0.3f, Random.Range(minHeight01, maxHeight01));
            return new Vector3(Random.Range(-hx, hx), y, Random.Range(SwimMin.z + 0.5f, SwimMax.z - 0.5f));
        }

        int rockfishCount;
        readonly Dictionary<FishBrain, int> rockAssignment = new();

        /// <summary>볼락형마다 '자기 바위'를 정해 두고, 가끔(25%) 다른 바위로 옮겨 간다.</summary>
        public Vector3 RockSpotFor(FishBrain fish, float bodyLength)
        {
            if (rockSpots.Count == 0) return RandomSwimPoint(bodyLength, 0.1f, 0.3f);
            if (!rockAssignment.TryGetValue(fish, out int idx))
                idx = rockAssignment.Count % rockSpots.Count;
            else if (Random.value < 0.25f)
                idx = (idx + 1 + Random.Range(0, rockSpots.Count - 1)) % rockSpots.Count;
            idx %= rockSpots.Count; // 장식을 지워 은신처 수가 줄었을 수 있음
            rockAssignment[fish] = idx;
            return rockSpots[idx] + new Vector3(Random.Range(-1.5f, 1.5f), Random.Range(-0.6f, 0.8f), Random.Range(-0.6f, 0.6f));
        }

        public Vector3 FloorPoint(float x, float z, float bodyLength)
        {
            float hx = size.x * 0.5f - bodyLength * 0.6f;
            // 기울어진 넙치가 바닥을 뚫지 않도록 몸 폭 절반만큼 띄움
            float lift = bodyLength * 0.22f * Mathf.Sin(flatfishTiltDeg * Mathf.Deg2Rad) + 0.05f;
            x = Mathf.Clamp(x, -hx, hx);
            z = Mathf.Clamp(z, SwimMin.z + 0.3f, SwimMax.z);
            return new Vector3(x, SandY(x, z) + lift, z);
        }

        /// <summary>수조 경계에 가까울수록 커지는 안쪽 방향 벡터.</summary>
        /// <summary>목표 지점이 놓일 수 있는 안쪽 영역 (벽 회피 구역 바깥).</summary>
        public Vector3 TargetMin(float bodyLength) =>
            new(SwimMin.x + bodyLength * 1.6f, FloorY + bodyLength * 1.0f + 0.4f, SwimMin.z + bodyLength * 0.7f);

        public Vector3 TargetMax(float bodyLength) =>
            new(SwimMax.x - bodyLength * 1.6f, SwimMax.y - bodyLength * 0.8f, SwimMax.z - bodyLength * 0.7f);

        public Vector3 ClampTarget(Vector3 p, float bodyLength)
        {
            Vector3 lo = TargetMin(bodyLength), hi = TargetMax(bodyLength);
            return new Vector3(
                lo.x < hi.x ? Mathf.Clamp(p.x, lo.x, hi.x) : 0f,
                lo.y < hi.y ? Mathf.Clamp(p.y, lo.y, hi.y) : (lo.y + hi.y) * 0.5f,
                lo.z < hi.z ? Mathf.Clamp(p.z, lo.z, hi.z) : size.z * 0.5f);
        }

        public Vector3 BoundsAvoidance(Vector3 p, float bodyLength)
        {
            float margin = bodyLength * 1.2f;
            Vector3 f = Vector3.zero;
            f.x += Push(p.x - SwimMin.x, margin) - Push(SwimMax.x - p.x, margin);
            f.y += Push(p.y - (FloorY + bodyLength * 0.4f), margin * 0.6f) - Push(SwimMax.y - p.y, margin * 0.6f);
            f.z += Push(p.z - SwimMin.z, margin * 0.5f) - Push(SwimMax.z - p.z, margin * 0.5f);
            return f;
        }

        static float Push(float dist, float margin) => dist >= margin ? 0f : Mathf.Pow(1f - Mathf.Max(dist, 0f) / margin, 2f);

        public Vector3 ClampInside(Vector3 p, float pad)
        {
            return new Vector3(
                Mathf.Clamp(p.x, SwimMin.x + pad, SwimMax.x - pad),
                Mathf.Clamp(p.y, FloorY + pad * 0.5f, SwimMax.y - pad * 0.5f),
                Mathf.Clamp(p.z, SwimMin.z, SwimMax.z));
        }

        public void ApplyDepthFog(FishBody body, float z) =>
            body.SetWaterFog(Mathf.Clamp01(z / size.z) * maxDepthFog);

        static Shader LoadShader(string name)
        {
            var s = Shader.Find(name);
            if (s == null) Debug.LogError($"[SonMat] 셰이더를 찾을 수 없음: {name}");
            return s;
        }
    }
}

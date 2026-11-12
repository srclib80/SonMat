using System.Collections.Generic;
using UnityEngine;

namespace SonMat.Tank
{
    /// <summary>
    /// 가상 수조: 환경(배경·빛줄기·바닥 커스틱·바위·기포)과 카메라를 만들고,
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
        public Color waterTop = new(0.16f, 0.52f, 0.70f);
        public Color waterBottom = new(0.02f, 0.12f, 0.22f);
        public Color sandColor = new(0.55f, 0.50f, 0.38f);
        [Range(0f, 1f)] public float maxDepthFog = 0.45f;

        [Header("카메라")]
        public float cameraFov = 38f;

        public Vector3 SwimMin { get; private set; }
        public Vector3 SwimMax { get; private set; }
        float FloorY => -size.y * 0.5f;

        readonly List<Vector3> rockSpots = new();
        Camera cam;
        Shader fishShader;
        Transform fishRoot;
        readonly List<FishInfo> fishes = new();

        public static FishTank Instance { get; private set; }
        public bool IsReady { get; private set; }
        public int FishCount => fishes.Count;
        public IReadOnlyList<FishInfo> Fishes => fishes;

        void Awake() => Instance = this;

        void Start()
        {
            if (Application.isMobilePlatform) Screen.orientation = ScreenOrientation.LandscapeLeft;

            SwimMin = new Vector3(-size.x * 0.5f, FloorY, 0.6f);
            SwimMax = new Vector3(size.x * 0.5f, size.y * 0.5f - 0.6f, size.z - 0.6f);

            fishShader = LoadShader("SonMat/FishUnlit");
            SetupCamera();
            BuildEnvironment();
            fishRoot = new GameObject("Fish").transform;
            fishRoot.SetParent(transform, false);
            SpawnFish();
            IsReady = true;
        }

        void LateUpdate() => FitCamera();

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
            FitCamera();
        }

        /// <summary>화면 비율에 맞춰 수조 앞면이 꽉 차도록 카메라 거리 조절.</summary>
        void FitCamera()
        {
            if (cam == null) return;
            float halfV = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float halfH = halfV * cam.aspect;
            float distW = size.x * 0.5f / halfH;
            float distH = size.y * 0.5f / halfV;
            float dist = Mathf.Max(distW, distH); // 수조 앞면 전체가 보이도록 (남는 쪽은 배경이 채움)
            cam.transform.SetPositionAndRotation(new Vector3(0f, 0.6f, -dist), Quaternion.Euler(2.5f, 0f, 0f));
        }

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
            back.GetComponent<MeshRenderer>().sharedMaterial = backMat;

            // 바닥: 모래 + 커스틱
            var floor = CreateQuad("Floor", env, new Vector3(0f, FloorY, size.z * 0.5f), Quaternion.Euler(90f, 0f, 0f),
                                   new Vector3(size.x * 2.2f, size.z * 2f, 1f));
            var sandMat = new Material(LoadShader("SonMat/TankSurface"));
            sandMat.SetColor("_Color", sandColor);
            sandMat.SetColor("_WaterColor", waterBottom);
            floor.GetComponent<MeshRenderer>().sharedMaterial = sandMat;

            // 바위 (볼락형 정지 유영 지점)
            var rockShader = LoadShader("SonMat/TankSurface");
            Color[] rockColors = { new(0.42f, 0.38f, 0.32f), new(0.36f, 0.35f, 0.33f), new(0.46f, 0.42f, 0.34f), new(0.30f, 0.31f, 0.30f) };
            var rockMats = new Material[rockColors.Length];
            for (int i = 0; i < rockColors.Length; i++)
            {
                rockMats[i] = new Material(rockShader);
                rockMats[i].SetColor("_Color", rockColors[i]);
                rockMats[i].SetColor("_WaterColor", waterBottom);
                rockMats[i].SetFloat("_CausticStrength", 0.45f);
            }
            var rng = new System.Random(7);
            float[] rockXs = { -0.36f, 0.30f, -0.05f };
            foreach (float fx in rockXs)
            {
                float x = fx * size.x + (float)(rng.NextDouble() - 0.5) * 2f;
                float z = size.z * (0.55f + (float)rng.NextDouble() * 0.3f);
                var cluster = new GameObject("Rocks").transform;
                cluster.SetParent(env, false);
                cluster.localPosition = new Vector3(x, FloorY, z);
                for (int i = 0; i < 4; i++)
                {
                    var rock = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    Destroy(rock.GetComponent<Collider>());
                    rock.name = "Rock";
                    rock.transform.SetParent(cluster, false);
                    float s = 1.2f + (float)rng.NextDouble() * 2.2f;
                    rock.transform.localScale = new Vector3(s * 1.4f, s * 0.8f, s);
                    rock.transform.localPosition = new Vector3(((float)rng.NextDouble() - 0.5f) * 3f, s * 0.2f,
                                                               ((float)rng.NextDouble() - 0.5f) * 2f);
                    rock.transform.localRotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, ((float)rng.NextDouble() - 0.5f) * 20f);
                    rock.GetComponent<MeshRenderer>().sharedMaterial = rockMats[rng.Next(rockMats.Length)];
                }
                // 바위 앞쪽 살짝 위가 정지 유영 지점
                rockSpots.Add(new Vector3(x, FloorY + 2.2f, z - 2.2f));
            }

            // 기포
            float[] bubbleXs = { -0.42f, 0.38f };
            foreach (float fx in bubbleXs)
                CreateBubbles(env, new Vector3(fx * size.x, FloorY + 0.2f, size.z * 0.75f));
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

        void CreateBubbles(Transform parent, Vector3 pos)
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
            rockAssignment[fish] = idx;
            return rockSpots[idx] + new Vector3(Random.Range(-1.5f, 1.5f), Random.Range(-0.6f, 0.8f), Random.Range(-0.6f, 0.6f));
        }

        public Vector3 FloorPoint(float x, float z, float bodyLength)
        {
            float hx = size.x * 0.5f - bodyLength * 0.6f;
            // 기울어진 넙치가 바닥을 뚫지 않도록 몸 폭 절반만큼 띄움
            float lift = bodyLength * 0.22f * Mathf.Sin(flatfishTiltDeg * Mathf.Deg2Rad) + 0.05f;
            return new Vector3(Mathf.Clamp(x, -hx, hx), FloorY + lift, Mathf.Clamp(z, SwimMin.z + 0.3f, SwimMax.z));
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

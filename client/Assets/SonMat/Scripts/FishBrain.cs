using System.Collections.Generic;
using UnityEngine;

namespace SonMat.Tank
{
    /// <summary>
    /// 아키타입별 유영 행동.
    ///  - Compressed / Fusiform : 수조 중층을 순항
    ///  - Rockfish              : 바위 근처로 이동해 정지 유영(호버링)
    ///  - Flatfish              : 바닥에 붙어 쉬다가 가끔 짧게 미끄러지듯 이동
    ///  - schoolId 지정 시      : Boids 군영 (고등어)
    ///
    /// 측면 2.5D 표현을 위해 진행 방향은 화면 좌우(x)를 중심으로 제한한다.
    /// </summary>
    [RequireComponent(typeof(FishBody))]
    public class FishBrain : MonoBehaviour
    {
        public Archetype archetype;
        public string schoolId; // 비어 있으면 단독 행동

        [Header("속도 (몸길이/초)")]
        public float cruiseSpeed = 0.55f;
        public float acceleration = 0.6f;

        [Header("방향 전환")]
        public float turnRateDeg = 240f;
        public float maxYawDeg = 30f;   // 화면 안쪽/바깥쪽으로 틀 수 있는 최대 각
        public float maxPitchDeg = 22f;

        FishTank tank;
        FishBody body;
        Vector3 velocity;
        Vector3 target;
        float dwellTimer;
        float yaw;     // 0 = 머리가 +x, 180 = -x
        float pitch;
        float facing = 1f;
        float flatfishRestTimer;
        bool flatfishGliding;
        float baseScaleX = 1f; // 넙치형 좌우 반전용 원래 x 스케일
        // 멈춤 감시: 정지 유영이 아닌데 일정 시간 거의 못 움직이면 목표를 새로 고른다
        const float StuckCheckInterval = 3f;
        float stuckTimer;
        Vector3 stuckCheckPos;

        // 먹이
        FishFood.Pellet food;
        float nextFoodLook, foodChaseT, fullUntil;
        int bites;
        // 놀람 (누르면 파닥이며 달아난다)
        float startleT;
        Vector3 startleDir;
        float hop;

        /// <summary>먹이를 먹을 때 (위치)</summary>
        public static event System.Action<FishBrain, Vector3> AteFood;

        /// <summary>입끝 월드 위치</summary>
        public Vector3 Mouth
        {
            get
            {
                var m = body.MouthUv;
                return transform.TransformPoint(new Vector3((m.x - 0.5f) * body.Length, (m.y - 0.5f) * body.Height, 0f));
            }
        }

        /// <summary>
        /// 놀라서 파닥이며 away 쪽으로 튀어 나간다. strong=false 면 옆에서 덩달아 놀란 정도 (파닥임 없이 살짝 피함).
        /// </summary>
        public void Startle(Vector3 away, bool strong = true)
        {
            away.z *= 0.4f;
            if (away.sqrMagnitude < 1e-4f) away = new Vector3(Random.value < 0.5f ? -1f : 1f, 0.3f, 0f);
            startleDir = away.normalized;
            startleT = strong ? 0.9f : 0.5f;
            if (strong) body.Flutter(0.9f);
            ReleaseFood();
            if (archetype != Archetype.Flatfish)
                velocity += startleDir * (strong ? 2.2f : 1.2f) * cruiseSpeed * L * 2f;
            else if (strong)
            {
                flatfishGliding = true; // 바닥에서 튀어 올라 옆으로 미끄러진다
                target = tank.FloorPoint(transform.position.x + Mathf.Sign(startleDir.x) * Random.Range(1.5f, 2.5f) * L, transform.position.z, L);
            }
        }

        void ReleaseFood()
        {
            if (food != null) FishFood.Instance?.Release(food, this);
            food = null;
            body.mouthTarget = 0f;
        }

        /// <summary>
        /// 먹이 쫓기. 먹이가 있으면 다가갈 방향(desired)을 주고 true. 입이 닿으면 먹는다.
        /// </summary>
        bool UpdateFeeding(out Vector3 desired)
        {
            desired = Vector3.zero;
            var ff = FishFood.Instance;
            if (ff == null || ff.Count == 0 || Time.time < fullUntil) { if (food != null) ReleaseFood(); return false; }
            if (food != null && (!food.alive || foodChaseT > 9f)) { ReleaseFood(); nextFoodLook = Time.time + 0.5f; } // 못 먹고 오래 쫓으면 다른 것
            bool flat = archetype == Archetype.Flatfish;
            if (food == null && Time.time >= nextFoodLook)
            {
                nextFoodLook = Time.time + Random.Range(0.25f, 0.7f);
                food = ff.Claim(this, Mouth, flat ? 4.5f : 14f, flat);
                foodChaseT = 0f;
            }
            if (food == null) { body.mouthTarget = 0f; return false; }
            foodChaseT += Time.deltaTime;

            Vector3 to = food.pos - Mouth;
            float d = to.magnitude;
            // 가까워지면 입을 미리 벌린다
            body.mouthTarget = d < 1.3f * L ? Mathf.Lerp(0.75f, 0.2f, d / (1.3f * L)) : 0f;
            if (d < Mathf.Max(0.22f * L, 0.3f))
            {
                var at = food.pos;
                ff.Eat(food);
                food = null;
                body.Chomp(2);
                body.mouthTarget = 0f;
                AteFood?.Invoke(this, at);
                if (++bites >= Random.Range(3, 6)) { bites = 0; fullUntil = Time.time + Random.Range(12f, 25f); } // 배부름
                nextFoodLook = Time.time + Random.Range(0.3f, 0.9f);
                return false;
            }
            float speed = cruiseSpeed * L * 2.4f * Mathf.Clamp(d / L, 0.3f, 1f);
            desired = to / Mathf.Max(d, 1e-4f) * speed;
            return true;
        }

        static readonly List<FishBrain> All = new();
        static readonly Dictionary<string, Vector3> SchoolTargets = new();

        float L => body.Length;

        public void Init(FishTank owner)
        {
            tank = owner;
            body = GetComponent<FishBody>();
            facing = Random.value < 0.5f ? 1f : -1f;
            baseScaleX = Mathf.Abs(transform.localScale.x);
            yaw = facing > 0 ? 0f : 180f;
            velocity = new Vector3(facing * cruiseSpeed * L * 0.5f, 0f, 0f);

            switch (archetype)
            {
                case Archetype.Rockfish:
                    cruiseSpeed = 0.3f;
                    body.tailAmplitude = 0.09f;
                    break;
                case Archetype.Fusiform:
                    cruiseSpeed = string.IsNullOrEmpty(schoolId) ? 0.6f : 0.85f;
                    body.tailAmplitude = 0.13f;
                    maxPitchDeg = 12f;
                    body.wavesPerBody = 1.0f;
                    break;
                case Archetype.Flatfish:
                    cruiseSpeed = 0.7f;
                    body.tailAmplitude = 0.07f;
                    body.headAmplitude = 0.02f;
                    body.wavesPerBody = 1.4f;
                    flatfishRestTimer = Random.Range(2f, 6f);
                    break;
            }
            PickTarget();
        }

        void OnEnable() => All.Add(this);
        void OnDisable() { All.Remove(this); ReleaseFood(); }

        void Update()
        {
            if (tank == null) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);

            if (archetype == Archetype.Flatfish)
            {
                UpdateFlatfish(dt);
                return;
            }

            Vector3 desired;
            bool feeding = false;
            if (startleT > 0f)
            {
                startleT -= dt;
                desired = startleDir * cruiseSpeed * L * 3f;
            }
            else if (UpdateFeeding(out var toFood)) { desired = toFood; feeding = true; }
            else desired = !string.IsNullOrEmpty(schoolId) ? SchoolSteer() : SoloSteer(dt);
            desired += tank.BoundsAvoidance(transform.position, L) * cruiseSpeed * L * 2f;
            if (!feeding) desired += Separation() * cruiseSpeed * L * 1.5f;

            // 측면 뷰 유지: 깊이(z) 방향 속도는 좌우 속도에 비례해서만 허용 (먹이를 쫓을 땐 더 자유롭게)
            float maxZ = Mathf.Abs(desired.x) * Mathf.Tan((feeding ? 65f : maxYawDeg) * Mathf.Deg2Rad) + (feeding ? 0.4f : 0.05f) * L;
            desired.z = Mathf.Clamp(desired.z, -maxZ, maxZ);

            float acc = acceleration * (feeding ? 2.5f : startleT > 0f ? 6f : 1f);
            velocity = Vector3.MoveTowards(velocity, desired, acc * L * dt);
            transform.position += velocity * dt;
            transform.position = tank.ClampInside(transform.position, L * 0.3f);
            CheckStuck(dt);

            UpdateOrientation(dt);
            UpdateBodyWave();
            tank.ApplyDepthFog(body, transform.position.z);
        }

        // ---------------- 단독 유영 ----------------

        Vector3 SoloSteer(float dt)
        {
            Vector3 toTarget = target - transform.position;
            float dist = toTarget.magnitude;
            float speed = cruiseSpeed * L;

            if (archetype == Archetype.Rockfish)
            {
                if (dwellTimer > 0f)
                {
                    // 정지 유영: 제자리에서 미세하게 흔들림
                    dwellTimer -= dt;
                    if (dwellTimer <= 0f) PickTarget();
                    float t = Time.time + GetInstanceID();
                    return new Vector3(Mathf.Sin(t * 0.7f) * 0.03f * L * facing,
                                       Mathf.Sin(t * 1.1f) * 0.02f * L, 0f);
                }
                if (dist < 0.3f * L)
                {
                    dwellTimer = Random.Range(2.5f, 6f);
                    return Vector3.zero;
                }
            }
            else if (dist < 0.6f * L)
            {
                PickTarget();
            }

            // 목표 근처에서 감속
            float arrive = Mathf.Clamp01(dist / (1.5f * L));
            return toTarget.normalized * speed * Mathf.Max(arrive, 0.25f);
        }

        void PickTarget()
        {
            target = archetype == Archetype.Rockfish ? tank.RockSpotFor(this, L) : tank.RandomSwimPoint(L, 0.2f, 0.85f);
            // 측면 뷰에서 지나치게 위아래로만 움직이지 않도록 좌우 이동 폭 확보.
            // 목표는 반드시 벽 회피 구역 바깥(안쪽)에 둔다. 가장자리에 두면 벽 회피 힘과 맞서 제자리에 갇힌다.
            if (archetype != Archetype.Rockfish && Mathf.Abs(target.x - transform.position.x) < 2f * L)
            {
                float dir = Mathf.Sign(target.x - transform.position.x + 0.01f);
                float x = transform.position.x + dir * 3f * L;
                if (x < tank.TargetMin(L).x || x > tank.TargetMax(L).x) x = transform.position.x - dir * 3f * L; // 반대쪽으로
                target.x = x;
            }
            target = tank.ClampTarget(target, L);
            stuckTimer = 0f;
            stuckCheckPos = transform.position;
        }

        void CheckStuck(float dt)
        {
            if (dwellTimer > 0f) { stuckTimer = 0f; stuckCheckPos = transform.position; return; }
            stuckTimer += dt;
            if (stuckTimer < StuckCheckInterval) return;
            if ((transform.position - stuckCheckPos).magnitude < 0.3f * L)
            {
                if (string.IsNullOrEmpty(schoolId)) PickTarget();
                else SchoolTargets.Remove(schoolId); // 무리 목표를 새로 정하게 함
            }
            stuckTimer = 0f;
            stuckCheckPos = transform.position;
        }

        /// <summary>다른 물고기(같은 무리 제외)와 화면상 겹치지 않도록 밀어내는 힘.</summary>
        Vector3 Separation()
        {
            Vector3 push = Vector3.zero;
            Vector3 p = transform.position;
            foreach (var other in All)
            {
                if (other == this || other.archetype == Archetype.Flatfish) continue;
                if (!string.IsNullOrEmpty(schoolId) && other.schoolId == schoolId) continue;
                Vector3 d = p - other.transform.position;
                // 화면에서 겹쳐 보이는지가 중요하므로 깊이(z) 차이는 덜 반영
                float rx = (L + other.L) * 0.5f, ry = (body.Height + other.body.Height) * 0.6f + 0.3f;
                float nx = d.x / rx, ny = d.y / ry, nz = d.z / (rx * 1.5f);
                float n2 = nx * nx + ny * ny + nz * nz;
                if (n2 >= 1f) continue;
                float w = 1f - Mathf.Sqrt(n2);
                var dir = new Vector3(d.x / rx, d.y / ry * 1.5f, d.z / rx);
                if (dir.sqrMagnitude < 1e-6f) dir = Random.onUnitSphere;
                push += dir.normalized * w;
            }
            return push;
        }

        // ---------------- 군영 (Boids) ----------------

        Vector3 SchoolSteer()
        {
            if (!SchoolTargets.TryGetValue(schoolId, out var st) || (st - transform.position).sqrMagnitude < (1.5f * L) * (1.5f * L))
            {
                st = tank.ClampTarget(tank.RandomSwimPoint(L, 0.3f, 0.9f), L);
                SchoolTargets[schoolId] = st;
            }

            Vector3 sep = Vector3.zero, align = Vector3.zero, center = Vector3.zero;
            int n = 0;
            float radius = 3f * L;
            foreach (var other in All)
            {
                if (other == this || other.schoolId != schoolId) continue;
                Vector3 d = transform.position - other.transform.position;
                float dist = d.magnitude;
                if (dist > radius || dist < 1e-4f) continue;
                n++;
                align += other.velocity;
                center += other.transform.position;
                if (dist < 0.9f * L) sep += d / (dist * dist) * L;
            }

            float speed = cruiseSpeed * L;
            Vector3 desired = (st - transform.position).normalized * 1.0f;
            if (n > 0)
            {
                desired += (align / n).normalized * 1.0f;
                desired += ((center / n) - transform.position).normalized * 0.7f;
                desired += sep * 1.8f;
            }
            return desired.normalized * speed;
        }

        // ---------------- 넙치형 ----------------

        void UpdateFlatfish(float dt)
        {
            // 바닥 가까이 떨어진 먹이를 먹으러 미끄러진다
            if (startleT <= 0f && UpdateFeeding(out _) && food != null)
            {
                flatfishGliding = true;
                float side = Mathf.Sign(food.pos.x - transform.position.x + 0.001f);
                target = tank.FloorPoint(food.pos.x - side * body.Length * 0.4f, food.pos.z, L);
            }
            if (startleT > 0f)
            {
                // 파닥이며 살짝 떠올랐다 내려앉기
                startleT -= dt;
                float h = Mathf.Sin(Mathf.Clamp01(1f - startleT / 0.9f) * Mathf.PI) * 0.35f * L;
                transform.position += Vector3.up * (h - hop);
                hop = h;
            }
            else if (hop != 0f) { transform.position -= Vector3.up * hop; hop = 0f; }

            if (!flatfishGliding)
            {
                // 바닥에서 쉬는 중: 지느러미 가장자리만 천천히 물결
                body.frequency = 0.6f;
                body.amplitudeScale = 0.15f;
                flatfishRestTimer -= dt;
                if (flatfishRestTimer <= 0f)
                {
                    flatfishGliding = true;
                    float dir = Random.value < 0.5f ? -1f : 1f;
                    target = tank.FloorPoint(transform.position.x + dir * Random.Range(1.5f, 4f) * L, transform.position.z, L);
                }
            }
            else
            {
                Vector3 to = target - transform.position;
                to.y = 0f;
                float dist = to.magnitude;
                float speed = cruiseSpeed * L * Mathf.Clamp01(dist / L + 0.2f) * (food != null || startleT > 0f ? 1.8f : 1f);
                transform.position += to.normalized * Mathf.Min(speed * dt, dist);
                body.frequency = food != null ? 3f : 2.4f;
                body.amplitudeScale = 1f;
                if (Mathf.Abs(to.x) > 0.05f * L) facing = Mathf.Sign(to.x);
                if (dist < 0.05f * L)
                {
                    flatfishGliding = false;
                    flatfishRestTimer = Random.Range(4f, 9f);
                }
            }

            // 바닥에 누운 자세: 몸 평면을 바닥과 나란히 두고, 관람 각도를 위해 카메라 쪽으로 기울임.
            // 좌우 방향은 회전 대신 x 스케일 반전으로 처리해야 기울기가 카메라 쪽으로 유지된다.
            transform.rotation = Quaternion.Euler(90f - tank.flatfishTiltDeg, 0f, 0f);
            var s = transform.localScale;
            s.x = Mathf.MoveTowards(s.x, baseScaleX * facing, baseScaleX * 4f * dt);
            transform.localScale = s;
            tank.ApplyDepthFog(body, transform.position.z);
        }

        // ---------------- 공통 ----------------

        void UpdateOrientation(float dt)
        {
            Vector3 v = velocity;
            if (Mathf.Abs(v.x) > 0.08f * L) facing = Mathf.Sign(v.x);

            // 진행 방향을 바라보되, 화면과 거의 평행하도록 yaw 제한
            float baseYaw = facing > 0 ? 0f : 180f;
            float offset = Mathf.Atan2(-v.z * facing, Mathf.Abs(v.x) + 1e-4f) * Mathf.Rad2Deg;
            offset = Mathf.Clamp(offset, -maxYawDeg, maxYawDeg);
            // heading = (cos yaw, 0, -sin yaw) 이므로 오른쪽: yaw = atan2(-vz, |vx|), 왼쪽: yaw = 180 + atan2(vz, |vx|)
            float targetYaw = baseYaw + offset;
            yaw = Mathf.MoveTowardsAngle(yaw, targetYaw, turnRateDeg * dt);

            float horiz = new Vector2(v.x, v.z).magnitude;
            float targetPitch = Mathf.Clamp(Mathf.Atan2(v.y, horiz + 0.15f * L) * Mathf.Rad2Deg, -maxPitchDeg, maxPitchDeg);
            pitch = Mathf.MoveTowards(pitch, targetPitch, 60f * dt);

            transform.rotation = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(0f, 0f, pitch);
        }

        void UpdateBodyWave()
        {
            float speedBl = velocity.magnitude / Mathf.Max(L, 1e-4f); // 몸길이/초
            float turning = Mathf.Abs(Mathf.DeltaAngle(yaw, facing > 0 ? 0f : 180f)) / 180f;

            float idle = archetype == Archetype.Rockfish ? 0.25f : 0.3f;
            body.amplitudeScale = Mathf.Clamp(idle + speedBl / Mathf.Max(cruiseSpeed, 0.1f) * 0.7f + turning * 0.6f, 0f, 1.4f);
            body.frequency = 0.8f + speedBl * 2.2f + turning * 1.5f;
        }
    }
}

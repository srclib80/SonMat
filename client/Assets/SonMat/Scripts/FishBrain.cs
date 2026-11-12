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
        void OnDisable() => All.Remove(this);

        void Update()
        {
            if (tank == null) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);

            if (archetype == Archetype.Flatfish)
            {
                UpdateFlatfish(dt);
                return;
            }

            Vector3 desired = !string.IsNullOrEmpty(schoolId) ? SchoolSteer() : SoloSteer(dt);
            desired += tank.BoundsAvoidance(transform.position, L) * cruiseSpeed * L * 2f;
            desired += Separation() * cruiseSpeed * L * 1.5f;

            // 측면 뷰 유지: 깊이(z) 방향 속도는 좌우 속도에 비례해서만 허용
            float maxZ = Mathf.Abs(desired.x) * Mathf.Tan(maxYawDeg * Mathf.Deg2Rad) + 0.05f * L;
            desired.z = Mathf.Clamp(desired.z, -maxZ, maxZ);

            velocity = Vector3.MoveTowards(velocity, desired, acceleration * L * dt);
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
                float speed = cruiseSpeed * L * Mathf.Clamp01(dist / L + 0.2f);
                transform.position += to.normalized * Mathf.Min(speed * dt, dist);
                body.frequency = 2.4f;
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

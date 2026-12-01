using System;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

namespace SonMat.Tank
{
    /// <summary>
    /// 사료: 수면 위에서 한 줌 뿌리면 잠깐 떠 있다가 천천히 흔들리며 가라앉고, 바닥에 닿으면 한동안 남아 있다가 사라진다.
    /// 물고기(FishBrain)는 가까운 알갱이를 골라(Claim) 다가가 먹는다(Eat).
    /// 알갱이는 파티클 하나로 그린다 (위치는 여기서 직접 계산).
    /// </summary>
    public class FishFood : MonoBehaviour
    {
        public static FishFood Instance { get; private set; }

        public class Pellet
        {
            public Vector3 pos, vel;
            public float size, seed, age, floatT, floorT;
            public bool alive = true, inWater, onFloor;
            public FishBrain claimedBy;
            public Color color;
        }

        const int MaxPellets = 150;
        const float FloorLife = 40f;    // 바닥에 남아 있는 시간 (초)
        const float SinkSpeed = 0.42f;  // 가라앉는 속도 (단위/초)

        readonly List<Pellet> pellets = new();
        FishTank tank;
        ParticleSystem ps;
        ParticleSystem.Particle[] buf = new ParticleSystem.Particle[MaxPellets];

        /// <summary>알갱이가 물에 떨어질 때 (위치)</summary>
        public event Action<Vector3> Plopped;
        /// <summary>물고기가 알갱이를 먹을 때 (위치)</summary>
        public event Action<Vector3> Eaten;

        public int Count => pellets.Count;
        float SurfaceY => tank.size.y * 0.5f - 0.15f;

        public void Init(FishTank owner, Shader shader)
        {
            Instance = this;
            tank = owner;
            var go = new GameObject("FishFood");
            go.transform.SetParent(owner.transform, false);
            ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.maxParticles = MaxPellets;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = 1000f;
            main.startSpeed = 0f;
            var em = ps.emission; em.enabled = false;
            var shape = ps.shape; shape.enabled = false;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = new Material(shader);
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.sortingFudge = -10f; // 물고기보다 살짝 앞에 그려지도록 (같은 깊이일 때)
            ps.Play();
        }

        /// <summary>x(월드) 근처 수면 위에서 사료 한 줌을 뿌린다.</summary>
        public void Drop(float x, int count = 12)
        {
            float hx = tank.size.x * 0.5f - 1f;
            x = Mathf.Clamp(x, -hx, hx);
            float zc = Random.Range(1.5f, tank.size.z - 2.5f);
            for (int i = 0; i < count; i++)
            {
                if (pellets.Count >= MaxPellets) pellets.RemoveAt(0); // 너무 많으면 오래된 것부터
                float t = Random.value;
                pellets.Add(new Pellet
                {
                    pos = new Vector3(x + Random.Range(-1.1f, 1.1f), tank.size.y * 0.5f + 0.4f + Random.Range(0f, 1.2f), zc + Random.Range(-1.2f, 1.2f)),
                    vel = new Vector3(Random.Range(-0.4f, 0.4f), Random.Range(-1.5f, 0f), 0f),
                    size = Random.Range(0.13f, 0.2f),
                    seed = Random.Range(0f, 100f),
                    floatT = Random.Range(0.2f, 1.6f), // 잠깐 수면에 떠 있다가 가라앉는다
                    color = Color.Lerp(new Color(0.62f, 0.36f, 0.16f), new Color(0.78f, 0.52f, 0.24f), t),
                });
            }
        }

        /// <summary>
        /// 물고기가 먹으러 갈 알갱이를 고른다. 아직 아무도 고르지 않은 가장 가까운 것 우선,
        /// 없으면 남이 고른 것이라도 (서로 다투며 먹는다).
        /// </summary>
        public Pellet Claim(FishBrain fish, Vector3 from, float range, bool floorOnly)
        {
            Pellet best = null, bestTaken = null;
            float bd = range * range, bdTaken = range * range;
            float swimTop = tank.SwimMax.y + 0.3f;
            foreach (var p in pellets)
            {
                if (!p.alive || !p.inWater || p.floatT > 0f || p.pos.y > swimTop) continue;
                if (floorOnly && !p.onFloor) continue;
                float d = (p.pos - from).sqrMagnitude;
                if (p.claimedBy == null || p.claimedBy == fish) { if (d < bd) { bd = d; best = p; } }
                else if (d < bdTaken) { bdTaken = d; bestTaken = p; }
            }
            var pick = best ?? bestTaken;
            if (pick != null && pick.claimedBy == null) pick.claimedBy = fish;
            return pick;
        }

        public void Release(Pellet p, FishBrain fish)
        {
            if (p != null && p.claimedBy == fish) p.claimedBy = null;
        }

        public void Eat(Pellet p)
        {
            if (p == null || !p.alive) return;
            p.alive = false;
            pellets.Remove(p);
            Eaten?.Invoke(p.pos);
        }

        public void Clear()
        {
            foreach (var p in pellets) p.alive = false;
            pellets.Clear();
        }

        void Update()
        {
            if (tank == null) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            float surf = SurfaceY;
            for (int i = pellets.Count - 1; i >= 0; i--)
            {
                var p = pellets[i];
                p.age += dt;
                if (!p.inWater)
                {
                    // 공기 중: 빠르게 떨어진다
                    p.vel.y -= 14f * dt;
                    p.pos += p.vel * dt;
                    if (p.pos.y <= surf)
                    {
                        p.pos.y = surf;
                        p.inWater = true;
                        p.vel = new Vector3(p.vel.x * 0.2f, 0f, 0f);
                        Plopped?.Invoke(p.pos);
                    }
                }
                else if (p.floatT > 0f)
                {
                    // 수면에 떠서 살랑
                    p.floatT -= dt;
                    p.pos.x += Mathf.Sin(p.age * 1.7f + p.seed) * 0.08f * dt;
                    p.pos.y = surf + Mathf.Sin(p.age * 3f + p.seed) * 0.02f;
                }
                else if (!p.onFloor)
                {
                    // 가라앉으며 좌우로 흔들림
                    p.vel.y = Mathf.MoveTowards(p.vel.y, -SinkSpeed * (0.8f + 0.4f * Mathf.PerlinNoise(p.seed, 0f)), 0.6f * dt);
                    p.pos.y += p.vel.y * dt;
                    p.pos.x += Mathf.Sin(p.age * 1.6f + p.seed) * 0.22f * dt;
                    p.pos.z += Mathf.Cos(p.age * 1.1f + p.seed) * 0.12f * dt;
                    float floor = tank.SandY(p.pos.x, p.pos.z) + p.size * 0.4f;
                    if (p.pos.y <= floor) { p.pos.y = floor; p.onFloor = true; }
                }
                else
                {
                    p.floorT += dt;
                    if (p.floorT > FloorLife) { p.alive = false; pellets.RemoveAt(i); }
                }
            }
            Render();
        }

        void Render()
        {
            int n = pellets.Count;
            for (int i = 0; i < n; i++)
            {
                var p = pellets[i];
                float fade = p.onFloor ? Mathf.Clamp01((FloorLife - p.floorT) / 3f) : 1f;
                var c = p.color;
                // 깊을수록 물 색에 묻힌다
                c = Color.Lerp(c, new Color(0.1f, 0.3f, 0.42f), Mathf.Clamp01(p.pos.z / tank.size.z) * 0.45f);
                c.a = fade;
                buf[i] = new ParticleSystem.Particle
                {
                    position = p.pos, // 수조는 월드 원점 기준 (물고기 위치와 같은 좌표)
                    startSize = p.size,
                    startColor = c,
                    remainingLifetime = 1000f,
                    startLifetime = 1000f,
                };
            }
            ps.SetParticles(buf, n);
        }
    }
}

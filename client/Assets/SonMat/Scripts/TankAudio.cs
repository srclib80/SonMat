using UnityEngine;

namespace SonMat.Tank
{
    /// <summary>
    /// 수족관 소리. 소리 파일 없이 코드로 합성한다.
    ///  - 배경: 낮은 물소리 + 여과기 웅웅 + 가끔 똑똑 물방울 (끊김 없이 반복)
    ///  - 기포: 보글보글 (짧게 올라가는 음 여러 개가 무리 지어)
    ///  - 파닥파닥 (물고기를 누를 때), 퐁 (사료가 물에 떨어질 때), 뽁 (사료를 먹을 때)
    /// 수조 화면에서만 들리고 (SetActive), 소리 끄기는 기기에 저장된다.
    /// </summary>
    public class TankAudio : MonoBehaviour
    {
        public static TankAudio Instance { get; private set; }

        const int SR = 22050;
        const string PrefKey = "sonmat.sound";

        AudioSource ambient;
        AudioSource[] fx;
        int fxNext;
        AudioClip[] bubbleClips, plopClips, eatClips;
        AudioClip flutterClip;

        bool active;
        float vol; // 0..1 (화면 전환·소리 끄기 때 부드럽게)
        float nextBurst, nextBlip;
        int burstLeft;
        float burstPan;
        System.Random rng;

        bool muted;
        public bool Muted
        {
            get => muted;
            set { muted = value; PlayerPrefs.SetInt(PrefKey, value ? 0 : 1); PlayerPrefs.Save(); }
        }

        void Awake()
        {
            Instance = this;
            muted = PlayerPrefs.GetInt(PrefKey, 1) == 0;
            rng = new System.Random(20261201);
            ambient = NewSource(true);
            ambient.clip = MakeAmbient(12f);
            fx = new AudioSource[10];
            for (int i = 0; i < fx.Length; i++) fx[i] = NewSource(false);

            bubbleClips = new AudioClip[10];
            for (int i = 0; i < bubbleClips.Length; i++) bubbleClips[i] = MakeBubble(i);
            plopClips = new AudioClip[4];
            for (int i = 0; i < plopClips.Length; i++) plopClips[i] = MakePlop(i);
            eatClips = new AudioClip[3];
            for (int i = 0; i < eatClips.Length; i++) eatClips[i] = MakeEat(i);
            flutterClip = MakeFlutter();
        }

        AudioSource NewSource(bool loop)
        {
            var s = gameObject.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.loop = loop;
            s.spatialBlend = 0f;
            return s;
        }

        /// <summary>수조 화면이 보일 때만 true.</summary>
        public void SetActive(bool on) => active = on;

        void Update()
        {
            float target = active && !Muted ? 1f : 0f;
            vol = Mathf.MoveTowards(vol, target, Time.unscaledDeltaTime / (target > vol ? 1.2f : 0.35f));
            ambient.volume = 0.3f * vol;
            if (vol > 0f && !ambient.isPlaying) ambient.Play();
            else if (vol <= 0f && ambient.isPlaying) ambient.Pause();
            if (vol <= 0f) return;

            // 보글보글: 몇 개씩 무리 지어 올라오는 기포
            float t = Time.unscaledTime;
            if (burstLeft <= 0 && t >= nextBurst)
            {
                burstLeft = Rand(3, 10);
                burstPan = R(-0.5f, 0.5f);
                nextBlip = t;
                nextBurst = t + R(0.7f, 2.4f);
            }
            if (burstLeft > 0 && t >= nextBlip)
            {
                burstLeft--;
                nextBlip = t + R(0.03f, 0.11f);
                Play(bubbleClips[Rand(0, bubbleClips.Length)], R(0.08f, 0.2f), burstPan + R(-0.15f, 0.15f), R(0.9f, 1.15f));
            }
        }

        void Play(AudioClip clip, float volume, float pan, float pitch = 1f)
        {
            if (vol <= 0.01f || clip == null) return;
            var s = fx[fxNext++ % fx.Length];
            s.clip = clip;
            s.volume = volume * vol;
            s.panStereo = Mathf.Clamp(pan, -1f, 1f);
            s.pitch = pitch;
            s.Play();
        }

        /// <summary>화면 x(픽셀) → 좌우 소리 위치</summary>
        public static float PanAt(float screenX) => Screen.width > 0 ? Mathf.Clamp((screenX / Screen.width) * 2f - 1f, -1f, 1f) * 0.7f : 0f;

        public void PlayFlutter(float pan) => Play(flutterClip, 0.55f, pan, R(0.92f, 1.08f));
        public void PlayPlop(float pan) => Play(plopClips[Rand(0, plopClips.Length)], R(0.18f, 0.32f), pan, R(0.9f, 1.2f));
        public void PlayEat(float pan) => Play(eatClips[Rand(0, eatClips.Length)], R(0.35f, 0.5f), pan, R(0.85f, 1.15f));

        // ================================================================ 합성

        float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
        int Rand(int a, int bExclusive) => rng.Next(a, bExclusive);
        float White() => (float)rng.NextDouble() * 2f - 1f;

        static AudioClip Clip(string name, float[] data)
        {
            var c = AudioClip.Create(name, data.Length, 1, SR, false);
            c.SetData(data, 0);
            return c;
        }

        static void Normalize(float[] d, float peak)
        {
            float m = 1e-6f;
            foreach (var v in d) m = Mathf.Max(m, Mathf.Abs(v));
            float k = peak / m;
            for (int i = 0; i < d.Length; i++) d[i] *= k;
        }

        /// <summary>RBJ 대역 통과 필터 (중심 f, 0dB 봉우리)</summary>
        struct BandPass
        {
            float b0, b2, a1, a2, x1, x2, y1, y2;
            public BandPass(float f, float q)
            {
                float w = 2f * Mathf.PI * f / SR, al = Mathf.Sin(w) / (2f * q), a0 = 1f + al;
                b0 = al / a0; b2 = -al / a0; a1 = -2f * Mathf.Cos(w) / a0; a2 = (1f - al) / a0;
                x1 = x2 = y1 = y2 = 0f;
            }
            public float Run(float x)
            {
                float y = b0 * x + b2 * x2 - a1 * y1 - a2 * y2;
                x2 = x1; x1 = x; y2 = y1; y1 = y;
                return y;
            }
        }

        AudioClip MakeAmbient(float seconds)
        {
            int n = (int)(seconds * SR), fade = SR; // 끝 1초를 처음과 겹쳐 이음매 없이
            var a = new float[n + fade];
            float brown = 0f, lp = 0f, lp2 = 0f;
            var trickle = new BandPass(1500f, 1.1f);
            var drip = new BandPass(2600f, 3f);
            float dripEnv = 0f, nextDrip = 0.3f;
            for (int i = 0; i < a.Length; i++)
            {
                float t = (float)i / SR;
                // 낮은 물소리 (갈색 잡음을 한 번 더 낮게 거름)
                brown = (brown + White() * 0.02f) * 0.998f;
                lp += (brown - lp) * 0.08f;
                lp2 += (lp - lp2) * 0.08f;
                float swell = 0.8f + 0.2f * Mathf.Sin(2f * Mathf.PI * t / 6f);
                float low = lp2 * 6f * swell;
                // 여과기에서 흘러내리는 물: 걸러진 잡음이 느리게 출렁
                float flow = trickle.Run(White()) * 0.06f * (0.6f + 0.4f * Mathf.Sin(2f * Mathf.PI * t / 4f + 1f));
                // 가끔 똑, 똑
                if (t >= nextDrip) { dripEnv = 1f; nextDrip = t + R(0.15f, 0.9f); }
                dripEnv *= 0.9985f;
                float d = drip.Run(White()) * dripEnv * 0.05f;
                // 여과기 모터 웅웅 (아주 작게)
                float hum = Mathf.Sin(2f * Mathf.PI * 100f * t) * 0.012f + Mathf.Sin(2f * Mathf.PI * 200f * t) * 0.005f;
                a[i] = low + flow + d + hum;
            }
            var o = new float[n];
            for (int i = 0; i < n; i++) o[i] = a[i];
            for (int i = 0; i < fade; i++)
            {
                float k = (float)i / fade;
                o[i] = a[i] * k + a[n + i] * (1f - k);
            }
            Normalize(o, 0.7f);
            return Clip("tank_ambient", o);
        }

        AudioClip MakeBubble(int k)
        {
            // 기포가 떨어져 나올 때 울림: 짧게 '뽀' 하고 음이 올라간다
            float dur = R(0.035f, 0.11f), f0 = R(480f, 1350f);
            int n = (int)(dur * 1.6f * SR);
            var d = new float[n];
            float ph = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / SR, u = t / dur;
                float f = f0 * (1f + 1.8f * Mathf.Pow(Mathf.Min(u, 1.5f), 1.2f));
                ph += 2f * Mathf.PI * f / SR;
                float env = Mathf.Min(1f, t / 0.0015f) * Mathf.Exp(-t / (dur * 0.35f));
                d[i] = (Mathf.Sin(ph) + 0.15f * Mathf.Sin(2f * ph)) * env;
            }
            Normalize(d, 0.9f);
            return Clip("bubble" + k, d);
        }

        AudioClip MakePlop(int k)
        {
            // 퐁: 높은 음에서 빠르게 내려가는 울림 + 처음 물 튀는 소리
            float n0 = 0.18f;
            int n = (int)(n0 * SR);
            var d = new float[n];
            float ph = 0f, top = R(800f, 1100f), bottom = R(260f, 360f);
            var splash = new BandPass(3200f, 0.7f);
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / SR;
                float f = bottom + (top - bottom) * Mathf.Exp(-t / 0.02f);
                ph += 2f * Mathf.PI * f / SR;
                float env = Mathf.Min(1f, t / 0.001f) * Mathf.Exp(-t / 0.045f);
                d[i] = Mathf.Sin(ph) * env + splash.Run(White()) * Mathf.Exp(-t / 0.006f) * 0.8f;
            }
            Normalize(d, 0.9f);
            return Clip("plop" + k, d);
        }

        AudioClip MakeEat(int k)
        {
            // 뽁: 낮고 짧은 입 다무는 소리
            int n = (int)(0.12f * SR);
            var d = new float[n];
            float ph = 0f, base0 = R(220f, 300f);
            var click = new BandPass(1800f, 1.5f);
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / SR;
                float f = base0 + 320f * Mathf.Exp(-t / 0.012f);
                ph += 2f * Mathf.PI * f / SR;
                float env = Mathf.Min(1f, t / 0.0006f) * Mathf.Exp(-t / 0.028f);
                d[i] = Mathf.Sin(ph) * env + click.Run(White()) * Mathf.Exp(-t / 0.004f) * 0.6f;
            }
            Normalize(d, 0.9f);
            return Clip("eat" + k, d);
        }

        AudioClip MakeFlutter()
        {
            // 파닥파닥: 물을 치는 소리 다섯 번, 점점 약하게
            int n = (int)(0.62f * SR);
            var d = new float[n];
            float[] hits = { 0f, 0.085f, 0.175f, 0.27f, 0.37f };
            float[] amps = { 1f, 0.85f, 0.75f, 0.55f, 0.4f };
            for (int h = 0; h < hits.Length; h++)
            {
                var slap = new BandPass(R(800f, 1200f), 0.8f);
                var spray = new BandPass(4200f, 0.6f);
                float thumpF = R(120f, 160f);
                int start = (int)(hits[h] * SR);
                for (int i = start; i < n; i++)
                {
                    float t = (float)(i - start) / SR;
                    if (t > 0.2f) break;
                    float w = White();
                    float v = slap.Run(w) * Mathf.Exp(-t / 0.018f)
                            + Mathf.Sin(2f * Mathf.PI * thumpF * t) * Mathf.Exp(-t / 0.03f) * 0.5f
                            + spray.Run(w) * Mathf.Exp(-t / 0.05f) * 0.35f;
                    d[i] += v * amps[h] * Mathf.Min(1f, t / 0.001f);
                }
            }
            Normalize(d, 0.9f);
            return Clip("flutter", d);
        }
    }
}

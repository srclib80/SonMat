// 물때 화면 바닷물. 메시 두 개에 같이 쓴다 (정점색으로 구분).
//   정점색 r = 물결로 오르내리는 정점(수면), g = 1 이면 앞 단면(유리처럼 잘라 본 물 속), 0 이면 수면
// 물결 높이·길이·속도·방향, 해변으로 밀려 올라오는 높이, 부서지는 파도는 파고와 바람에 맞춰 스크립트가 정한다.
Shader "SonMat/TideWater"
{
    Properties
    {
        _Shallow ("Shallow", Color) = (0.18,0.55,0.62,1)
        _Deep ("Deep", Color) = (0.03,0.18,0.3,1)
        _SkyRefl ("Sky reflection", Color) = (0.7,0.85,0.95,1)
        _Level ("Water level (world y)", Float) = 0
        _Amp ("Wave amplitude (world)", Float) = 0.12
        _Freq ("Wave frequency scale (1 = normal, small = long swell)", Float) = 1
        _Speed ("Wave speed scale", Float) = 1
        _Dir ("Wave direction (+1 right, -1 left)", Float) = 1
        _Choppy ("Choppiness (wind)", Range(0,1)) = 0.2
        _Sea ("Sea state 0 calm .. 1 storm", Range(0,1)) = 0.2
        _Runup ("Shore surge height (world)", Float) = 0.1
        _SurgeW ("Shore surge angular speed", Float) = 0.9
        _BedSlope ("Beach slope near shore (dy/dx)", Float) = 0.5
        _ShoreX ("Shoreline x at z=0", Float) = 5
        _ShoreSlope ("Shoreline dx/dz", Float) = 0.3
        _Light ("Light", Range(0,1.5)) = 1
        _SunDir ("Sun dir (world)", Vector) = (0.3,0.5,0.8,0)
        _Rain ("Rain ripples", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _Shallow, _Deep, _SkyRefl;
            float _Level, _Amp, _Freq, _Speed, _Dir, _Choppy, _Sea, _Runup, _SurgeW, _BedSlope, _ShoreX, _ShoreSlope, _Light, _Rain;
            float4 _SunDir;

            struct appdata { float4 vertex : POSITION; fixed4 color : COLOR; };
            struct v2f { float4 pos : SV_POSITION; float3 wpos : TEXCOORD0; fixed4 col : TEXCOORD1; float wave : TEXCOORD2; };

            // 큰 너울(파고) + 바람 잔물결(바람). 반환값은 대략 -1..1 (진폭 곱하기 전)
            float swell(float x, float z, float t)
            {
                float d = _Dir, f = _Freq, s = _Speed;
                return sin(x * 0.85 * f - d * t * 1.25 * s + z * 0.35 * f) * 0.5
                     + sin(x * 0.33 * f + z * 0.8 * f - d * t * 0.6 * s + 2.1) * 0.3
                     + sin(x * 1.9 * f - d * t * 1.9 * s + z * 1.05 * f + 1.3) * 0.2;
            }
            float ripple(float x, float z, float t)
            {
                float d = _Dir, s = 0.8 + _Choppy * 1.2;
                return sin(x * 4.1 - d * t * 3.3 * s + z * 2.3) * 0.6
                     + sin(x * 6.7 + z * 3.9 - d * t * 4.6 * s + 0.7) * 0.4;
            }
            float waveAt(float x, float z, float t)
            {
                // 잔물결 높이는 바람이 정하고 너울 높이와는 따로 (잔잔한 날도 바람 불면 자글자글)
                return swell(x, z, t) * _Amp + ripple(x, z, t) * (0.012 + _Choppy * 0.07);
            }
            float shoreDist(float3 wp) { return (_ShoreX + _ShoreSlope * wp.z) - wp.x; } // 바다 쪽이 +
            float surge01(float z, float t) { return 0.5 + 0.5 * sin(t * _SurgeW + z * 0.3); }

            v2f vert (appdata v)
            {
                v2f o;
                float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                float t = _Time.y;
                float w = waveAt(wp.x, wp.z, t);
                // 해안에 가까울수록 너울은 낮아지고 대신 물이 해변으로 밀려 올라왔다 빠진다
                float toShore = shoreDist(wp);
                float nearShore = smoothstep(7.0, 0.0, toShore);
                w *= lerp(1.0, 0.35, nearShore);
                w += _Runup * surge01(wp.z, t) * nearShore;
                // 멀리 갈수록 물결을 줄여 수평선이 반듯하게
                float far = saturate(1.0 - wp.z / 90.0);
                wp.y += w * v.color.r * far;
                o.wave = w;
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1));
                o.wpos = wp;
                o.col = v.color;
                return o;
            }

            float hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
            float vnoise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(hash(i), hash(i + float2(1, 0)), f.x), lerp(hash(i + float2(0, 1)), hash(i + float2(1, 1)), f.x), f.y);
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float t = _Time.y;
                float toShore = shoreDist(i.wpos);
                // 밀려 올라온 만큼 물가가 해변 쪽으로 움직인다
                float swash = _Runup * surge01(i.wpos.z, t) / max(_BedSlope, 0.15);
                float toEdge = toShore + swash;

                if (i.col.g > 0.5)
                {
                    // 앞 단면: 수면에서 멀수록 짙고 불투명. 수면 바로 아래 밝은 띠. 거친 날은 흙탕물.
                    float depth = max(0.0, (_Level + i.wave) - i.wpos.y);
                    fixed3 c = lerp(_Shallow.rgb, _Deep.rgb, saturate(depth / 7.0));
                    c = lerp(c, fixed3(0.42, 0.45, 0.4), _Sea * 0.35 * saturate(1.0 - depth / 6.0));
                    c += smoothstep(0.35, 0.0, depth) * 0.18;
                    // 물속 거품 (거친 날 수면 아래)
                    float bub = smoothstep(0.6, 0.9, vnoise(float2(i.wpos.x * 3.0 + _Dir * t * 1.5, i.wpos.y * 3.0 - t * 0.7)));
                    c += bub * _Sea * smoothstep(1.4, 0.0, depth) * 0.35;
                    float rays = pow(saturate(sin(i.wpos.x * 0.7 + t * 0.4 + sin(i.wpos.x * 0.21) * 2.0) * 0.5 + 0.5), 6.0);
                    c += rays * 0.06 * saturate(1.0 - depth / 5.0) * (1.0 - _Sea);
                    float a = lerp(0.42, 0.88, saturate(depth / 5.0));
                    a *= lerp(0.55, 1.0, saturate(toShore / 3.0));
                    return fixed4(c * _Light, a);
                }

                // 수면 법선: 물결 높이의 기울기로
                float e = 0.06;
                float far = saturate(1.0 - i.wpos.z / 90.0);
                float h0 = waveAt(i.wpos.x, i.wpos.z, t);
                float hx = (waveAt(i.wpos.x + e, i.wpos.z, t) - h0) / e * far;
                float hz = (waveAt(i.wpos.x, i.wpos.z + e, t) - h0) / e * far;
                float3 n = normalize(float3(-hx, 1.0, -hz));
                float3 v = normalize(_WorldSpaceCameraPos - i.wpos);
                float fres = pow(1.0 - saturate(dot(n, v)), 3.0);
                fixed3 c = lerp(_Shallow.rgb, _SkyRefl.rgb, saturate(0.25 + fres * 0.9));
                c = lerp(c, _SkyRefl.rgb, saturate(i.wpos.z / 100.0) * 0.6);
                // 거친 날은 물빛이 탁하고 어둡다
                c = lerp(c, c * fixed3(0.8, 0.85, 0.82), _Sea * 0.5);
                float3 hdir = normalize(normalize(_SunDir.xyz) + v);
                c += pow(saturate(dot(n, hdir)), 90.0) * 0.8 * _SunDir.w;

                float grain = 0.55 + 0.45 * hash(floor(i.wpos.xz * 6.0));
                float cloudy = vnoise(i.wpos.xz * float2(0.9, 1.6) + float2(-_Dir * t * 0.4, 0.0));

                // 물가 거품: 거친 날일수록 넓게, 밀려 올라왔다 빠지는 물을 따라간다
                float band = lerp(0.9, 3.2, _Sea);
                float foam = smoothstep(band, 0.0, toEdge) * grain * lerp(0.5, 1.0, saturate(_Sea * 2.0)); // 잔잔한 날은 옅게
                // 부서지며 밀려오는 파도 줄 (파고가 높으면 먼 데서부터 여러 줄)
                float zone = lerp(0.0, 11.0, smoothstep(0.15, 0.9, _Sea));
                float spacing = lerp(1.6, 3.4, _Sea);
                float lineP = frac(toShore / spacing + t * _SurgeW * 0.16 + i.wpos.z * 0.02);
                float line_ = smoothstep(0.0, 0.05, lineP) * smoothstep(0.3, 0.06, lineP) * (0.45 + 0.55 * cloudy);
                foam += line_ * smoothstep(zone, zone * 0.45, toShore) * step(0.0, toShore) * saturate(_Sea * 1.6);
                // 흰 물결: 물결 꼭대기가 부서진다 (바람·파고가 셀수록 많이)
                float crest = smoothstep(lerp(0.95, 0.35, _Sea), 1.0, swell(i.wpos.x, i.wpos.z, t) * 1.1);
                foam += crest * saturate(_Choppy * 0.6 + _Sea) * (0.3 + 0.7 * cloudy) * 0.8;
                c = lerp(c, fixed3(0.95, 0.97, 1.0), saturate(foam));

                // 빗방울 동심원
                float2 cell = floor(i.wpos.xz * 1.5);
                float2 f = frac(i.wpos.xz * 1.5) - 0.5;
                float ph = frac(t * 1.3 + hash(cell) * 7.0);
                float ring = smoothstep(0.06, 0.0, abs(length(f) - ph * 0.45)) * (1.0 - ph);
                c += ring * _Rain * 0.25 * step(0.4, hash(cell + 9.0));

                float a = lerp(0.82, 0.96, fres);
                a = max(a, saturate(foam));
                return fixed4(c * _Light, a);
            }
            ENDCG
        }
    }
}

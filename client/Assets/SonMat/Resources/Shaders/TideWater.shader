// 물때 화면 바닷물. 메시 두 개에 같이 쓴다 (정점색으로 구분).
//   정점색 r = 물결로 오르내리는 정점(수면), g = 1 이면 앞 단면(유리처럼 잘라 본 물 속), 0 이면 수면
// 물결 크기·방향은 바람과 파고에 맞춰 스크립트가 정한다. 해안선 근처는 하얀 거품.
Shader "SonMat/TideWater"
{
    Properties
    {
        _Shallow ("Shallow", Color) = (0.18,0.55,0.62,1)
        _Deep ("Deep", Color) = (0.03,0.18,0.3,1)
        _SkyRefl ("Sky reflection", Color) = (0.7,0.85,0.95,1)
        _Level ("Water level (world y)", Float) = 0
        _Amp ("Wave amplitude", Float) = 0.12
        _Dir ("Wave direction (+1 right, -1 left)", Float) = 1
        _Choppy ("Choppiness", Range(0,1)) = 0.2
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
            float _Level, _Amp, _Dir, _Choppy, _ShoreX, _ShoreSlope, _Light, _Rain;
            float4 _SunDir;

            struct appdata { float4 vertex : POSITION; fixed4 color : COLOR; };
            struct v2f { float4 pos : SV_POSITION; float3 wpos : TEXCOORD0; fixed4 col : TEXCOORD1; float wave : TEXCOORD2; };

            float waveAt(float x, float z, float t)
            {
                float d = _Dir;
                float w = sin(x * 0.85 - d * t * 1.25 + z * 0.35) * 0.5
                        + sin(x * 1.9 - d * t * 1.9 + z * 1.05 + 1.3) * 0.28 * (0.6 + _Choppy)
                        + sin(x * 0.33 + z * 0.8 - d * t * 0.6 + 2.1) * 0.3
                        + sin(x * 4.1 - d * t * 3.3 + z * 2.3) * 0.08 * _Choppy;
                return w * _Amp;
            }

            v2f vert (appdata v)
            {
                v2f o;
                float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                float w = waveAt(wp.x, wp.z, _Time.y);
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

            fixed4 frag (v2f i) : SV_Target
            {
                float t = _Time.y;
                float shore = _ShoreX + _ShoreSlope * i.wpos.z; // 이 깊이(z)에서 해안선 x
                float toShore = shore - i.wpos.x;               // 바다 쪽이 +

                if (i.col.g > 0.5)
                {
                    // 앞 단면: 수면에서 멀수록 짙고 불투명. 수면 바로 아래 밝은 띠.
                    float depth = max(0.0, (_Level + i.wave) - i.wpos.y);
                    fixed3 c = lerp(_Shallow.rgb, _Deep.rgb, saturate(depth / 7.0));
                    c += smoothstep(0.35, 0.0, depth) * 0.18;
                    // 물속에 비치는 빛줄기
                    float rays = pow(saturate(sin(i.wpos.x * 0.7 + t * 0.4 + sin(i.wpos.x * 0.21) * 2.0) * 0.5 + 0.5), 6.0);
                    c += rays * 0.06 * saturate(1.0 - depth / 5.0);
                    float a = lerp(0.42, 0.88, saturate(depth / 5.0));
                    // 해안선 근처 얕은 물은 더 맑게
                    a *= lerp(0.55, 1.0, saturate(toShore / 3.0));
                    return fixed4(c * _Light, a);
                }

                // 수면: 멀수록 하늘 반사, 가까울수록 물빛. 물결 기울기로 반짝임.
                float eps = 0.05;
                float hx = (sin((i.wpos.x + eps) * 0.85 - _Dir * t * 1.25 + i.wpos.z * 0.35) - sin(i.wpos.x * 0.85 - _Dir * t * 1.25 + i.wpos.z * 0.35));
                float3 n = normalize(float3(-hx * _Amp * 6.0, 1.0, -cos(i.wpos.z * 1.7 + i.wpos.x * 0.6 - t) * _Amp * 0.8));
                float3 v = normalize(_WorldSpaceCameraPos - i.wpos);
                float fres = pow(1.0 - saturate(dot(n, v)), 3.0);
                fixed3 c = lerp(_Shallow.rgb, _SkyRefl.rgb, saturate(0.25 + fres * 0.9));
                c = lerp(c, _SkyRefl.rgb, saturate(i.wpos.z / 100.0) * 0.6);
                float3 hdir = normalize(normalize(_SunDir.xyz) + v);
                c += pow(saturate(dot(n, hdir)), 90.0) * 0.8 * _SunDir.w;

                // 해안선 거품 (밀려왔다 빠지는 느낌)
                float surge = sin(t * 0.9 + i.wpos.z * 0.3) * 0.35;
                float foam = smoothstep(1.1, 0.0, toShore + surge) * (0.55 + 0.45 * hash(floor(i.wpos.xz * 6.0)));
                foam += smoothstep(0.75, 1.0, i.wave / max(_Amp, 0.01)) * _Choppy * 0.5; // 센 바람 흰 물결
                c = lerp(c, fixed3(0.95, 0.97, 1.0), saturate(foam));

                // 빗방울 동심원
                float2 cell = floor(i.wpos.xz * 1.5);
                float2 f = frac(i.wpos.xz * 1.5) - 0.5;
                float ph = frac(t * 1.3 + hash(cell) * 7.0);
                float ring = smoothstep(0.06, 0.0, abs(length(f) - ph * 0.45)) * (1.0 - ph);
                c += ring * _Rain * 0.25 * step(0.4, hash(cell + 9.0));

                float a = lerp(0.82, 0.96, fres);
                return fixed4(c * _Light, a);
            }
            ENDCG
        }
    }
}

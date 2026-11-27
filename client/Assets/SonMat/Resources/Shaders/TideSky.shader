// 물때 화면 하늘: 수평선 기준 세로 그라데이션 + 바람에 흘러가는 구름 + 해 + 번개 번쩍임 + 밤 별.
// 색은 시간·날씨에 맞춰 스크립트(TideScene)가 정한다.
Shader "SonMat/TideSky"
{
    Properties
    {
        _Top ("Top", Color) = (0.25,0.55,0.9,1)
        _Horizon ("Horizon", Color) = (0.75,0.88,0.97,1)
        _HorizonY ("Horizon world y", Float) = 0
        _CloudCover ("Cloud cover", Range(0,1)) = 0.3
        _CloudColor ("Cloud color", Color) = (1,1,1,1)
        _CloudShade ("Cloud shade", Color) = (0.7,0.75,0.82,1)
        _WindX ("Cloud drift", Float) = 0.02
        _SunPos ("Sun (world xy)", Vector) = (30,40,0,0)
        _SunAmt ("Sun amount", Range(0,1)) = 1
        _Stars ("Stars", Range(0,1)) = 0
        _MoonPos ("Moon (world xy)", Vector) = (-30,40,0,0)
        _MoonPhase ("Moon phase (0 new, 0.5 full, 1 new)", Range(0,1)) = 0.5
        _MoonAmt ("Moon amount", Range(0,1)) = 0
        _Flash ("Lightning flash", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Opaque" }
        Cull Off ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _Top, _Horizon, _CloudColor, _CloudShade;
            float _HorizonY, _CloudCover, _WindX, _SunAmt, _Stars, _Flash, _MoonPhase, _MoonAmt;
            float4 _SunPos, _MoonPos;

            struct v2f { float4 pos : SV_POSITION; float3 wpos : TEXCOORD0; };

            v2f vert (appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.wpos = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }

            float hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
            float vnoise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(hash(i), hash(i + float2(1, 0)), f.x), lerp(hash(i + float2(0, 1)), hash(i + float2(1, 1)), f.x), f.y);
            }
            float fbm(float2 p)
            {
                float s = 0, a = 0.5;
                for (int k = 0; k < 5; k++) { s += a * vnoise(p); p = p * 2.03 + 17.1; a *= 0.5; }
                return s;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float h = (i.wpos.y - _HorizonY) / 70.0;
                float g = saturate(h);
                fixed3 col = lerp(_Horizon.rgb, _Top.rgb, pow(g, 0.6));

                // 별 (밤)
                float2 sp = floor(i.wpos.xy * 1.3);
                float star = step(0.996, hash(sp)) * (0.6 + 0.4 * sin(_Time.y * 2.0 + hash(sp + 3.0) * 30.0));
                col += star * _Stars * smoothstep(0.02, 0.2, g);

                // 해 (구름이 적을 때)
                float sd = length(i.wpos.xy - _SunPos.xy);
                col += (exp(-sd * 0.12) * 0.35 + smoothstep(3.0, 2.3, sd) * 0.9) * _SunAmt * fixed3(1.0, 0.92, 0.75);

                // 달: 음력 날짜에 맞춘 모양 (오른쪽부터 차오른다 — 북반구)
                float2 md = (i.wpos.xy - _MoonPos.xy) / 2.6;
                float mr = length(md);
                float disc = smoothstep(1.0, 0.93, mr);
                float ang = _MoonPhase * 6.2831853;            // 0 삭, π 망
                float zc = sqrt(saturate(1.0 - mr * mr));
                float3 sphere = float3(md.x, md.y, zc);
                float lit = smoothstep(-0.04, 0.04, dot(sphere, float3(sin(ang), 0, -cos(ang))));
                float glow = exp(-mr * 0.9) * 0.18 * (1.0 - abs(_MoonPhase - 0.5) * 1.6);
                col += (disc * (lit * 0.95 + 0.04) * fixed3(1.0, 0.97, 0.88) + glow * fixed3(0.7, 0.75, 0.85)) * _MoonAmt;

                // 구름: 수평선 쪽으로 납작하게 눌린 좌표로 원근 느낌
                float2 cp = float2(i.wpos.x / (11.0 + 14.0 * (1.0 - g)), i.wpos.y / 6.5);
                cp.x += _Time.y * _WindX;
                float n = fbm(cp * 1.4);
                float thr = lerp(0.78, 0.28, _CloudCover);
                float dens = smoothstep(thr, thr + 0.22, n) * smoothstep(-0.02, 0.06, h);
                float shade = smoothstep(thr, thr + 0.5, fbm(cp * 1.4 + float2(0.05, 0.12)));
                fixed3 cc = lerp(_CloudColor.rgb, _CloudShade.rgb, shade);
                col = lerp(col, cc, dens);
                // 흐린 날은 하늘 전체가 구름층
                col = lerp(col, _CloudShade.rgb, smoothstep(0.75, 1.0, _CloudCover) * 0.6);

                col += _Flash * fixed3(0.75, 0.8, 0.95);
                return fixed4(col, 1);
            }
            ENDCG
        }
    }
}

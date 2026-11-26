// 수조 장식(산호·해초·바위 등) 컷아웃용.
//  - 1패스: 불투명한 부분(알파 ≥ 0.5)은 깊이를 기록 → 물고기가 장식 뒤로 지나가면 가려진다
//  - 2패스: 부드러운 가장자리만 알파 블렌드
//  - 위쪽일수록 흔들림(해초·말미잘), 위쪽 커스틱 빛, 바닥 근처 어둡게(모래에 묻힌 느낌), 깊이 안개
// 라이팅 패스 태그가 없어 Built-in 에서 두 패스 모두 렌더링된다.
Shader "SonMat/DecorUnlit"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Tint ("Tint", Color) = (1,1,1,1)
        _WaterColor ("Water Color", Color) = (0.02,0.12,0.22,1)
        _Fog ("Water Fog", Range(0,1)) = 0
        _Height ("Object Height", Float) = 1
        _Sway ("Sway", Range(0,1)) = 0
        _SwayPhase ("Sway Phase", Float) = 0
        _CausticColor ("Caustic Color", Color) = (0.85,1,1,1)
        _CausticStrength ("Caustic Strength", Range(0,2)) = 0.35
        _Highlight ("Selection Highlight", Range(0,1)) = 0
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    sampler2D _MainTex;
    float4 _MainTex_ST;
    fixed4 _Tint, _WaterColor, _CausticColor;
    float _Fog, _Height, _Sway, _SwayPhase, _CausticStrength, _Highlight;

    struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; };
    struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float3 wpos : TEXCOORD1; };

    v2f vert (appdata v)
    {
        v2f o;
        float h01 = saturate(v.vertex.y / max(_Height, 0.001));
        float w = pow(h01, 1.6) * _Sway;
        float t = _Time.y;
        // 느린 큰 흔들림 + 빠른 잔물결
        v.vertex.x += (sin(t * 0.9 + _SwayPhase + h01 * 2.2) * 0.07 + sin(t * 2.3 + _SwayPhase * 1.7 + h01 * 5.0) * 0.015) * _Height * w;
        v.vertex.z += sin(t * 0.7 + _SwayPhase * 0.6) * 0.04 * _Height * w;
        o.pos = UnityObjectToClipPos(v.vertex);
        o.uv = TRANSFORM_TEX(v.uv, _MainTex);
        o.wpos = mul(unity_ObjectToWorld, v.vertex).xyz;
        return o;
    }

    float caustic(float2 p, float t)
    {
        float f = sin(p.x * 1.7 + t) + sin(p.y * 2.1 - t * 0.8) + sin((p.x + p.y) * 1.3 + t * 1.3) + sin((p.x - p.y) * 2.7 - t * 1.1);
        return pow(saturate(1.0 - abs(f) * 0.45), 5.0);
    }

    fixed4 shade (v2f i)
    {
        fixed4 c = tex2D(_MainTex, i.uv) * _Tint;
        // 바닥 쪽은 모래에 묻혀 어둡게, 위쪽은 수면 빛을 받아 살짝 밝게
        c.rgb *= lerp(0.62, 1.06, smoothstep(0.0, 0.55, i.uv.y));
        float2 p = float2(i.wpos.x, i.wpos.y * 0.6 + i.wpos.z * 0.5) * 0.9;
        float cs = caustic(p, _Time.y) * 0.6 + caustic(p * 1.6 + 3.1, _Time.y * 1.2) * 0.4;
        c.rgb += _CausticColor.rgb * cs * _CausticStrength * smoothstep(0.25, 1.0, i.uv.y);
        c.rgb = lerp(c.rgb, _WaterColor.rgb, _Fog);
        c.rgb += _Highlight * (0.18 + 0.08 * sin(_Time.y * 6.0));
        return c;
    }
    ENDCG

    SubShader
    {
        Tags { "Queue"="AlphaTest+10" "RenderType"="TransparentCutout" "IgnoreProjector"="True" }
        Cull Off

        Pass
        {
            ZWrite On
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            fixed4 frag (v2f i) : SV_Target
            {
                fixed4 c = shade(i);
                clip(c.a - 0.5);
                return fixed4(c.rgb, 1);
            }
            ENDCG
        }

        Pass
        {
            ZWrite Off
            ZTest Less
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            fixed4 frag (v2f i) : SV_Target
            {
                fixed4 c = shade(i);
                clip(c.a - 0.02);
                return c;
            }
            ENDCG
        }
    }
}

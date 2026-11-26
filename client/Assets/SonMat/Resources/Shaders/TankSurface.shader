// 바닥 자갈: 사진 텍스처 + 노멀맵(알갱이 음영) + 약한 커스틱 + 깊이 안개.
// 면 방향에 따라 윗면(월드 xz)과 앞 단면(월드 xy) 투영을 섞는다 → 둥글게 말린 앞 모서리도 늘어나지 않는다.
Shader "SonMat/TankSurface"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Texture (world tiled)", 2D) = "white" {}
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Strength", Range(0,2)) = 1
        _TexWorldSize ("Texture Tile Size (world units)", Float) = 6
        _MacroStrength ("Large-scale Variation", Range(0,1)) = 0.2
        _FrontTopY ("Front: lip y", Float) = 0
        _FrontBottomY ("Front: dark y", Float) = -3
        _FrontDark ("Front: darkest", Range(0,1)) = 0.7
        _WaterColor ("Water Color", Color) = (0.02,0.12,0.22,1)
        _Ambient ("Ambient", Color) = (0.86,0.92,0.97,1)
        _CausticColor ("Caustic Color", Color) = (0.85,1,1,1)
        _CausticStrength ("Caustic Strength", Range(0,2)) = 0.15
        _CausticScale ("Caustic Scale", Float) = 1.2
        _FogDepth ("Fog Depth (z)", Float) = 14
        _FogMax ("Fog Max", Range(0,1)) = 0.6
        _FogPower ("Fog Curve", Float) = 1
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" }
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _Color, _WaterColor, _CausticColor, _Ambient;
            float _CausticStrength, _CausticScale, _FogDepth, _TexWorldSize, _FogMax, _FogPower;
            float _BumpScale, _MacroStrength, _FrontTopY, _FrontBottomY, _FrontDark;
            sampler2D _MainTex, _BumpMap;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 wpos : TEXCOORD0;
                float3 wn : TEXCOORD1;
            };

            v2f vert (appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.wpos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.wn = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            float caustic(float2 p, float t)
            {
                float f = sin(p.x * 1.7 + t)
                        + sin(p.y * 2.1 - t * 0.8)
                        + sin((p.x + p.y) * 1.3 + t * 1.3)
                        + sin((p.x - p.y) * 2.7 - t * 1.1);
                return pow(saturate(1.0 - abs(f) * 0.45), 6.0);
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float3 gn = normalize(i.wn);
                // 위를 보는 면 → 1, 앞(카메라)을 보는 면 → 0
                float wTop = saturate((abs(gn.y) - 0.35) / 0.4);

                float2 uvTop = i.wpos.xz / _TexWorldSize;
                float2 uvFront = i.wpos.xy / _TexWorldSize;

                fixed3 albedo = lerp(tex2D(_MainTex, uvFront).rgb, tex2D(_MainTex, uvTop).rgb, wTop) * _Color.rgb;
                float2 muv = float2(uvTop.x * 0.071 + uvTop.y * 0.043, uvTop.y * 0.067 - uvTop.x * 0.039);
                float macro = dot(tex2D(_MainTex, muv).rgb, float3(0.33, 0.33, 0.34));
                albedo *= 1.0 + (macro - 0.55) * 2.0 * _MacroStrength;

                float3 tnT = UnpackNormal(tex2D(_BumpMap, uvTop));
                float3 tnF = UnpackNormal(tex2D(_BumpMap, uvFront));
                float3 nTop = normalize(float3(tnT.x * _BumpScale, 0, tnT.y * _BumpScale) + gn * tnT.z);
                float3 nFront = normalize(float3(tnF.x * _BumpScale, tnF.y * _BumpScale, 0) + gn * tnF.z);
                float3 n = normalize(lerp(nFront, nTop, wTop));

                // 위·앞쪽에서 비추는 빛 (앞 단면도 밝게 보이도록)
                float3 lightDir = normalize(float3(0.25, 0.85, -0.6));
                float ndl = saturate(dot(n, lightDir));
                fixed3 col = albedo * (_Ambient.rgb * 0.42 + ndl * 0.72);

                // 앞 단면: 모서리 아래로 갈수록 조금씩 어둡게
                float h = saturate((i.wpos.y - _FrontBottomY) / max(_FrontTopY - _FrontBottomY, 0.01));
                col *= lerp(_FrontDark, 1.0, max(h, wTop));

                float t = _Time.y;
                float2 p = i.wpos.xz * _CausticScale;
                float c = caustic(p, t) * 0.6 + caustic(p * 1.6 + 3.1, t * 1.2) * 0.4;
                col += _CausticColor.rgb * c * _CausticStrength * ndl * wTop;

                float fog = pow(saturate(i.wpos.z / _FogDepth), _FogPower) * _FogMax;
                col = lerp(col, _WaterColor.rgb, fog);
                return fixed4(col, 1);
            }
            ENDCG
        }
    }
}

// 바닥 모래·바위: 위에서 비추는 간단한 확산광 + 움직이는 커스틱 + 깊이 안개.
Shader "SonMat/TankSurface"
{
    Properties
    {
        _Color ("Color", Color) = (0.55,0.50,0.38,1)
        _WaterColor ("Water Color", Color) = (0.02,0.12,0.22,1)
        _CausticColor ("Caustic Color", Color) = (0.85,1,1,1)
        _CausticStrength ("Caustic Strength", Range(0,2)) = 0.8
        _CausticScale ("Caustic Scale", Float) = 0.9
        _FogDepth ("Fog Depth (z)", Float) = 14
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

            fixed4 _Color, _WaterColor, _CausticColor;
            float _CausticStrength, _CausticScale, _FogDepth;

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

            // 겹친 사인파의 0 근처를 밝게 → 물결 빛 무늬
            float caustic(float2 p, float t)
            {
                float f = sin(p.x * 1.7 + t)
                        + sin(p.y * 2.1 - t * 0.8)
                        + sin((p.x + p.y) * 1.3 + t * 1.3)
                        + sin((p.x - p.y) * 2.7 - t * 1.1);
                return pow(saturate(1.0 - abs(f) * 0.45), 5.0);
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float3 n = normalize(i.wn);
                float3 lightDir = normalize(float3(0.25, 1.0, -0.35));
                float ndl = saturate(abs(dot(n, lightDir)));

                float t = _Time.y;
                float2 p = i.wpos.xz * _CausticScale;
                float c = caustic(p, t) * 0.6 + caustic(p * 1.6 + 3.1, t * 1.2) * 0.4;

                fixed3 col = _Color.rgb * (0.35 + 0.65 * ndl);
                col += _CausticColor.rgb * c * _CausticStrength * ndl * 0.6;
                float fog = saturate(i.wpos.z / _FogDepth) * 0.6;
                col = lerp(col, _WaterColor.rgb, fog);
                return fixed4(col, 1);
            }
            ENDCG
        }
    }
}

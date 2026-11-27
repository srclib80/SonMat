// 물때 화면 해변 바닥 (자갈 사진 + 노멀맵). 물이 빠진 자리는 젖어서 어둡고 반짝인다.
// 윗면(월드 xz)·앞 단면(월드 xy) 투영을 면 방향으로 섞는다.
Shader "SonMat/TideBed"
{
    Properties
    {
        _Color ("Color", Color) = (1,0.96,0.88,1)
        _MainTex ("Texture", 2D) = "white" {}
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _TexWorldSize ("Tile size", Float) = 5
        _Light ("Light", Range(0,1.5)) = 1
        _WetY ("Wet below (world y)", Float) = 0
        _WaterY ("Water level (world y)", Float) = -1
        _Underwater ("Underwater tint", Color) = (0.35,0.6,0.65,1)
        _SunDir ("Sun dir", Vector) = (0.3,0.8,-0.5,0)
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

            fixed4 _Color, _Underwater;
            float _TexWorldSize, _Light, _WetY, _WaterY;
            float4 _SunDir;
            sampler2D _MainTex, _BumpMap;

            struct v2f { float4 pos : SV_POSITION; float3 wpos : TEXCOORD0; float3 wn : TEXCOORD1; };

            v2f vert (appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.wpos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.wn = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float3 gn = normalize(i.wn);
                float wTop = saturate((abs(gn.y) - 0.35) / 0.4);
                float2 uvTop = i.wpos.xz / _TexWorldSize;
                float2 uvFront = i.wpos.xy / _TexWorldSize;
                fixed3 albedo = lerp(tex2D(_MainTex, uvFront).rgb, tex2D(_MainTex, uvTop).rgb, wTop) * _Color.rgb;

                float3 tnT = UnpackNormal(tex2D(_BumpMap, uvTop));
                float3 tnF = UnpackNormal(tex2D(_BumpMap, uvFront));
                float3 nTop = normalize(float3(tnT.x, 0, tnT.y) * 0.9 + gn * tnT.z);
                float3 nFront = normalize(float3(tnF.x, tnF.y, 0) * 0.9 + gn * tnF.z);
                float3 n = normalize(lerp(nFront, nTop, wTop));

                float3 L = normalize(_SunDir.xyz);
                float ndl = saturate(dot(n, L));
                fixed3 col = albedo * (0.45 + ndl * 0.7);

                // 젖은 자리: 어둡고 살짝 반짝임 (물 빠진 지 얼마 안 된 곳)
                float wet = smoothstep(_WetY + 0.05, _WetY - 0.25, i.wpos.y) * wTop;
                float3 v = normalize(_WorldSpaceCameraPos - i.wpos);
                float spec = pow(saturate(dot(n, normalize(L + v))), 40.0) * 0.5;
                col = lerp(col, col * 0.55 + spec, wet);

                // 물속 부분은 물빛 (앞 단면 물이 한 번 더 덮는다)
                float under = smoothstep(_WaterY + 0.02, _WaterY - 0.6, i.wpos.y) * wTop; // 단면(흙)은 물빛을 넣지 않는다
                col = lerp(col, col * _Underwater.rgb, under);

                // 앞 단면 아래쪽은 어둡게
                col *= lerp(lerp(0.55, 1.0, saturate((i.wpos.y + 8.0) / 6.0)), 1.0, wTop);
                return fixed4(col * _Light, 1);
            }
            ENDCG
        }
    }
}

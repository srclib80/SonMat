// 물고기 컷아웃용: 양면, 알파 블렌드, 굽힘에 따른 음영, 깊이에 따른 물 색 섞임.
// 라이팅 패스 태그가 없어 Built-in / URP 모두에서 렌더링된다.
Shader "SonMat/FishUnlit"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Tint ("Tint", Color) = (1,1,1,1)
        _WaterColor ("Water Color", Color) = (0.06,0.30,0.45,1)
        _Fog ("Water Fog", Range(0,1)) = 0
        _ShadeMin ("Edge-on Shade", Range(0,1)) = 0.55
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

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Tint;
            fixed4 _WaterColor;
            float _Fog;
            float _ShadeMin;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float shade : TEXCOORD1;
            };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                float3 n = normalize(UnityObjectToWorldNormal(v.normal));
                float3 viewDir = normalize(WorldSpaceViewDir(v.vertex));
                // 몸이 휘어 시선과 비스듬해질수록 어둡게 → 꼬리 굽힘이 입체적으로 보임
                o.shade = lerp(_ShadeMin, 1.0, abs(dot(n, viewDir)));
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                fixed4 c = tex2D(_MainTex, i.uv) * _Tint;
                c.rgb *= i.shade;
                c.rgb = lerp(c.rgb, _WaterColor.rgb, _Fog);
                return c;
            }
            ENDCG
        }
    }
}

// 물고기 사료 알갱이: 둥근 갈색 알 + 위쪽 하이라이트. 색·알파는 파티클 정점색으로.
Shader "SonMat/Pellet"
{
    Properties { }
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

            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float2 p = i.uv * 2.0 - 1.0;
                float d = length(p);
                float a = smoothstep(1.0, 0.8, d);
                // 공 모양 음영: 위·왼쪽이 밝고 아래가 어둡다
                float z = sqrt(saturate(1.0 - d * d));
                float lit = saturate(dot(normalize(float3(p.x, p.y, z)), normalize(float3(-0.4, 0.6, 0.7))));
                fixed3 c = i.color.rgb * (0.45 + 0.75 * lit);
                c += pow(lit, 18.0) * 0.35;
                return fixed4(c, a * i.color.a);
            }
            ENDCG
        }
    }
}

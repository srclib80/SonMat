// 기포 파티클: 테두리가 밝은 반투명 원 + 하이라이트 점.
Shader "SonMat/Bubble"
{
    Properties { }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off
        ZWrite Off
        Blend SrcAlpha One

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
                float disk = smoothstep(1.0, 0.92, d);
                float rim = smoothstep(0.55, 0.95, d) * disk;
                float hl = smoothstep(0.28, 0.0, length(p - float2(-0.35, 0.35)));
                float a = (rim * 0.75 + disk * 0.08 + hl * 0.9) * i.color.a;
                return fixed4(i.color.rgb * float3(0.85, 0.97, 1.0), a);
            }
            ENDCG
        }
    }
}

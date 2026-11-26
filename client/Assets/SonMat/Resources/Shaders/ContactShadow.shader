// 장식 아래 모래 위 부드러운 그림자 (텍스처 없이 UV로 타원 감쇠).
Shader "SonMat/ContactShadow"
{
    Properties
    {
        _Color ("Color", Color) = (0,0.02,0.05,0.45)
    }
    SubShader
    {
        Tags { "Queue"="Geometry+20" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _Color;
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert (appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord.xy * 2.0 - 1.0;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float d = length(i.uv);
                float a = pow(saturate(1.0 - d), 1.8);
                return fixed4(_Color.rgb, _Color.a * a);
            }
            ENDCG
        }
    }
}

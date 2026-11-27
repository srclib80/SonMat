// 비·눈·바람 줄기 입자. 텍스처 없이 uv 로 부드러운 타원을 그린다 (길게 늘이면 빗줄기).
Shader "SonMat/WeatherParticle"
{
    Properties { }
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct appdata { float4 vertex : POSITION; fixed4 color : COLOR; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; fixed4 color : COLOR; float2 uv : TEXCOORD0; };
            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.uv = v.uv * 2.0 - 1.0;
                return o;
            }
            fixed4 frag (v2f i) : SV_Target
            {
                float d = length(i.uv);
                float a = pow(saturate(1.0 - d), 1.5);
                return fixed4(i.color.rgb, i.color.a * a);
            }
            ENDCG
        }
    }
}

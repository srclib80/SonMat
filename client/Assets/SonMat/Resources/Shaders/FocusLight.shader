// 물고기 따라가기: 화면 위에서 고른 물고기로 내려오는 햇살 한 줄기 + 물고기 둘레 은은한 빛 + 나머지는 살짝 어둡게.
// 카메라 바로 앞에 놓인 사각형에 그린다 (uv = 화면 좌표 0~1).
Shader "SonMat/FocusLight"
{
    Properties
    {
        _BeamColor ("Beam Color", Color) = (1,0.96,0.82,1)
        _Center ("Fish (viewport xy)", Vector) = (0.5,0.5,0,0)
        _Radius ("Fish radius (screen heights)", Float) = 0.12
        _Aspect ("Aspect", Float) = 1.78
        _BeamTopX ("Beam top x (viewport)", Float) = 0.6
        _Strength ("Strength", Range(0,1)) = 1
        _Dim ("Dim outside", Range(0,1)) = 0.42
    }
    SubShader
    {
        Tags { "Queue"="Overlay" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off
        ZWrite Off
        ZTest Always
        // rgb = 더할 빛, a = 아래 화면을 어둡게 하는 정도
        Blend One OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _BeamColor;
            float4 _Center;
            float _Radius, _Aspect, _BeamTopX, _Strength, _Dim;

            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert (appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord.xy;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float2 p = float2(i.uv.x * _Aspect, i.uv.y);
                float2 c = float2(_Center.x * _Aspect, _Center.y);
                float r = max(_Radius, 0.02);
                float d = length(p - c);

                // 햇살: 화면 위(조금 옆)에서 물고기까지 내려오는 띠. 위쪽이 더 넓고 밝다.
                float2 top = float2(_BeamTopX * _Aspect, 1.15);
                float2 ab = c - top;
                float h = saturate(dot(p - top, ab) / max(dot(ab, ab), 1e-4));
                float dl = length(p - (top + ab * h));
                float width = r * lerp(1.9, 1.05, h);
                float beam = 1.0 - smoothstep(width * 0.25, width, dl);
                float2 across = normalize(float2(ab.y, -ab.x));
                float u = dot(p - top, across) / r;
                float t = _Time.y;
                float streak = 0.72 + 0.28 * sin(u * 5.3 + t * 0.9) * sin(u * 2.1 - t * 0.6 + h * 3.0);
                float beamLight = beam * streak * lerp(0.42, 0.2, h);

                // 물고기 둘레 은은한 빛 (물고기 자체를 하얗게 덮지 않게 약하게)
                float halo = exp(-(d * d) / (r * r) * 1.6) * 0.13;

                // 물고기 근처와 햇살 안은 밝게 두고 나머지만 어둡게
                float spot = 1.0 - smoothstep(r * 0.9, r * 2.4, d);
                float dim = _Dim * (1.0 - max(spot, beam * 0.85));

                float3 light = _BeamColor.rgb * (beamLight + halo);
                return fixed4(light * _Strength, dim * _Strength);
            }
            ENDCG
        }
    }
}

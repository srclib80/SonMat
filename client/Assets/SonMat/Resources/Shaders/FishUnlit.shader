// 물고기 컷아웃용: 양면, 알파 블렌드, 굽힘에 따른 음영, 깊이에 따른 물 색 섞임.
// 입 움직임: 사진에서 찾은 입끝(_Mouth, uv) 뒤쪽 경첩을 축으로 아래턱 부분을 돌려 그리고, 벌어진 틈은 입속 색으로 칠한다.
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
        _Mouth ("Mouth tip (uv)", Vector) = (1,0.5,0,0)
        _MouthOpen ("Mouth open", Range(0,1)) = 0
        _Aspect ("Body length / height", Float) = 2.5
        _JawLen ("Jaw length (fraction of body length)", Float) = 0.07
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
            float4 _Mouth;
            float _MouthOpen, _Aspect, _JawLen;

            // 아래턱을 경첩 기준으로 내린 모습이 되도록 uv 를 바꾼다. mouth = 입속(틈) 세기
            float2 JawWarp(float2 uv, out float mouth, out float depth01)
            {
                mouth = 0; depth01 = 0;
                if (_MouthOpen < 0.002) return uv;
                float A = _Aspect;                       // uv.x 를 몸 높이 단위로 바꾸는 배율 (회전이 찌그러지지 않게)
                float2 p = float2(uv.x * A, uv.y);
                float2 T = float2(_Mouth.x * A, _Mouth.y);
                float jaw = _JawLen * A;
                float2 H = T - float2(jaw, 0);           // 경첩 (입꼬리)
                float2 d = p - H;
                if (d.y > 0) return uv;                  // 위턱은 그대로
                float r = length(d);
                // 경첩 앞쪽 가까운 부분만 돈다 (뒤쪽 몸통은 그대로)
                float w = smoothstep(jaw * 1.9, jaw * 1.2, r) * smoothstep(-jaw * 0.5, jaw * 0.15, d.x);
                float a = _MouthOpen * 0.5 * w;          // 최대 약 29도
                float s = sin(a), c = cos(a);
                float2 src = float2(c * d.x - s * d.y, s * d.x + c * d.y); // 돌아가기 전 자리
                if (src.y <= 0) return float2((H.x + src.x) / A, H.y + src.y);
                // 위턱과 내려간 아래턱 사이 틈 = 입속 (가장자리는 부드럽게)
                mouth = smoothstep(jaw * 1.05, jaw * 0.85, r) * smoothstep(-jaw * 0.05, jaw * 0.1, d.x)
                      * smoothstep(0.0, jaw * 0.06, src.y) * saturate(_MouthOpen * 4.0);
                depth01 = saturate(1.0 - d.x / jaw); // 0 = 입술 쪽, 1 = 목구멍 쪽
                return uv;
            }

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
                float mouth, mdepth;
                float2 uv = JawWarp(i.uv, mouth, mdepth);
                fixed4 c = tex2D(_MainTex, uv) * _Tint;
                fixed3 inside = lerp(fixed3(0.55, 0.3, 0.3), fixed3(0.1, 0.03, 0.04), mdepth); // 입술 쪽 분홍 → 안쪽 어둡게
                c = lerp(c, fixed4(inside, 1) * _Tint, mouth);
                c.rgb *= i.shade;
                c.rgb = lerp(c.rgb, _WaterColor.rgb, _Fog);
                return c;
            }
            ENDCG
        }
    }
}

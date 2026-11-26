// 수조 뒷벽: 수직 그라데이션 + 위에서 내려오는 빛줄기 + 바닥 쪽 물안개 + 좌우 비네트.
Shader "SonMat/TankBackground"
{
    Properties
    {
        _Top ("Top", Color) = (0.16,0.52,0.70,1)
        _Bottom ("Bottom", Color) = (0.02,0.12,0.22,1)
        _RayColor ("Ray Color", Color) = (0.75,0.95,1,1)
        _RayIntensity ("Ray Intensity", Range(0,1)) = 0.28
        _RaySlant ("Ray Slant", Range(-1,1)) = 0.25
        _Haze ("Floor Haze Color", Color) = (0.10,0.30,0.42,1)
        _HazeY ("Floor Line (uv.y)", Range(0,1)) = 0.19
        _HazeStrength ("Floor Haze Strength", Range(0,1)) = 0.55
        _Vignette ("Side Vignette", Range(0,1)) = 0.22
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Opaque" }
        Cull Off
        ZWrite On

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _Top, _Bottom, _RayColor, _Haze;
            float _RayIntensity, _RaySlant, _HazeY, _HazeStrength, _Vignette;

            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert (appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord.xy;
                return o;
            }

            float band(float x, float freq, float speed, float offset, float sharp)
            {
                return pow(saturate(sin(x * freq + _Time.y * speed + offset) * 0.5 + 0.5), sharp);
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float y = i.uv.y;
                fixed3 col = lerp(_Bottom.rgb, _Top.rgb, pow(saturate(y), 1.3));

                float x = i.uv.x + (1.0 - y) * _RaySlant;
                float rays = band(x, 21.0, 0.35, 0.0, 10.0) * 0.6
                           + band(x, 34.0, -0.25, 1.7, 14.0) * 0.5
                           + band(x, 9.0, 0.15, 4.1, 6.0) * 0.4;
                rays *= smoothstep(0.15, 1.0, y);            // 위쪽일수록 강하게
                rays *= 0.75 + 0.25 * sin(_Time.y * 0.8 + x * 3.0); // 일렁임
                col += _RayColor.rgb * rays * _RayIntensity;
                // 모래와 만나는 선 위쪽으로 옅은 물안개 (먼 바닥이 물에 묻혀 보이게)
                float haze = 1.0 - smoothstep(_HazeY, _HazeY + 0.22, y);
                col = lerp(col, _Haze.rgb, haze * _HazeStrength);
                // 좌우 가장자리 어둡게 (보이는 영역은 가운데 약 45%)
                float vx = saturate(abs(i.uv.x - 0.5) / 0.24);
                col *= 1.0 - _Vignette * pow(vx, 2.2);
                return fixed4(col, 1);
            }
            ENDCG
        }
    }
}

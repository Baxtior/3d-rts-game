// Земля карты: текстура в мировых координатах без видимых повторов.
// Одна и та же текстура берётся в трёх масштабах и под разными углами, слои смешиваются
// по плавному шуму; поверх — крупные пятна светлее и темнее. Встроенный конвейер (Standard).
Shader "LineOfFire/Ground"
{
    Properties
    {
        _MainTex ("Albedo", 2D) = "white" {}
        _BumpMap ("Normal (OpenGL)", 2D) = "bump" {}
        _ARM ("AO / Roughness / Metallic", 2D) = "white" {}
        _Tint ("Tint", Color) = (1,1,1,1)
        _Tile ("Tile size, m", Float) = 6
        _Tile2 ("Second tile size, m", Float) = 17
        _NormalStrength ("Normal strength", Range(0, 2)) = 1
        _Macro ("Macro variation", Range(0, 0.5)) = 0.18
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        LOD 300

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows
        #pragma target 3.0

        sampler2D _MainTex, _BumpMap, _ARM;
        fixed4 _Tint;
        float _Tile, _Tile2, _NormalStrength, _Macro;

        struct Input { float3 worldPos; };

        float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

        float Noise(float2 p)
        {
            float2 i = floor(p), f = frac(p);
            float2 u = f * f * (3.0 - 2.0 * f);
            return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), u.x),
                        lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), u.x), u.y);
        }

        float2 Rot(float2 p, float a) { float c = cos(a), s = sin(a); return float2(p.x * c - p.y * s, p.x * s + p.y * c); }

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            float2 p = IN.worldPos.xz;
            // Три слоя одной текстуры в разных масштабах и под разными углами: полосы и швы
            // одного слоя гасятся двумя другими.
            float2 uv1 = Rot(p, 0.31) / _Tile;
            float2 uv2 = Rot(p, 1.27) / _Tile2 + 0.37;
            float2 uv3 = Rot(p, -0.83) / (_Tile * 1.9) + 0.71;

            // Веса возводятся в степень: обычно виден один слой целиком (камешки чёткие),
            // а переходы между слоями плавные.
            float w1 = pow(0.2 + Noise(p / 19.0), 4.0);
            float w2 = pow(0.2 + Noise(p / 27.0 + 13.1), 4.0);
            float w3 = pow(0.2 + Noise(p / 23.0 + 47.7), 4.0);
            float sum = w1 + w2 + w3;
            w1 /= sum; w2 /= sum; w3 /= sum;

            fixed3 c = tex2D(_MainTex, uv1).rgb * w1 + tex2D(_MainTex, uv2).rgb * w2 + tex2D(_MainTex, uv3).rgb * w3;
            float macro = Noise(p / 61.0) * 0.6 + Noise(p / 157.0) * 0.4;
            c *= 1.0 + (macro - 0.5) * 2.0 * _Macro;
            o.Albedo = c * _Tint.rgb;

            float3 nn = UnpackNormal(tex2D(_BumpMap, uv1)) * w1 + UnpackNormal(tex2D(_BumpMap, uv2)) * w2
                      + UnpackNormal(tex2D(_BumpMap, uv3)) * w3;
            nn.xy *= _NormalStrength;
            o.Normal = normalize(nn);

            fixed3 arm = tex2D(_ARM, uv1).rgb * w1 + tex2D(_ARM, uv2).rgb * w2 + tex2D(_ARM, uv3).rgb * w3;
            o.Occlusion = arm.r;
            o.Smoothness = saturate(1.0 - arm.g) * 0.6;
            o.Metallic = 0;
        }
        ENDCG
    }
    FallBack "Diffuse"
}

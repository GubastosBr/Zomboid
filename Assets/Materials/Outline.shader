// Outline por "casco invertido": desenha uma cópia do modelo um pouco maior,
// só as faces de trás, numa cor sólida. Respeita a profundidade (ZTest LEqual),
// então NÃO aparece através de paredes.
Shader "Custom/Outline"
{
    Properties
    {
        _OutlineColor ("Cor do Outline", Color) = (1, 0.85, 0.1, 1)
        _OutlineWidth ("Espessura", Range(0, 0.1)) = 0.02
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry+10" }

        Pass
        {
            Name "Outline"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Front
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _OutlineColor;
                float _OutlineWidth;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings   { float4 positionCS : SV_POSITION; };

            Varyings vert (Attributes v)
            {
                Varyings o;
                float3 posWS = TransformObjectToWorld(v.positionOS.xyz);
                float3 nWS = normalize(TransformObjectToWorldNormal(v.normalOS));
                // Espessura cresce com a distância para manter a linha visível de longe
                float dist = length(GetCameraPositionWS() - posWS);
                posWS += nWS * _OutlineWidth * max(1.0, dist * 0.15);
                o.positionCS = TransformWorldToHClip(posWS);
                return o;
            }

            half4 frag (Varyings i) : SV_Target { return _OutlineColor; }
            ENDHLSL
        }
    }
}

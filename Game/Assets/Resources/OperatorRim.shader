Shader "Skybreak/OperatorRim"
{
    Properties
    {
        _RimColor ("Outline Color", Color) = (1.0, 0.07, 0.1, 0.9)
        _RimPower ("Legacy Rim Power", Range(0.5, 8.0)) = 2.6
        _OutlinePixels ("Outline Width (pixels)", Range(0.5, 5.0)) = 2.5
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+20" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Name "OuterSilhouette"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Stencil { Ref 1 ReadMask 1 WriteMask 0 Comp NotEqual Pass Keep }
            Cull Front
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _RimColor;
                half _RimPower;
                float _OutlinePixels;
            CBUFFER_END
            struct Attributes { float4 positionOS:POSITION; float3 normalOS:NORMAL; };
            struct Varyings { float4 positionCS:SV_POSITION; };
            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 normalWS = normalize(TransformObjectToWorldNormal(IN.normalOS));
                float4 clip = TransformWorldToHClip(positionWS);
                float4 offsetClip = TransformWorldToHClip(positionWS + normalWS * 0.015);
                float2 delta = (offsetClip.xy / max(offsetClip.w, 1e-5) - clip.xy / max(clip.w, 1e-5)) * _ScreenParams.xy;
                float len = length(delta);
                if (len > 1e-5) clip.xy += (delta / len) * (2.0 * _OutlinePixels / _ScreenParams.xy) * clip.w;
                OUT.positionCS = clip;
                return OUT;
            }
            half4 frag(Varyings IN):SV_Target { return half4(_RimColor.rgb, saturate(_RimColor.a + 0.25h)); }
            ENDHLSL
        }
    }
}
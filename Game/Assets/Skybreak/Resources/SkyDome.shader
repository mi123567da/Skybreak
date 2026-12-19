Shader "Skybreak/SkyDome"
{
    Properties
    {
        [HideInInspector] _SunDir ("Sun", Vector) = (-0.62, 0.68, -0.39, 0)
        [HideInInspector] _WindDir ("Wind", Vector) = (0.5, 0, -0.866, 0)
        [HideInInspector] _Cells ("Cloud cells", 2D) = "gray" {}
        [HideInInspector] _WriteDepth ("Write depth", Float) = 0
        [HideInInspector] _Faces ("Cull", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Pass
        {
            ZWrite [_WriteDepth]
            Cull [_Faces]
            ZTest LEqual
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_local _ RELAY_SCENERY
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _SunDir;
                float4 _WindDir;
                float _WriteDepth;
                float _Faces;
            CBUFFER_END

            #if defined(RELAY_SCENERY)
            // The scenery material is opaque. Only the last batch has nonzero motion data.
            struct Vertex
            {
                float3 position : POSITION;
                float3 normal : NORMAL;
                half4 paint : COLOR;
                float4 motion : TEXCOORD0;
            };
            struct Interpolator
            {
                float4 position : SV_POSITION;
                half3 color : TEXCOORD0;
            };

            float3 Spin(float3 p, float3 axis, float s, float c)
            {
                return p*c + cross(axis,p)*s + axis*dot(axis,p)*(1-c);
            }

            Interpolator Vert(Vertex v)
            {
                Interpolator o;
                float3 p = v.position;
                float3 n = v.normal;
                float rate = v.motion.w;
                if (rate != 0)
                {
                    // Positive speeds denote a wind rotor, negative speeds an orbital flight.
                    bool rotor = rate > 0;
                    float3 axis = rotor ? _WindDir.xyz : float3(0,1,0);
                    float3 pivot = rotor ? v.motion.xyz : 0;
                    float s, c;
                    sincos(_Time.y * abs(rate), s, c);
                    p = Spin(p - pivot,axis,s,c) + pivot;
                    n = Spin(n,axis,s,c);
                    if (!rotor) p.y += 0.55*sin(_Time.y*0.38 + v.motion.x);
                }

                float3 ws = TransformObjectToWorld(p);
                o.position = TransformWorldToHClip(ws);
                float dist = distance(ws, _WorldSpaceCameraPos);
                float lit = saturate(dot(n,_SunDir.xyz));
                float up = saturate(0.5+0.5*n.y);
                half3 base = v.paint.rgb * v.paint.rgb;
                half3 color = base * (lerp(half3(0.30,0.32,0.46), half3(0.61,0.76,0.98),up)
                                      + half3(0.83,0.71,0.52)*lit);
                // Vertex alpha identifies cloud, signal lamp, sandstone or painted metal.
                if (v.paint.a < 0.12)
                {
                    float cloudLight = saturate(0.69*n.y+0.38*lit+0.16);
                    if (ws.y < 0)
                        cloudLight = saturate(0.29*n.y+0.30*lit+0.45*smoothstep(-29,-18,ws.y));
                    color = base*lerp(half3(0.41,0.67,0.89), half3(1.0,0.989,0.945),cloudLight);
                }
                else if (v.paint.a < 0.5) color = base*1.85;
                else if (v.paint.a < 0.9)
                {
                    color = base * (half3(0.45,0.45,0.72) + half3(0.78,0.72,0.46)*lit);
                    color += half3(0.011,0.030,0.09)*(1-lit);
                }

                // Distance is Euclidean so the mist stays fixed when the player turns.
                float path = max(0.0, dist-38.0);
                float veil = 1-exp2(-0.000022*path*path);
                float floorMist = 1-smoothstep(-38.0, 5.0, ws.y);
                half3 mist = lerp(half3(0.48,0.755,0.906),half3(0.83,0.935,1.0),floorMist);
                if (v.paint.a < 0.12) veil *= 0.24;
                else veil = lerp(veil,1.0,floorMist*floorMist);
                o.color = lerp(color,mist,veil);
                return o;
            }

            half4 Frag(Interpolator i) : SV_Target { return half4(i.color,1); }

            #else
            TEXTURE2D(_Cells);
            SAMPLER(sampler_Cells);
            struct Interpolator
            {
                float4 position : SV_POSITION;
                float3 ray : TEXCOORD0;
            };

            Interpolator Vert(float3 vertex : POSITION)
            {
                Interpolator o;
                o.position = TransformObjectToHClip(vertex);
                o.position.z = UNITY_RAW_FAR_CLIP_VALUE * o.position.w;
                o.ray = vertex;
                return o;
            }

            float Cells(float2 p)
            {
                return SAMPLE_TEXTURE2D(_Cells,sampler_Cells,p*(1.0/32.0)).r;
            }

            half4 Frag(Interpolator i) : SV_Target
            {
                float3 ray = normalize(i.ray);
                float h = saturate(ray.y);
                float chord = length(ray - _SunDir.xyz);
                float sunward = saturate(dot(ray,_SunDir.xyz));
                half3 horizon = half3(0.60,0.865,0.955) + half3(0.21,0.07,0.01)*sunward;
                half3 sky = lerp(horizon,half3(0.055,0.515,0.855),smoothstep(0,0.36,h));
                sky = lerp(sky,half3(0.012,0.115,0.465),smoothstep(0.18,0.98,h));

                // Two infinite cloud decks. The lower one moves in perspective with the eye.
                float2 plane = ray.xz / max(0.018,abs(ray.y));
                float2 wind = float2(-0.042,0.013)*_Time.y;
                float2 p = plane*float2(2.1,3.25)+wind;
                if (ray.y < 0) p = (_WorldSpaceCameraPos.xz + plane*max(1,36+_WorldSpaceCameraPos.y))*0.047+wind;
                float2 q = float2(0.80*p.x-0.60*p.y,0.60*p.x+0.80*p.y);
                float low = Cells(p);
                float detail = Cells(q*2.35+wind*0.38);
                float density = low*0.57 + detail*0.28 + Cells(p*5.5)*0.15;
                float lip = density-Cells(p+float2(0.27,0.15))*0.55-detail*0.27;
                half3 cloud = lerp(half3(0.52,0.738,0.925),half3(0.997,0.984,0.937),
                                   smoothstep(0.018,0.142,lip));
                if (ray.y < 0)
                {
                    half3 sea = lerp(half3(0.36,0.66,0.85),cloud,smoothstep(0.20,0.62,density));
                    return half4(lerp(horizon,sea,smoothstep(0.0,0.27,-ray.y)),1);
                }

                float bank = smoothstep(0.59,0.646,density);
                bank *= smoothstep(0.015,0.16,h)*(1-smoothstep(0.30,0.67,h));
                bank *= smoothstep(0.15,0.46,chord);
                float silk = Cells(plane*float2(1.45,10)+wind*0.42);
                sky = lerp(sky,half3(0.81,0.935,1),0.26*smoothstep(0.55,0.84,silk)*smoothstep(0.22,0.7,h));
                sky = lerp(sky,cloud,bank);
                sky += half3(1.0,0.72,0.37)*(0.27*exp2(-5*chord*chord)+0.83*exp2(-19*chord));
                float disk = 1-smoothstep(0.022,0.025,chord);
                return half4(lerp(sky,half3(2.8,2.43,1.58),disk),1);
            }
            #endif
            ENDHLSL
        }
    }
    Fallback Off
}

Shader "Skybreak/SkyDome"
{
    Properties
    {
        [HideInInspector] _SunDir ("Sun", Vector) = (-0.62, 0.68, -0.39, 0)
        [HideInInspector] _Horizon ("Horizon", Color) = (0.76,0.85,0.88,1)
        [HideInInspector] _MidSky ("Middle sky", Color) = (0.37,0.66,0.81,1)
        [HideInInspector] _Zenith ("Zenith", Color) = (0.2,0.42,0.63,1)
        [HideInInspector] _Escarpment ("Cliffs", Color) = (0.7,0.49,0.38,1)
        [HideInInspector] _SunTint ("Sun tint", Color) = (0.973,0.939,0.811,1)
        [HideInInspector] _WindDir ("Wind", Vector) = (0.5, 0, -0.866, 0)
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
            #pragma multi_compile_local _ RELAY_SCENERY RELAY_MOTION
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _SunDir;
                float4 _Horizon, _MidSky, _Zenith, _Escarpment, _SunTint;
                float4 _WindDir;
                float _WriteDepth;
                float _Faces;
            CBUFFER_END

            // Scene-linear colours, with headroom for the station's white enamel and HUD.
            // Both sides of the horizon meet at the same colour, even at grazing angles.
            half3 Air(float elevation)
            {
                half3 horizon = _Horizon.rgb;
                half3 blue = _MidSky.rgb;
                half3 top = _Zenith.rgb;
                half3 sky = lerp(horizon,blue,smoothstep(-0.05,0.52,elevation));
                sky = lerp(sky,top,smoothstep(0.32,1.0,elevation));
                return lerp(sky,0.91*horizon,smoothstep(0,0.74,-elevation));
            }

            half3 ScatteredSky(float elevation, float radius2)
            {
                half glow = 0.008/(0.008 + radius2);
                half haze = saturate(1.0 - radius2*0.86);
                return lerp(Air(elevation),_SunTint.rgb,0.20*haze*haze + 0.54*glow);
            }

            #if defined(RELAY_SCENERY) || defined(RELAY_MOTION)
            struct Vertex
            {
                float3 position : POSITION;
                float3 normal : NORMAL;
                half4 paint : COLOR;
                #if defined(RELAY_MOTION)
                    float4 motion : TEXCOORD0;
                #endif
            };

            struct Interpolator
            {
                float4 position : SV_POSITION;
                half3 color : TEXCOORD0;
            };

            #if defined(RELAY_MOTION)
            float3 Spin(float3 p, float3 axis, float s, float c)
            {
                return p*c + cross(axis,p)*s + axis*dot(axis,p)*(1-c);
            }
            #endif

            // The cloud decks have their own height within each billow in the red channel.
            // Blended vertex colours keep the relief without painting a noisy white contour.
            half3 CloudColor(half profile, half light, half normalY, float altitude, float viewY)
            {
                half level = saturate(0.12 + 0.72*profile + 0.13*light + 0.11*normalY);
                half3 cloud = lerp(0.61*_Horizon.rgb+0.08*_Zenith.rgb,0.50*_Horizon.rgb+0.46,level);
                if (altitude < 0) return lerp(0.9*_Horizon.rgb,cloud,0.84);
                return lerp(Air(viewY),cloud,0.76);
            }

            Interpolator Vert(Vertex v)
            {
                Interpolator o;
                float3 p = v.position;
                float3 n = v.normal;
                #if defined(RELAY_MOTION)
                    // Positive rates spin rotors, negative ones describe level flight.
                    bool rotor = v.motion.w > 0;
                    float3 axis = rotor ? _WindDir.xyz : float3(0,1,0);
                    float3 pivot = rotor ? v.motion.xyz : 0;
                    float s, c;
                    sincos(_Time.y * abs(v.motion.w),s,c);
                    p = Spin(p-pivot,axis,s,c) + pivot;
                    n = Spin(n,axis,s,c);
                #endif

                float3 ws = TransformObjectToWorld(p);
                o.position = TransformWorldToHClip(ws);
                float3 offset = ws - _WorldSpaceCameraPos;
                float dist = length(offset);
                half lit = saturate(dot(n,_SunDir.xyz));
                #if defined(RELAY_SCENERY)
                    if (v.paint.a < 0.12)
                    {
                        o.color = CloudColor(v.paint.r,lit,n.y,ws.y,offset.y/max(1.0,dist));
                        return o;
                    }
                    if (v.paint.a < 0.24)
                    {
                        // Soft high streaks have no alpha blending or scrolling UVs. Their
                        // perimeter meets the sky colour at each vertex of the arc.
                        float3 ray = offset / max(1.0,dist);
                        half3 clear = ScatteredSky(ray.y,max(0.0,2.0 - 2.0*dot(ray,_SunDir.xyz)));
                        o.color = lerp(clear,half3(0.797,0.850,0.858),v.paint.r);
                        return o;
                    }
                #endif

                half3 pigment = v.paint.rgb * v.paint.rgb;
                half up = saturate(0.5 + 0.5*n.y);
                half3 fill = lerp(half3(0.36,0.410,0.490),half3(0.636,0.705,0.768),up);
                half3 color = pigment * (fill + half3(0.47,0.415,0.337)*lit);
                if (v.paint.a < 0.5) color = pigment;
                #if defined(RELAY_SCENERY)
                    else if (v.paint.a < 0.9)
                    {
                        half value = dot(pigment,half3(0.25,0.63,0.12));
                        half3 stone = lerp(pigment,_Escarpment.rgb * (0.52 + 1.7 * value),0.72);
                        color = stone*(half3(0.47,0.432,0.530) + half3(0.575,0.466,0.363)*lit);
                        color += half3(0.028,0.031,0.062)*(1-lit);
                    }
                #endif

                // Euclidean distance keeps atmospheric colour stable under camera rotation.
                // The denser valley air merges the foot of each mesa with the lower cloud deck.
                float path = max(0.0,dist-24.0);
                half transmittance = exp2(-path*(0.003 + 0.000021*path));
                half valley = 1-smoothstep(-37.0,9.0,ws.y);
                half3 mist = lerp(0.78*_Horizon.rgb + 0.1*_MidSky.rgb,0.92*_Horizon.rgb+0.06,valley);
                #if defined(RELAY_SCENERY)
                    if (ws.y < -22.0)
                    {
                        float3 ray = offset / max(1.0,dist);
                        half3 air = ScatteredSky(ray.y,max(0.0,2.0 - 2.0*dot(ray,_SunDir.xyz)));
                        mist = lerp(mist,air,smoothstep(22,39,-ws.y));
                    }
                #endif
                o.color = lerp(mist,color,transmittance*(1-valley*valley));
                return o;
            }

            half4 Frag(Interpolator i) : SV_Target { return half4(i.color,1); }
            #else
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

            // No horizon projection, time-dependent noise, texture fetches or HDR values.
            half4 Frag(Interpolator i) : SV_Target
            {
                float3 ray = normalize(i.ray);
                float radius2 = max(0.0,2.0 - 2.0*dot(ray,_SunDir.xyz));
                half3 sky = ScatteredSky(ray.y,radius2);
                float feather = max(0.00015,0.70*fwidth(radius2));
                half sun = 1-smoothstep(0.00055-feather,0.00055+feather,radius2);
                return half4(lerp(sky,_SunTint.rgb,sun),1);
            }
            #endif
            ENDHLSL
        }
    }
    Fallback Off
}

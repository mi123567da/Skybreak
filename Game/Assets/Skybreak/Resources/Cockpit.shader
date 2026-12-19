Shader "Skybreak/Cockpit"
{
    Properties { [PerRendererData] _MainTex("Glyph atlas",2D)="white"{} }
    SubShader
    {
        Tags { "Queue"="Overlay" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off ZWrite Off ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            struct input_t { float4 pos:POSITION; float2 uv:TEXCOORD0; half4 tint:COLOR; };
            struct output_t { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; half4 tint:COLOR; };
            output_t vert(input_t v)
            {
                output_t o;
                o.pos=UnityObjectToClipPos(v.pos);
                o.uv=v.uv; o.tint=v.tint;
                return o;
            }
            half4 frag(output_t i):SV_Target
            {
                half4 c=i.tint;
                if(i.uv.x < -2)
                {
                    half2 edge=abs((i.uv+float2(4,0))*2-1);
                    half d=max(edge.x,edge.y);
                    c.a*=d*d*d*d*d;
                }
                else if(i.uv.x>=0) c.a*=tex2D(_MainTex,i.uv).a;
                return c;
            }
            ENDCG
        }
    }
}

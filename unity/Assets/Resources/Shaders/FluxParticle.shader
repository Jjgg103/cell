// Dibujo de las partículas de flujo: cada partícula es un quad orientado a la cámara generado en el
// sombreador de vértices a partir de SV_VertexID (Graphics.RenderPrimitives, sin malla ni CPU).
Shader "Cell/FluxParticle"
{
    Properties { _Intensity ("Intensidad", Range(0,4)) = 1.5 }
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend SrcAlpha One
        ZWrite Off
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "UnityCG.cginc"

            struct Particle { float3 pos; float t; float4 color; float size; float seed; float2 pad; };
            StructuredBuffer<Particle> _Particles;
            float _Intensity;

            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };

            static const float2 corners[6] = { float2(-1,-1), float2(1,-1), float2(1,1), float2(-1,-1), float2(1,1), float2(-1,1) };

            v2f vert (uint vid : SV_VertexID)
            {
                Particle p = _Particles[vid / 6];
                float2 c = corners[vid % 6];
                float3 right = UNITY_MATRIX_V[0].xyz;
                float3 up = UNITY_MATRIX_V[1].xyz;
                float3 world = p.pos + (right * c.x + up * c.y) * p.size;
                v2f o;
                o.pos = p.size > 0 ? UnityWorldToClipPos(world) : float4(0, 0, -1, 1);   // oculta: degenerada
                o.uv = c;
                o.color = p.color;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float r2 = dot(i.uv, i.uv);
                float a = saturate(1 - r2);
                a = a * a;
                float core = exp(-r2 * 8);
                return float4(i.color.rgb * (1 + core) * _Intensity, a * i.color.a);
            }
            ENDCG
        }
    }
}

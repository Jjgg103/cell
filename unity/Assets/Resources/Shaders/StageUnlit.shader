// Material de la escena 3D de rutas: color (por instancia o por material) × textura opcional,
// con un sombreado simple opcional (_Shade) y luz de borde para dar volumen a tubos y esferas.
// Se usa para partículas de flujo instanciadas, tubos de reacción, tarjetas de metabolitos y
// volúmenes de los compartimentos. Transparente, sin escritura en el búfer de profundidad.
Shader "Cell/StageUnlit"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Textura", 2D) = "white" {}
        _Shade ("Sombreado", Range(0,1)) = 0
        _Rim ("Borde", Range(0,2)) = 0
        [Enum(Off,0,On,1)] _ZWrite ("Escribe profundidad", Float) = 0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Caras", Float) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Mezcla destino", Float) = 10
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend SrcAlpha [_DstBlend]
        ZWrite [_ZWrite]
        Cull [_Cull]
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            half _Shade, _Rim;
            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float4, _Color)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float3 n : TEXCOORD1; float3 v : TEXCOORD2; UNITY_VERTEX_INPUT_INSTANCE_ID };

            v2f vert (appdata i)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_TRANSFER_INSTANCE_ID(i, o);
                o.pos = UnityObjectToClipPos(i.vertex);
                o.uv = TRANSFORM_TEX(i.uv, _MainTex);
                o.n = UnityObjectToWorldNormal(i.normal);
                o.v = WorldSpaceViewDir(i.vertex);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                float4 c = UNITY_ACCESS_INSTANCED_PROP(Props, _Color) * tex2D(_MainTex, i.uv);
                float3 n = normalize(i.n);
                float3 l = normalize(float3(0.35, 0.75, 0.55));
                float shade = lerp(1.0, 0.45 + 0.75 * saturate(dot(n, l)), _Shade);
                float rim = pow(1.0 - saturate(abs(dot(normalize(i.v), n))), 3.0) * _Rim;
                c.rgb = c.rgb * shade + c.rgb * rim;
                return c;
            }
            ENDCG
        }
    }
}

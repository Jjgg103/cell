// Orgánulos opacos: modelo Standard (PBR) + luz de borde y emisión modulada por la actividad
// metabólica (_Activity ∈ [0, 1+], que escribe CellVisuals cada fotograma).
Shader "Cell/Organelle"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _EmissionColor ("Emisión", Color) = (0,0,0,1)
        _Glossiness ("Suavidad", Range(0,1)) = 0.5
        _Rim ("Luz de borde", Range(0,2)) = 0.6
        _Activity ("Actividad", Range(0,3)) = 0.3
        _Pulse ("Pulso", Range(0,1)) = 0.2
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 200
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows
        #pragma multi_compile_instancing
        #pragma target 3.5

        struct Input { float3 viewDir; float3 worldPos; };
        fixed4 _Color, _EmissionColor;
        half _Glossiness, _Rim, _Pulse;
        float _Activity;   // uniforme común (MaterialPropertyBlock por renderizador o por lote instanciado)

        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            float act = _Activity;
            o.Albedo = _Color.rgb;
            o.Metallic = 0;
            o.Smoothness = _Glossiness;
            float rim = pow(1.0 - saturate(dot(normalize(IN.viewDir), o.Normal)), 3.0) * _Rim;
            // pulso lento que viaja por el espacio: la actividad se "ve" latir
            float pulse = 1.0 + _Pulse * sin(_Time.y * (2.0 + 4.0 * act) + dot(IN.worldPos, float3(0.7, 0.4, 0.5)));
            o.Emission = _EmissionColor.rgb * act * pulse + _Color.rgb * rim * 0.5;
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}

// Membranas translúcidas (plasmática, envoltura nuclear, membrana mitocondrial externa, sinusoide):
// la opacidad crece en los bordes (efecto Fresnel), como en una imagen de microscopía.
Shader "Cell/Membrane"
{
    Properties
    {
        _Color ("Color", Color) = (1,0.8,0.6,1)
        _Alpha ("Opacidad", Range(0,1)) = 0.3
        _FresnelPower ("Potencia Fresnel", Range(0.5,8)) = 3
        _Activity ("Actividad", Range(0,3)) = 0
        _Tint ("Tinte de actividad", Color) = (0.3,1,0.5,1)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        LOD 200
        ZWrite Off
        Cull Back
        CGPROGRAM
        #pragma surface surf Standard alpha:fade
        #pragma multi_compile_instancing
        #pragma target 3.5

        struct Input { float3 viewDir; float3 worldPos; };
        fixed4 _Color, _Tint;
        half _Alpha, _FresnelPower;
        float _Activity;   // uniforme común (MaterialPropertyBlock por renderizador o por lote instanciado)

        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            float act = _Activity;
            float f = pow(1.0 - saturate(abs(dot(normalize(IN.viewDir), o.Normal))), _FresnelPower);
            float3 col = lerp(_Color.rgb, _Tint.rgb, saturate(act) * 0.6);
            o.Albedo = col;
            o.Smoothness = 0.7;
            o.Emission = col * f * (0.35 + 0.5 * act);
            o.Alpha = saturate(_Alpha * 0.35 + f * _Alpha * 1.6);
        }
        ENDCG
    }
    FallBack "Transparent/Diffuse"
}

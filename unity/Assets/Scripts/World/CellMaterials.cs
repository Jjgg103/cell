// Materiales de la célula, creados a partir de los sombreadores de Resources/Shaders.
// (El editor los guarda como recursos al generar el prefab; en ejecución se crean al vuelo.)
using System.Collections.Generic;
using UnityEngine;

namespace Cell.World
{
    public static class CellMaterials
    {
        static readonly Dictionary<string, Material> cache = new Dictionary<string, Material>();

        public static Shader OrganelleShader => Resources.Load<Shader>("Shaders/CellOrganelle");
        public static Shader MembraneShader => Resources.Load<Shader>("Shaders/CellMembrane");

        public static IEnumerable<KeyValuePair<string, Material>> All => cache;

        /// <summary>Material opaco con brillo de borde y emisión modulada por la actividad.</summary>
        public static Material Organelle(string key, Color color, Color emission, float smoothness = 0.45f, float rim = 0.6f)
        {
            if (cache.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(OrganelleShader) { name = key, enableInstancing = true };
            m.SetColor("_Color", color);
            m.SetColor("_EmissionColor", emission);
            m.SetFloat("_Glossiness", smoothness);
            m.SetFloat("_Rim", rim);
            return cache[key] = m;
        }

        /// <summary>Material translúcido de efecto Fresnel (membranas).</summary>
        public static Material Membrane(string key, Color color, float alpha, float fresnel = 3f)
        {
            if (cache.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(MembraneShader) { name = key };
            m.SetColor("_Color", color);
            m.SetFloat("_Alpha", alpha);
            m.SetFloat("_FresnelPower", fresnel);
            return cache[key] = m;
        }

        public static void Register(string key, Material m) => cache[key] = m;
    }
}

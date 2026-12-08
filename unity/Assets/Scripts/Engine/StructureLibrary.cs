// Estructuras químicas de los metabolitos: imágenes 2D generadas con RDKit por
// scripts/structures.py a partir de data/structures.json (Resources/Structures/<clave>.png) y un
// índice especie → clave y fórmula (Resources/Structures/index.json).
using System.Collections.Generic;
using UnityEngine;

namespace Cell.Engine
{
    public static class StructureLibrary
    {
        static Dictionary<string, string> speciesKey;
        static Dictionary<string, string> formulas;
        static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>();

        static void Load()
        {
            if (speciesKey != null) return;
            speciesKey = new Dictionary<string, string>();
            formulas = new Dictionary<string, string>();
            var ta = Resources.Load<TextAsset>("Structures/index");
            if (ta == null) { Debug.LogWarning("Falta Resources/Structures/index.json (ejecuta scripts/structures.py)"); return; }
            var d = (Dictionary<string, object>)MiniJson.Parse(ta.text);
            foreach (var kv in d.O("species")) speciesKey[kv.Key] = kv.Value as string;
            foreach (var kv in d.O("formula")) formulas[kv.Key] = kv.Value as string;
        }

        /// <summary>Clave de estructura de una especie del modelo (null si no es una molécula).</summary>
        public static string Key(string speciesId)
        {
            Load();
            if (speciesId == null) return null;
            string id = Didactic.BaseId(speciesId);
            if (speciesKey.TryGetValue(id, out var k)) return k;
            // intermediarios de la capa didáctica (x:…): su clave de estructura
            Didactic.Load();
            return Didactic.Species.TryGetValue(id, out var ds) ? ds.Structure : null;
        }

        /// <summary>Imagen de la estructura (trazos claros, fondo transparente) o null.</summary>
        public static Texture2D Get(string speciesId)
        {
            var key = Key(speciesId);
            if (key == null) return null;
            if (!cache.TryGetValue(key, out var tex))
            {
                tex = Resources.Load<Texture2D>("Structures/" + key);
                cache[key] = tex;
            }
            return tex;
        }

        /// <summary>Fórmula (forma iónica a pH 7).</summary>
        public static string Formula(string speciesId)
        {
            var key = Key(speciesId);
            return key != null && formulas.TryGetValue(key, out var f) ? f : "";
        }
    }
}

// Capa didáctica del modelo (data/biochem.json, copiada a StreamingAssets por scripts/build.sh).
// No interviene en la simulación: da a cada reacción su ecuación química completa, los cosustratos
// y coproductos, los cofactores y vitaminas y, en las reacciones que el motor agrupa, sus pasos
// enzimáticos; y a cada ruta su ecuación global, sus compartimentos y la disposición del diagrama.
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Cell.Engine
{
    /// <summary>Cosustrato o coproducto de una reacción: texto químico y, si es una especie del modelo, su id.</summary>
    public readonly struct SideItem
    {
        public readonly string Text, Species;
        public SideItem(string raw)
        {
            int k = raw.LastIndexOf('|');
            Text = k >= 0 ? raw.Substring(0, k) : raw;
            Species = k >= 0 ? raw.Substring(k + 1) : null;
        }
    }

    public sealed class StepInfo
    {
        public string Label, Ec, Equation;
        public List<string> From = new List<string>(), To = new List<string>();
        public List<SideItem> In = new List<SideItem>(), Out = new List<SideItem>();
        public List<string> Cofactors = new List<string>(), Vitamins = new List<string>();
        public int Protons;
        public bool Membrane;
    }

    public sealed class DidacticReaction
    {
        public string Label, Equation, Note;
        public List<SideItem> In = new List<SideItem>(), Out = new List<SideItem>();
        public List<string> Cotransport = new List<string>(), Cofactors = new List<string>(), Vitamins = new List<string>(), Parts = new List<string>();
        public List<StepInfo> Steps = new List<StepInfo>();
        public int Protons;      // H⁺ de la matriz al espacio intermembrana (negativo: hacia la matriz)
        public bool Membrane;    // proteína de membrana (transportador, complejo respiratorio)
    }

    public sealed class BandInfo { public string Id, Name; public float Y0, Y1; }
    public sealed class LoopInfo { public string From, To, Reaction, Label; }

    public sealed class DisplaySpecies { public string Id, Name, Compartment, Structure, Symbol; }

    public sealed class DidacticPathway
    {
        public string Summary;
        public List<BandInfo> Bands = new List<BandInfo>();
        public Dictionary<string, Vector2> Layout = new Dictionary<string, Vector2>();
        public Dictionary<string, Vector2> Hubs = new Dictionary<string, Vector2>();
        public Dictionary<string, Dictionary<string, string>> Alias = new Dictionary<string, Dictionary<string, string>>();
        public List<LoopInfo> Loops = new List<LoopInfo>();
        public Vector2? Center;
    }

    public static class Didactic
    {
        public static readonly Dictionary<string, DidacticReaction> Reactions = new Dictionary<string, DidacticReaction>();
        public static readonly Dictionary<string, DidacticPathway> Pathways = new Dictionary<string, DidacticPathway>();
        public static readonly Dictionary<string, DisplaySpecies> Species = new Dictionary<string, DisplaySpecies>();
        public static readonly Dictionary<string, string> BandNames = new Dictionary<string, string>();
        public static bool Loaded { get; private set; }

        public static DidacticReaction Reaction(string id) => id != null && Reactions.TryGetValue(id, out var r) ? r : null;
        public static DidacticPathway Pathway(string id) => id != null && Pathways.TryGetValue(id, out var p) ? p : null;

        /// <summary>Id de la especie de un nodo del diagrama: «glu_c@2» → «glu_c».</summary>
        public static string BaseId(string nodeId)
        {
            int k = nodeId.IndexOf('@');
            return k > 0 ? nodeId.Substring(0, k) : nodeId;
        }

        public static string BandName(string id) => BandNames.TryGetValue(id, out var n) ? n : id;

        static List<SideItem> Sides(Dictionary<string, object> d, string k)
        {
            var l = new List<SideItem>();
            foreach (var o in d.L(k)) l.Add(new SideItem((string)o));
            return l;
        }

        static List<string> Strings(Dictionary<string, object> d, string k)
        {
            var l = new List<string>();
            foreach (var o in d.L(k)) l.Add((string)o);
            return l;
        }

        static Vector2 V2(object o) => o is List<object> xy && xy.Count >= 2 ? new Vector2((float)(double)xy[0], (float)(double)xy[1]) : Vector2.zero;

        public static void Load()
        {
            if (Loaded) return;
            string path = Path.Combine(Application.streamingAssetsPath, "biochem.json");
            if (!File.Exists(path)) { Debug.LogWarning("Falta " + path + " (ejecuta scripts/build.sh)"); return; }
            var d = (Dictionary<string, object>)MiniJson.Parse(File.ReadAllText(path));
            foreach (var kv in d.O("bandNames")) BandNames[kv.Key] = (string)kv.Value;
            foreach (var kv in d.O("species"))
            {
                var s = (Dictionary<string, object>)kv.Value;
                Species[kv.Key] = new DisplaySpecies { Id = kv.Key, Name = s.S("name"), Compartment = s.S("comp"), Structure = s.S("structure", null), Symbol = s.S("symbol", null) };
            }
            foreach (var kv in d.O("reactions"))
            {
                var r = (Dictionary<string, object>)kv.Value;
                var dr = new DidacticReaction
                {
                    Label = r.S("label"), Equation = r.S("eq"), Note = r.S("note", null),
                    In = Sides(r, "in"), Out = Sides(r, "out"), Cotransport = Strings(r, "co"), Cofactors = Strings(r, "cof"),
                    Vitamins = Strings(r, "vit"), Parts = Strings(r, "parts"), Protons = (int)r.D("H", 0), Membrane = r.B("mem"),
                };
                foreach (Dictionary<string, object> s in r.L("steps"))
                    dr.Steps.Add(new StepInfo
                    {
                        Label = s.S("label"), Ec = s.S("ec", null), Equation = s.S("eq"), From = Strings(s, "from"), To = Strings(s, "to"),
                        In = Sides(s, "in"), Out = Sides(s, "out"), Cofactors = Strings(s, "cof"), Vitamins = Strings(s, "vit"),
                        Protons = (int)s.D("H", 0), Membrane = s.B("mem"),
                    });
                Reactions[kv.Key] = dr;
            }
            foreach (var kv in d.O("pathways"))
            {
                var p = (Dictionary<string, object>)kv.Value;
                var dp = new DidacticPathway { Summary = p.S("summary", null) };
                foreach (Dictionary<string, object> b in p.L("bands"))
                    dp.Bands.Add(new BandInfo { Id = b.S("id"), Name = BandName(b.S("id")), Y0 = (float)b.D("y0", 0), Y1 = (float)b.D("y1", 1) });
                foreach (var n in p.O("layout")) dp.Layout[n.Key] = V2(n.Value);
                foreach (var h in p.O("hubs")) dp.Hubs[h.Key] = V2(h.Value);
                foreach (var a in p.O("alias"))
                {
                    var map = new Dictionary<string, string>();
                    foreach (var m in (Dictionary<string, object>)a.Value) map[m.Key] = (string)m.Value;
                    dp.Alias[a.Key] = map;
                }
                foreach (Dictionary<string, object> l in p.L("loops"))
                    dp.Loops.Add(new LoopInfo { From = l.S("from"), To = l.S("to"), Reaction = l.S("reaction"), Label = l.S("label") });
                if (p.ContainsKey("center")) dp.Center = V2(p["center"]);
                Pathways[kv.Key] = dp;
            }
            Loaded = true;
        }
    }
}

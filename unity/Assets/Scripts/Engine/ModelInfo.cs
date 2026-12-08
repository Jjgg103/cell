// Descripción del modelo (especies, reacciones, rutas, escenarios, orgánulos…) leída de
// cell_describe(). Es inmutable y puede compartirse entre hilos.
using System.Collections.Generic;
using UnityEngine;

namespace Cell.Engine
{
    public sealed class SpeciesInfo
    {
        public int Index;
        public string Id, Name, Compartment, Unit, Formula, Kind;
        public bool Fixed, Currency, Polymer;
        public double Initial;
    }

    public sealed class TermInfo
    {
        public string Species;
        public int SpeciesIndex;
        public double Stoich, K;
    }

    public sealed class ReactionInfo
    {
        public int Index;
        public string Id, Name, Enzyme, Gene, Ec, Equation, Ref, Notes;
        public bool Reversible, Estimated;
        public double Vmax, DG0, Z, NH;
        public List<string> Pathways = new List<string>();
        public List<TermInfo> Substrates = new List<TermInfo>(), Products = new List<TermInfo>();
        public List<string> Activators = new List<string>(), Inhibitors = new List<string>();
        public List<string> Signals = new List<string>();   // "pka (inactiva)", "insulin (activa)"…
    }

    public sealed class ParameterInfo
    {
        public string Id, Name, Unit, Description;
        public double Value, Min, Max;
        public bool Log;
    }

    public sealed class PathwayInfo
    {
        public string Id, Name, Chapter, Organelle, Description;
        public Color Color;
        public List<string> Reactions = new List<string>();
        public Dictionary<string, Vector2> Layout = new Dictionary<string, Vector2>();
    }

    public sealed class ScenarioInfo { public string Id, Name, Description; }
    public sealed class ObservableInfo { public int Index; public string Id, Name, Unit, Description; }

    public sealed class OrganelleInfo
    {
        public string Id, Name, Description;
        public List<string> Pathways = new List<string>();
    }

    /// <summary>Canal de partículas: el flujo de una reacción visto como tráfico entre dos lugares de la célula.</summary>
    public sealed class ChannelInfo
    {
        public string Id, Name, Reaction, From, To;
        public int ReactionIndex;
        public Color Color;
        public float Gain;
    }

    public sealed class ModelInfo
    {
        public string Name, Version, Description;
        public List<SpeciesInfo> Species = new List<SpeciesInfo>();
        public List<ReactionInfo> Reactions = new List<ReactionInfo>();
        public List<ParameterInfo> Parameters = new List<ParameterInfo>();
        public List<PathwayInfo> Pathways = new List<PathwayInfo>();
        public List<ScenarioInfo> Scenarios = new List<ScenarioInfo>();
        public List<ObservableInfo> Observables = new List<ObservableInfo>();
        public List<OrganelleInfo> Organelles = new List<OrganelleInfo>();
        public List<ChannelInfo> Channels = new List<ChannelInfo>();
        public List<string> Signals = new List<string>();
        public Dictionary<string, string> CompartmentNames = new Dictionary<string, string>();

        readonly Dictionary<string, int> speciesIdx = new Dictionary<string, int>();
        readonly Dictionary<string, int> reactionIdx = new Dictionary<string, int>();
        readonly Dictionary<string, int> observableIdx = new Dictionary<string, int>();

        public int SpeciesIndex(string id) => id != null && speciesIdx.TryGetValue(id, out var i) ? i : -1;
        public int ReactionIndex(string id) => id != null && reactionIdx.TryGetValue(id, out var i) ? i : -1;
        public int ObservableIndex(string id) => id != null && observableIdx.TryGetValue(id, out var i) ? i : -1;
        public PathwayInfo Pathway(string id) => Pathways.Find(p => p.Id == id);
        public OrganelleInfo Organelle(string id) => Organelles.Find(o => o.Id == id);

        public static Color ParseColor(string hex, Color fallback)
        {
            return !string.IsNullOrEmpty(hex) && ColorUtility.TryParseHtmlString(hex, out var c) ? c : fallback;
        }

        static readonly Dictionary<string, string> SignalNames = new Dictionary<string, string>
        {
            { "insulin", "insulina" }, { "glucagon", "glucagón" }, { "pka", "PKA" }, { "phospho", "fosforilación por PKA" },
            { "ampk", "AMPK" }, { "pdh", "PDH activa" }, { "gng_gene", "programa de ayuno" }, { "lipo_gene", "programa lipogénico" },
        };
        public static string SignalName(string id) => SignalNames.TryGetValue(id, out var n) ? n : id;

        public static ModelInfo FromJson(string json)
        {
            var d = (Dictionary<string, object>)MiniJson.Parse(json);
            var m = new ModelInfo();
            var meta = d.O("meta");
            m.Name = meta.S("name"); m.Version = meta.S("version"); m.Description = meta.S("description");

            foreach (Dictionary<string, object> c in d.L("compartments")) m.CompartmentNames[c.S("id")] = c.S("name");

            foreach (Dictionary<string, object> s in d.L("species"))
            {
                var si = new SpeciesInfo
                {
                    Index = m.Species.Count, Id = s.S("id"), Name = s.S("name"), Compartment = s.S("comp"), Unit = s.S("unit"),
                    Formula = s.S("formula"), Kind = s.S("kind"), Fixed = s.B("fixed"), Currency = s.B("currency"),
                    Polymer = s.B("polymer"), Initial = s.D("init", 0),
                };
                m.speciesIdx[si.Id] = si.Index;
                m.Species.Add(si);
            }

            foreach (Dictionary<string, object> r in d.L("reactions"))
            {
                var ri = new ReactionInfo
                {
                    Index = m.Reactions.Count, Id = r.S("id"), Name = r.S("name"), Enzyme = r.S("enzyme"), Gene = r.S("gene"),
                    Ec = r.S("ec"), Equation = r.S("eq"), Ref = r.S("ref"), Notes = r.S("notes"), Reversible = r.B("reversible"),
                    Estimated = r.B("estimated"), Vmax = r.D("vmax", 0), DG0 = r.D("dG0"), Z = r.D("z", 0), NH = r.D("nH", 0),
                };
                foreach (var p in r.L("pathways")) ri.Pathways.Add((string)p);
                foreach (Dictionary<string, object> t in r.L("substrates"))
                    ri.Substrates.Add(new TermInfo { Species = t.S("s"), SpeciesIndex = m.SpeciesIndex(t.S("s")), Stoich = t.D("n", 1), K = t.D("K", 0) });
                foreach (Dictionary<string, object> t in r.L("products"))
                    ri.Products.Add(new TermInfo { Species = t.S("s"), SpeciesIndex = m.SpeciesIndex(t.S("s")), Stoich = t.D("n", 1), K = t.D("K", 0) });
                foreach (Dictionary<string, object> mo in r.L("modifiers"))
                    (mo.S("type") == "act" ? ri.Activators : ri.Inhibitors).Add(mo.S("s"));
                foreach (Dictionary<string, object> sg in r.L("signals"))
                    ri.Signals.Add(SignalName(sg.S("s")) + (sg.S("mode") == "on" ? " (activa)" : " (inactiva)"));
                m.reactionIdx[ri.Id] = ri.Index;
                m.Reactions.Add(ri);
            }

            foreach (Dictionary<string, object> p in d.L("parameters"))
                m.Parameters.Add(new ParameterInfo
                {
                    Id = p.S("id"), Name = p.S("name"), Unit = p.S("unit"), Description = p.S("description"),
                    Value = p.D("value", 0), Min = p.D("min", 0), Max = p.D("max", 1), Log = p.B("log"),
                });

            foreach (Dictionary<string, object> p in d.L("pathways"))
            {
                var pi = new PathwayInfo
                {
                    Id = p.S("id"), Name = p.S("name"), Chapter = p.S("chapter"), Organelle = p.S("organelle"),
                    Description = p.S("description"), Color = ParseColor(p.S("color"), Color.white),
                };
                foreach (var r in p.L("reactions")) pi.Reactions.Add((string)r);
                foreach (var kv in p.O("layout"))
                    if (kv.Value is List<object> xy && xy.Count >= 2)
                        pi.Layout[kv.Key] = new Vector2((float)(double)xy[0], (float)(double)xy[1]);
                m.Pathways.Add(pi);
            }

            foreach (Dictionary<string, object> s in d.L("scenarios"))
                m.Scenarios.Add(new ScenarioInfo { Id = s.S("id"), Name = s.S("name"), Description = s.S("description") });
            foreach (var s in d.L("signals")) m.Signals.Add((string)s);
            foreach (Dictionary<string, object> o in d.L("observables"))
            {
                var oi = new ObservableInfo { Index = m.Observables.Count, Id = o.S("id"), Name = o.S("name"), Unit = o.S("unit"), Description = o.S("description") };
                m.observableIdx[oi.Id] = oi.Index;
                m.Observables.Add(oi);
            }
            foreach (Dictionary<string, object> o in d.L("organelles"))
            {
                var oi = new OrganelleInfo { Id = o.S("id"), Name = o.S("name"), Description = o.S("description") };
                foreach (var p in o.L("pathways")) oi.Pathways.Add((string)p);
                m.Organelles.Add(oi);
            }
            foreach (Dictionary<string, object> c in d.L("channels"))
                m.Channels.Add(new ChannelInfo
                {
                    Id = c.S("id"), Name = c.S("name"), Reaction = c.S("reaction"), ReactionIndex = m.ReactionIndex(c.S("reaction")),
                    From = c.S("from"), To = c.S("to"), Color = ParseColor(c.S("color"), Color.white), Gain = (float)c.D("gain", 50),
                });
            return m;
        }
    }
}

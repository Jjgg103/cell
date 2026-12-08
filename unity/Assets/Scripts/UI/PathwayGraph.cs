// Grafo de una ruta para dibujarla (lo comparten el diagrama 2D y la escena 3D).
//  · Nodos: metabolitos de la disposición didáctica (biochem.json) en una cuadrícula; «x:…» son
//    intermediarios que el motor agrupa y «especie@n» repite una especie para que el dibujo sea claro.
//  · Aristas: una por reacción o, si el motor la agrupa y la ruta muestra sus intermediarios, una por
//    paso enzimático. Cada arista lleva la enzima, los cosustratos y coproductos, las vitaminas, los
//    H⁺ bombeados y el índice de la reacción del motor cuyo flujo y ΔG la animan.
using System.Collections.Generic;
using System.Linq;
using Cell.Engine;
using UnityEngine;

namespace Cell.UI
{
    public sealed class GraphNode
    {
        public string Id;              // id del nodo (puede llevar @n o ser x:…)
        public string Species;         // id de la especie del modelo (null si es un intermediario agrupado)
        public int SpeciesIndex = -1;
        public string Name, Compartment, Formula;
        public Vector2 Pos;            // cuadrícula
        public bool Virtual => SpeciesIndex < 0;
        public List<string> OtherPathways = new List<string>();
        public List<string> OtherNames = new List<string>();
        /// <summary>Producto final de la ruta (solo sale de reacciones): continúa en otras rutas.</summary>
        public bool Sink;
        /// <summary>Sustrato inicial de la ruta (solo entra en reacciones): procede de otras rutas.</summary>
        public bool Source;
        /// <summary>Rutas distintas de esta que consumen el compuesto con reacciones propias (continuación).</summary>
        public List<string> Continues = new List<string>();
        /// <summary>Rutas distintas de esta que lo producen con reacciones propias (procedencia).</summary>
        public List<string> Origins = new List<string>();
        /// <summary>Id base del nodo (sin «@n»), el que se busca en otras rutas.</summary>
        public string BaseId => Engine.Didactic.BaseId(Id);
    }

    public sealed class GraphEdge
    {
        public ReactionInfo Reaction;
        public int Step = -1;           // paso enzimático de una reacción agrupada (−1: la reacción entera)
        public string Label, Ec, Equation;
        public List<GraphNode> From = new List<GraphNode>(), To = new List<GraphNode>();
        public List<SideItem> In = new List<SideItem>(), Out = new List<SideItem>();
        public List<string> Vitamins = new List<string>(), Cofactors = new List<string>();
        public int Protons;
        public bool Membrane;
        public Vector2? FixedHub;       // cuadrícula
        public int Parallel;            // desplazamiento lateral de aristas con los mismos extremos

        public string SideText()
        {
            string a = string.Join(" + ", In.Select(s => s.Text));
            string b = string.Join(" + ", Out.Select(s => s.Text));
            if (a.Length == 0 && b.Length == 0) return "";
            if (a.Length == 0) return "→ " + b;
            if (b.Length == 0) return a + " →";
            return a + " → " + b;
        }
    }

    public sealed class PathwayGraph
    {
        public PathwayInfo Pathway;
        public DidacticPathway Didactic;
        public readonly Dictionary<string, GraphNode> Nodes = new Dictionary<string, GraphNode>();
        public readonly List<GraphEdge> Edges = new List<GraphEdge>();
        public readonly List<BandInfo> Bands = new List<BandInfo>();
        public readonly List<(GraphNode from, GraphNode to, LoopInfo loop, ReactionInfo r)> Loops = new List<(GraphNode, GraphNode, LoopInfo, ReactionInfo)>();
        public Rect Bounds;           // cuadrícula: nodos, centros fijos y compartimentos
        public Vector2? Center;

        public static PathwayGraph Build(ModelInfo m, PathwayInfo p)
        {
            Engine.Didactic.Load();
            var g = new PathwayGraph { Pathway = p, Didactic = Engine.Didactic.Pathway(p.Id) };
            var layout = g.Didactic != null && g.Didactic.Layout.Count > 0 ? g.Didactic.Layout : p.Layout;
            g.Center = g.Didactic?.Center;

            // especie → rutas que la contienen (conexiones entre rutas)
            var inPathways = new Dictionary<string, List<string>>();
            foreach (var q in m.Pathways)
            {
                var lay = Engine.Didactic.Pathway(q.Id)?.Layout ?? q.Layout;
                foreach (var k in lay.Keys)
                {
                    var b = Engine.Didactic.BaseId(k);
                    if (!inPathways.TryGetValue(b, out var l)) inPathways[b] = l = new List<string>();
                    if (!l.Contains(q.Id)) l.Add(q.Id);
                }
            }

            // especie → rutas en las que se consume (sustrato) o se produce (producto), en el sentido escrito
            var consumedIn = new Dictionary<string, HashSet<string>>();
            var producedIn = new Dictionary<string, HashSet<string>>();
            void Mark(Dictionary<string, HashSet<string>> d, string sp, string pid)
            {
                if (sp == null) return;
                if (!d.TryGetValue(sp, out var set)) d[sp] = set = new HashSet<string>();
                set.Add(pid);
            }
            foreach (var q in m.Pathways)
                foreach (var rid in q.Reactions)
                {
                    int ri = m.ReactionIndex(rid);
                    if (ri < 0) continue;
                    foreach (var t in m.Reactions[ri].Substrates) Mark(consumedIn, t.Species, q.Id);
                    foreach (var t in m.Reactions[ri].Products) Mark(producedIn, t.Species, q.Id);
                    var dr0 = Engine.Didactic.Reaction(rid);
                    if (dr0 != null)
                        foreach (var st in dr0.Steps)
                        {
                            foreach (var x in st.From) Mark(consumedIn, Engine.Didactic.BaseId(x), q.Id);
                            foreach (var x in st.To) Mark(producedIn, Engine.Didactic.BaseId(x), q.Id);
                        }
                }

            foreach (var kv in layout)
            {
                var id = kv.Key;
                var baseId = Engine.Didactic.BaseId(id);
                var n = new GraphNode { Id = id, Pos = kv.Value };
                int si = m.SpeciesIndex(baseId);
                if (si >= 0)
                {
                    var sp = m.Species[si];
                    n.Species = sp.Id; n.SpeciesIndex = si; n.Name = sp.Name; n.Compartment = sp.Compartment; n.Formula = sp.Formula;
                }
                else if (Engine.Didactic.Species.TryGetValue(baseId, out var ds))
                {
                    n.Species = null; n.Name = ds.Name; n.Compartment = ds.Compartment; n.Formula = ds.Symbol;
                }
                else continue;
                if (inPathways.TryGetValue(baseId, out var others))
                    foreach (var o in others) if (o != p.Id && o != "intercambio" && o != "senalizacion") { n.OtherPathways.Add(o); n.OtherNames.Add(m.Pathway(o)?.Name ?? o); }
                g.Nodes[id] = n;
            }

            GraphNode Node(string id) => id != null && g.Nodes.TryGetValue(id, out var n) ? n : null;

            foreach (var rid in p.Reactions)
            {
                int ri = m.ReactionIndex(rid);
                if (ri < 0) continue;
                var r = m.Reactions[ri];
                var dr = Engine.Didactic.Reaction(rid);
                Dictionary<string, string> alias = null;
                g.Didactic?.Alias.TryGetValue(rid, out alias);
                string Map(string s) => alias != null && alias.TryGetValue(s, out var a) ? a : s;

                // pasos enzimáticos (si la ruta muestra todos sus nodos)
                if (dr != null && dr.Steps.Count > 0 && dr.Steps.All(st => st.From.All(x => Node(x) != null) && st.To.All(x => Node(x) != null)))
                {
                    for (int i = 0; i < dr.Steps.Count; i++)
                    {
                        var st = dr.Steps[i];
                        var e = new GraphEdge
                        {
                            Reaction = r, Step = i, Label = st.Label, Ec = st.Ec, Equation = st.Equation, In = st.In, Out = st.Out,
                            Vitamins = st.Vitamins, Cofactors = st.Cofactors, Protons = st.Protons, Membrane = st.Membrane,
                        };
                        foreach (var x in st.From) e.From.Add(Node(x));
                        foreach (var x in st.To) e.To.Add(Node(x));
                        if (g.Didactic != null && g.Didactic.Hubs.TryGetValue(rid + "#" + i, out var h)) e.FixedHub = h;
                        g.Edges.Add(e);
                    }
                    continue;
                }

                var edge = new GraphEdge
                {
                    Reaction = r, Label = dr?.Label ?? r.Enzyme, Ec = r.Ec, Equation = dr?.Equation ?? r.Equation,
                    Vitamins = dr?.Vitamins ?? new List<string>(), Cofactors = dr?.Cofactors ?? new List<string>(),
                    Protons = dr?.Protons ?? 0, Membrane = dr?.Membrane ?? false,
                };
                foreach (var t in r.Substrates) { var n = Node(Map(t.Species)); if (n != null && !edge.From.Contains(n)) edge.From.Add(n); }
                foreach (var t in r.Products) { var n = Node(Map(t.Species)); if (n != null && !edge.To.Contains(n)) edge.To.Add(n); }
                if (edge.From.Count == 0 && edge.To.Count == 0) continue;
                if (dr != null)
                {
                    foreach (var s in dr.In) if (s.Species == null || Node(s.Species) == null) edge.In.Add(s);
                    foreach (var s in dr.Out) if (s.Species == null || Node(s.Species) == null) edge.Out.Add(s);
                }
                if (g.Didactic != null && g.Didactic.Hubs.TryGetValue(rid, out var hub)) edge.FixedHub = hub;
                g.Edges.Add(edge);
            }

            // continuación y procedencia: rutas que consumen o producen el compuesto con reacciones que no
            // son de esta ruta. Se descartan las que comparten la mitad de sus reacciones con ella
            // (glucólisis y gluconeogénesis, por ejemplo): son la misma vía en sentido contrario.
            var mine = new HashSet<string>(p.Reactions);
            var cont = new Dictionary<string, HashSet<string>>();
            var orig = new Dictionary<string, HashSet<string>>();
            foreach (var q in m.Pathways)
            {
                if (q.Id == p.Id || q.Id == "intercambio" || q.Id == "senalizacion" || q.Reactions.Count == 0) continue;
                int shared = q.Reactions.Count(mine.Contains);
                if (shared >= 0.5f * Mathf.Min(q.Reactions.Count, Mathf.Max(1, p.Reactions.Count))) continue;
                foreach (var rid in q.Reactions)
                {
                    if (mine.Contains(rid)) continue;
                    int ri = m.ReactionIndex(rid);
                    if (ri < 0) continue;
                    foreach (var t in m.Reactions[ri].Substrates) Mark(cont, t.Species, q.Id);
                    foreach (var t in m.Reactions[ri].Products) Mark(orig, t.Species, q.Id);
                    var dr0 = Engine.Didactic.Reaction(rid);
                    if (dr0 != null)
                        foreach (var st in dr0.Steps)
                        {
                            foreach (var x in st.From) Mark(cont, Engine.Didactic.BaseId(x), q.Id);
                            foreach (var x in st.To) Mark(orig, Engine.Didactic.BaseId(x), q.Id);
                        }
                }
            }

            // productos finales y sustratos iniciales; las rutas conectadas se ordenan para que primero
            // vayan las que continúan con el compuesto (productos) o las que lo aportan (sustratos)
            var outs = new HashSet<GraphNode>();
            var ins = new HashSet<GraphNode>();
            foreach (var e in g.Edges) { foreach (var n in e.From) outs.Add(n); foreach (var n in e.To) ins.Add(n); }
            foreach (var n in g.Nodes.Values)
            {
                n.Sink = ins.Contains(n) && !outs.Contains(n);
                n.Source = outs.Contains(n) && !ins.Contains(n);
                foreach (var q in n.OtherPathways)
                {
                    if (cont.TryGetValue(n.BaseId, out var cs) && cs.Contains(q)) n.Continues.Add(q);
                    if (orig.TryGetValue(n.BaseId, out var os) && os.Contains(q)) n.Origins.Add(q);
                }
                if (n.OtherPathways.Count < 2) continue;
                var pref = n.Source ? producedIn : consumedIn;
                pref.TryGetValue(n.BaseId, out var good);
                var order = Enumerable.Range(0, n.OtherPathways.Count)
                    .OrderBy(i => good != null && good.Contains(n.OtherPathways[i]) ? 0 : 1).ThenBy(i => i).ToList();
                n.OtherPathways = order.Select(i => n.OtherPathways[i]).ToList();
                n.OtherNames = order.Select(i => n.OtherNames[i]).ToList();
            }

            // aristas paralelas (mismos extremos): se separan para que no se tapen
            var groups = new Dictionary<string, int>();
            foreach (var e in g.Edges)
            {
                if (e.FixedHub.HasValue) continue;
                var key = string.Join(",", e.From.Concat(e.To).Select(n => n.Id).OrderBy(s => s));
                groups.TryGetValue(key, out int c);
                e.Parallel = c;
                groups[key] = c + 1;
            }

            if (g.Didactic != null)
            {
                g.Bands.AddRange(g.Didactic.Bands);
                foreach (var l in g.Didactic.Loops)
                {
                    var a = Node(l.From); var b = Node(l.To);
                    int ri = m.ReactionIndex(l.Reaction);
                    if (a != null && b != null) g.Loops.Add((a, b, l, ri >= 0 ? m.Reactions[ri] : null));
                }
            }

            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            void Inc(Vector2 v) { minX = Mathf.Min(minX, v.x); maxX = Mathf.Max(maxX, v.x); minY = Mathf.Min(minY, v.y); maxY = Mathf.Max(maxY, v.y); }
            foreach (var n in g.Nodes.Values) Inc(n.Pos);
            foreach (var e in g.Edges) if (e.FixedHub.HasValue) Inc(e.FixedHub.Value);
            if (g.Nodes.Count == 0) { minX = minY = 0; maxX = maxY = 1; }
            foreach (var b in g.Bands) { minY = Mathf.Min(minY, b.Y0 + 0.5f); maxY = Mathf.Max(maxY, b.Y1 - 0.5f); }
            g.Bounds = Rect.MinMaxRect(minX, minY, maxX, maxY);
            return g;
        }

        /// <summary>Centro de una arista en la cuadrícula.</summary>
        public Vector2 Hub(GraphEdge e)
        {
            if (e.FixedHub.HasValue) return e.FixedHub.Value;
            Vector2 C(List<GraphNode> l) { var c = Vector2.zero; foreach (var n in l) c += n.Pos; return l.Count > 0 ? c / l.Count : c; }
            Vector2 h;
            if (e.From.Count == 0) h = C(e.To) + new Vector2(-0.45f, -0.5f);
            else if (e.To.Count == 0) h = C(e.From) + new Vector2(0.45f, 0.5f);
            else h = (C(e.From) + C(e.To)) * 0.5f;
            if (e.Parallel > 0 && e.From.Count > 0 && e.To.Count > 0)
            {
                var d = (C(e.To) - C(e.From)).normalized;
                var n = new Vector2(-d.y, d.x);
                h += n * (0.32f * ((e.Parallel + 1) / 2) * (e.Parallel % 2 == 1 ? 1 : -1));
            }
            return h;
        }

        /// <summary>Primer nodo que representa una especie (id base, sin «@n»).</summary>
        public GraphNode FindNode(string baseId)
        {
            if (baseId == null) return null;
            foreach (var n in Nodes.Values) if (n.BaseId == baseId) return n;
            return null;
        }

        /// <summary>Compartimento (banda) en una fila de la cuadrícula.</summary>
        public BandInfo BandAt(float y)
        {
            foreach (var b in Bands) if (y >= b.Y0 && y < b.Y1) return b;
            return null;
        }
    }
}

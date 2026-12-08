// Diagrama interactivo de una ruta metabólica (UI Toolkit + Painter2D).
//  · Nodos: metabolitos en las posiciones "layout" de la ruta, con su concentración.
//  · Flechas: reacciones. Grosor ~ log|flujo|; sentido = sentido neto del flujo;
//    color = ΔG (azul cerca del equilibrio, naranja-rojo muy exergónica: pasos de control);
//    puntos que avanzan a lo largo de la flecha con velocidad ∝ log|flujo|.
//  · Etiqueta de enzima clicable → detalles de la reacción (ReactionSelected).
//  · Con estructuras: cada nodo es una tarjeta con la estructura química del metabolito
//    (StructureLibrary, dibujada con RDKit) y el diagrama crece para que no se solapen.
using System;
using System.Collections.Generic;
using Cell.Engine;
using Cell.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Cell.UI
{
    public sealed class PathwayView : VisualElement
    {
        public event Action<ReactionInfo> ReactionSelected;
        public event Action<SpeciesInfo> SpeciesSelected;

        ModelInfo model;
        PathwayInfo pathway;
        Snapshot snap;
        readonly Dictionary<string, Label> nodeLabels = new Dictionary<string, Label>();
        readonly Dictionary<string, Label> nodeValues = new Dictionary<string, Label>();
        readonly Dictionary<string, VisualElement> nodes = new Dictionary<string, VisualElement>();
        readonly List<(ReactionInfo r, List<string> subs, List<string> prods, Label label)> edges = new List<(ReactionInfo, List<string>, List<string>, Label)>();
        readonly VisualElement layer;
        Rect layoutBounds;
        readonly List<Vector2> pts = new List<Vector2>();
        float scaleX = 1, scaleY = 1, offX, offY, lastWidth = -1;
        readonly bool structures;
        readonly float nodeW, nodeH, padX, padY;
        float phase;
        string selectedReaction;

        /// <param name="withStructures">Tarjetas con estructura química en lugar de píldoras con el nombre.</param>
        /// <param name="large">Tarjetas grandes (vista de enfoque sobre la célula).</param>
        public PathwayView(bool withStructures = true, bool large = false)
        {
            structures = withStructures;
            nodeW = !structures ? 116 : large ? 156 : 118;
            nodeH = !structures ? 34 : large ? 136 : 106;
            padX = nodeW * 0.5f + 12;
            padY = nodeH * 0.5f + 10;
            AddToClassList("pathway-view");
            if (structures) AddToClassList("pathway-view-structures");
            if (large) AddToClassList("pathway-view-large");
            style.flexGrow = 1;
            layer = new VisualElement { pickingMode = PickingMode.Ignore };
            layer.style.position = Position.Absolute;
            layer.style.left = 0; layer.style.top = 0; layer.style.right = 0; layer.style.bottom = 0;
            Add(layer);
            generateVisualContent += Draw;
            RegisterCallback<GeometryChangedEvent>(_ => PlaceElements());
        }

        public PathwayInfo Pathway => pathway;

        public void SetPathway(ModelInfo m, PathwayInfo p)
        {
            model = m;
            pathway = p;
            layer.Clear();
            nodes.Clear(); nodeLabels.Clear(); nodeValues.Clear(); edges.Clear();
            selectedReaction = null;
            if (p == null) return;

            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            foreach (var kv in p.Layout)
            {
                minX = Mathf.Min(minX, kv.Value.x); maxX = Mathf.Max(maxX, kv.Value.x);
                minY = Mathf.Min(minY, kv.Value.y); maxY = Mathf.Max(maxY, kv.Value.y);
            }
            layoutBounds = Rect.MinMaxRect(minX, minY, Mathf.Max(maxX, minX + 1e-3f), Mathf.Max(maxY, minY + 1e-3f));
            pts.Clear();
            pts.AddRange(p.Layout.Values);
            lastWidth = -1;

            foreach (var kv in p.Layout)
            {
                int si = m.SpeciesIndex(kv.Key);
                if (si < 0) continue;
                var sp = m.Species[si];
                var node = new VisualElement();
                node.AddToClassList("pw-node");
                node.AddToClassList("pw-comp-" + sp.Compartment);
                node.style.width = nodeW;
                node.style.height = nodeH;
                string formula = StructureLibrary.Formula(sp.Id);
                node.tooltip = $"{sp.Name}\n{(formula != "" ? formula : sp.Formula)}\nCompartimento: {CompName(sp.Compartment)}";
                var tex = structures ? StructureLibrary.Get(sp.Id) : null;
                if (structures)
                {
                    node.AddToClassList("pw-card");
                    var img = new Image { image = tex, scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
                    img.AddToClassList("pw-structure");
                    if (tex == null)
                    {
                        // especie sin estructura (ΔΨ, señales, glucógeno como reserva…): símbolo grande
                        var sym = new Label(string.IsNullOrEmpty(sp.Formula) ? "•" : sp.Formula) { pickingMode = PickingMode.Ignore };
                        sym.AddToClassList("pw-symbol");
                        img.Add(sym);
                    }
                    node.Add(img);
                }
                var name = new Label(ShortName(sp)) { pickingMode = PickingMode.Ignore };
                name.AddToClassList("pw-node-name");
                var val = new Label("") { pickingMode = PickingMode.Ignore };
                val.AddToClassList("pw-node-value");
                node.Add(name); node.Add(val);
                node.RegisterCallback<ClickEvent>(_ => SpeciesSelected?.Invoke(sp));
                layer.Add(node);
                nodes[kv.Key] = node; nodeLabels[kv.Key] = name; nodeValues[kv.Key] = val;
            }

            foreach (var rid in p.Reactions)
            {
                int ri = m.ReactionIndex(rid);
                if (ri < 0) continue;
                var r = m.Reactions[ri];
                var subs = new List<string>(); var prods = new List<string>();
                foreach (var t in r.Substrates) if (p.Layout.ContainsKey(t.Species)) subs.Add(t.Species);
                foreach (var t in r.Products) if (p.Layout.ContainsKey(t.Species)) prods.Add(t.Species);
                if (subs.Count == 0 && prods.Count == 0) continue;
                var lab = new Label(r.Id) { tooltip = $"{r.Name}\n{r.Enzyme}\n{r.Equation}" };
                lab.AddToClassList("pw-enzyme");
                // al conocerse el ancho real de la etiqueta (o cambiar su texto), recolocar
                lab.RegisterCallback<GeometryChangedEvent>(ev => { if (Mathf.Abs(ev.oldRect.width - ev.newRect.width) > 0.5f) PlaceEnzymeLabels(); });
                lab.RegisterCallback<ClickEvent>(_ => { selectedReaction = r.Id; ReactionSelected?.Invoke(r); RefreshSelection(); });
                layer.Add(lab);
                edges.Add((r, subs, prods, lab));
            }
            PlaceElements();
            MarkDirtyRepaint();
        }

        public void SelectReaction(string id) { selectedReaction = id; RefreshSelection(); }

        void RefreshSelection()
        {
            foreach (var e in edges) e.label.EnableInClassList("pw-enzyme-selected", e.r.Id == selectedReaction);
        }

        string CompName(string c) => model != null && model.CompartmentNames.TryGetValue(c, out var n) ? n : c;

        static string ShortName(SpeciesInfo s)
        {
            string n = s.Name;
            int k = n.IndexOf(" (", StringComparison.Ordinal);
            if (k > 0) n = n.Substring(0, k);
            string suffix = s.Compartment == "m" ? " ᵐ" : s.Compartment == "b" ? " ˢ" : "";
            return n + suffix;
        }

        Vector2 ToPanel(Vector2 p)
        {
            return new Vector2(offX + (p.x - layoutBounds.xMin) * scaleX, offY + (p.y - layoutBounds.yMin) * scaleY);
        }

        /// <summary>Escalas horizontal y vertical independientes: el ancho lo fija el panel y la altura
        /// crece lo necesario para que ningún par de tarjetas se superponga (el contenedor se desplaza).</summary>
        void Relayout()
        {
            float width = contentRect.width;
            if (float.IsNaN(width) || width < 50 || pts.Count == 0) return;
            float w = width - 2 * padX;
            float bw = Mathf.Max(layoutBounds.width, 1e-3f), bh = Mathf.Max(layoutBounds.height, 1e-3f);
            float sxMax = w / bw;
            float natural = Mathf.Min(sxMax, (520f - 2 * padY) / bh);     // altura «natural» ≈ 520 px
            float sy = Mathf.Max(natural, NeedY(sxMax));
            float sx = Mathf.Min(sxMax, Mathf.Max(sy, NeedX(sy)));
            sy = Mathf.Max(natural, NeedY(sx));
            scaleX = layoutBounds.width < 1e-3f ? 0 : sx;
            scaleY = layoutBounds.height < 1e-3f ? 0 : sy;
            offX = padX + (w - layoutBounds.width * scaleX) * 0.5f;
            offY = padY;
            float hNeeded = Mathf.Max(300f, layoutBounds.height * scaleY + 2 * padY);
            if (Mathf.Abs(resolvedStyle.height - hNeeded) > 1f) style.height = hNeeded;
            lastWidth = width;
        }

        // escala vertical mínima dado sx: los pares que se solapan en x deben separarse en y
        float NeedY(float sx)
        {
            float need = 0;
            for (int i = 0; i < pts.Count; i++)
            for (int j = i + 1; j < pts.Count; j++)
            {
                float dx = Mathf.Abs(pts[i].x - pts[j].x) * sx, dy = Mathf.Abs(pts[i].y - pts[j].y);
                if (dx >= nodeW + 8 || dy < 1e-4f) continue;
                need = Mathf.Max(need, (nodeH + 10) / dy);
            }
            return need;
        }

        float NeedX(float sy)
        {
            float need = 0;
            for (int i = 0; i < pts.Count; i++)
            for (int j = i + 1; j < pts.Count; j++)
            {
                float dy = Mathf.Abs(pts[i].y - pts[j].y) * sy, dx = Mathf.Abs(pts[i].x - pts[j].x);
                if (dy >= nodeH + 10 || dx < 1e-4f) continue;
                need = Mathf.Max(need, (nodeW + 8) / dx);
            }
            return need;
        }

        Vector2 NodePos(string id) => pathway != null && pathway.Layout.TryGetValue(id, out var p) ? ToPanel(p) : Vector2.zero;

        static Vector2 Centroid(List<string> ids, Func<string, Vector2> pos)
        {
            var c = Vector2.zero;
            foreach (var i in ids) c += pos(i);
            return ids.Count > 0 ? c / ids.Count : c;
        }

        Vector2 Hub(List<string> subs, List<string> prods)
        {
            if (subs.Count == 0) return Centroid(prods, NodePos) + new Vector2(-nodeW * 0.45f, -nodeH * 0.75f);
            if (prods.Count == 0) return Centroid(subs, NodePos) + new Vector2(nodeW * 0.45f, nodeH * 0.75f);
            return (Centroid(subs, NodePos) + Centroid(prods, NodePos)) * 0.5f;
        }

        void PlaceElements()
        {
            if (pathway == null) return;
            if (Mathf.Abs(contentRect.width - lastWidth) > 0.5f) Relayout();
            foreach (var kv in nodes)
            {
                var p = NodePos(kv.Key);
                kv.Value.style.left = p.x - nodeW * 0.5f;
                kv.Value.style.top = p.y - nodeH * 0.5f;
            }
            PlaceEnzymeLabels();
            MarkDirtyRepaint();
        }

        /// <summary>
        /// Coloca cada etiqueta de enzima junto a su flecha sin tapar tarjetas ni otras etiquetas:
        /// prueba el punto medio y luego posiciones desplazadas a lo largo de la flecha y a sus lados.
        /// </summary>
        void PlaceEnzymeLabels()
        {
            var blocked = new List<Rect>();
            foreach (var kv in nodes)
            {
                var c = NodePos(kv.Key);
                blocked.Add(new Rect(c.x - nodeW * 0.5f - 2, c.y - nodeH * 0.5f - 2, nodeW + 4, nodeH + 4));
            }
            float lh = structures && nodeW > 140 ? 17f : 15f;
            foreach (var e in edges)
            {
                float lw = e.label.resolvedStyle.width;
                if (float.IsNaN(lw) || lw < 4) lw = e.label.text.Length * (lh * 0.45f) + 8;
                var hub = Hub(e.subs, e.prods);
                Vector2 dir = Vector2.right;
                float span = 0;
                bool twoSided = e.subs.Count > 0 && e.prods.Count > 0;
                Vector2 a = hub, b = hub;
                if (twoSided)
                {
                    a = Centroid(e.subs, NodePos);
                    b = Centroid(e.prods, NodePos);
                    span = (b - a).magnitude;
                    if (span > 1) dir = (b - a) / span;
                }
                var normal = new Vector2(-dir.y, dir.x);
                Vector2 best = hub + new Vector2(6, -lh * 0.5f);
                bool found = false;
                float[] along = { 0.5f, 0.4f, 0.6f, 0.3f, 0.7f, 0.2f, 0.8f };
                float[] side = { 0f, 1f, -1f, 2f, -2f };
                foreach (var sd in side)
                {
                    foreach (var t in along)
                    {
                        var pt = twoSided ? Vector2.Lerp(a, b, t) : hub + dir * ((t - 0.5f) * 80f);
                        pt += normal * sd * (lh + 4);
                        // etiqueta a la derecha del punto, centrada verticalmente
                        var r = new Rect(pt.x + 6, pt.y - lh * 0.5f, lw, lh);
                        bool clash = false;
                        foreach (var q in blocked) if (q.Overlaps(r)) { clash = true; break; }
                        if (clash) continue;
                        best = r.position;
                        found = true;
                        break;
                    }
                    if (found) break;
                }
                e.label.style.left = best.x;
                e.label.style.top = best.y;
                blocked.Add(new Rect(best.x - 2, best.y - 1, lw + 4, lh + 2));
            }
        }

        /// <summary>Actualiza valores y animación (llamar cada fotograma con la última instantánea).</summary>
        public void UpdateState(Snapshot s, float deltaTime)
        {
            snap = s;
            phase += deltaTime;
            if (pathway == null || s == null) return;
            foreach (var kv in nodeValues)
            {
                int si = model.SpeciesIndex(kv.Key);
                if (si >= 0) kv.Value.text = Format.Conc(s.Concentrations[si]);
            }
            foreach (var e in edges)
            {
                double v = s.Fluxes[e.r.Index];
                double f = s.EnzymeFactors[e.r.Index];
                e.label.text = f < 0.999 ? $"{e.r.Id} ×{f:0.##}" : e.r.Id;
                e.label.EnableInClassList("pw-enzyme-deficient", f < 0.5);
            }
            MarkDirtyRepaint();
        }

        // ------------------------------------------------------------------ dibujo
        public static Color DeltaGColor(double dg)
        {
            if (double.IsNaN(dg)) return new Color(0.75f, 0.75f, 0.8f);
            float x = Mathf.Clamp01((float)(-dg) / 25f);   // 0: equilibrio, 1: ΔG ≤ −25 kJ/mol
            var nearEq = new Color(0.35f, 0.7f, 1f);
            var mid = new Color(0.95f, 0.85f, 0.35f);
            var far = new Color(1f, 0.35f, 0.2f);
            return x < 0.4f ? Color.Lerp(nearEq, mid, x / 0.4f) : Color.Lerp(mid, far, (x - 0.4f) / 0.6f);
        }

        void Draw(MeshGenerationContext ctx)
        {
            if (pathway == null || snap == null) return;
            var p = ctx.painter2D;
            foreach (var e in edges)
            {
                double v = snap.Fluxes[e.r.Index];
                double dg = snap.DeltaG[e.r.Index];
                double rate = Math.Abs(v) * 60.0;                      // µmol/g/min
                float w = 1.2f + 2.2f * Mathf.Clamp((float)Math.Log10(1 + rate * 100), 0, 3);
                var col = DeltaGColor(dg);
                if (rate < 1e-6) col = new Color(0.45f, 0.45f, 0.5f, 0.6f);
                if (e.r.Id == selectedReaction) { w += 2; col = Color.Lerp(col, Color.white, 0.4f); }
                bool forward = v >= 0;
                var hub = Hub(e.subs, e.prods);
                var from = forward ? e.subs : e.prods;
                var to = forward ? e.prods : e.subs;
                float speed = 20f + 25f * Mathf.Clamp((float)Math.Log10(1 + rate * 100), 0, 3);

                foreach (var a in from) Segment(p, Shrink(NodePos(a), hub), hub, w, col, false, speed, rate);
                foreach (var b in to) Segment(p, hub, Shrink(NodePos(b), hub), w, col, true, speed, rate);
                if (from.Count == 0 || to.Count == 0)
                {
                    // reacción con un solo lado en el diagrama (intercambio con cofactores o la sangre)
                    p.fillColor = col;
                    Dot(p, hub, w + 1.5f);
                }
            }
        }

        Vector2 Shrink(Vector2 node, Vector2 toward)
        {
            // las flechas terminan en el borde del nodo (rectángulo nodeW × nodeH)
            var d = toward - node;
            if (d.sqrMagnitude < 1) return node;
            var n = d.normalized;
            float hw = nodeW * 0.5f + 3, hh = nodeH * 0.5f + 3;
            float k = Mathf.Min(Mathf.Abs(n.x) > 1e-4f ? hw / Mathf.Abs(n.x) : float.MaxValue, Mathf.Abs(n.y) > 1e-4f ? hh / Mathf.Abs(n.y) : float.MaxValue);
            return node + n * Mathf.Min(k, d.magnitude * 0.45f);
        }

        void Segment(Painter2D p, Vector2 a, Vector2 b, float w, Color col, bool arrow, float speed, double rate)
        {
            p.strokeColor = col;
            p.lineWidth = w;
            p.lineCap = LineCap.Round;
            p.BeginPath();
            p.MoveTo(a);
            p.LineTo(b);
            p.Stroke();
            var d = b - a;
            float len = d.magnitude;
            if (len < 1) return;
            var u = d / len;
            var n = new Vector2(-u.y, u.x);
            if (arrow)
            {
                float hs = 5f + w * 1.3f;
                p.fillColor = col;
                p.BeginPath();
                p.MoveTo(b);
                p.LineTo(b - u * hs + n * hs * 0.6f);
                p.LineTo(b - u * hs - n * hs * 0.6f);
                p.ClosePath();
                p.Fill();
            }
            if (rate > 1e-6)
            {
                // partículas que recorren la flecha en el sentido del flujo neto
                p.fillColor = new Color(1, 1, 1, 0.85f);
                const float spacing = 26f;
                float off = (phase * speed) % spacing;
                for (float s = off; s < len - 4; s += spacing) Dot(p, a + u * s, Mathf.Max(1.6f, w * 0.45f));
            }
        }

        static void Dot(Painter2D p, Vector2 c, float r)
        {
            p.BeginPath();
            p.MoveTo(c + new Vector2(r, 0));
            p.LineTo(c + new Vector2(0, r));
            p.LineTo(c + new Vector2(-r, 0));
            p.LineTo(c + new Vector2(0, -r));
            p.ClosePath();
            p.Fill();
        }
    }

    /// <summary>Formato numérico en español para la interfaz.</summary>
    public static class Format
    {
        static readonly System.Globalization.CultureInfo Es = MakeCulture();

        static System.Globalization.CultureInfo MakeCulture()
        {
            try { return new System.Globalization.CultureInfo("es-ES"); }
            catch
            {
                var c = (System.Globalization.CultureInfo)System.Globalization.CultureInfo.InvariantCulture.Clone();
                c.NumberFormat.NumberDecimalSeparator = ",";
                c.NumberFormat.NumberGroupSeparator = " ";
                return c;
            }
        }

        public static string Num(double x, int digits = 3)
        {
            if (double.IsNaN(x)) return "—";
            double a = Math.Abs(x);
            if (a != 0 && (a < 1e-3 || a >= 1e5)) return x.ToString("0.##E+0", Es);
            return x.ToString("G" + digits, Es);
        }

        public static string Conc(double mM)
        {
            double a = Math.Abs(mM);
            if (a >= 1 || a == 0) return Num(mM) + " mM";
            if (a >= 1e-3) return Num(mM * 1e3) + " µM";
            return Num(mM * 1e6) + " nM";
        }

        public static string Time(double s)
        {
            var t = TimeSpan.FromSeconds(Math.Max(0, s));
            return t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes:00} min {t.Seconds:00} s" : $"{t.Minutes} min {t.Seconds:00} s";
        }
    }
}

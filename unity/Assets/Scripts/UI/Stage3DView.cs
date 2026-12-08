// Vista 3D de una ruta en la interfaz: muestra la RenderTexture de PathwayStage y pone encima,
// proyectadas desde la escena, las etiquetas de metabolitos (nombre y concentración en vivo),
// enzimas (clicables, con sus vitaminas), cosustratos y coproductos, protones y compartimentos.
// Arrastrar con el botón izquierdo gira, con el derecho o el central desplaza; la rueda acerca.
using System;
using System.Collections.Generic;
using Cell.Engine;
using Cell.Simulation;
using Cell.World;
using UnityEngine;
using UnityEngine.UIElements;

namespace Cell.UI
{
    public sealed class Stage3DView : VisualElement
    {
        public event Action<ReactionInfo, int> ReactionSelected;
        public event Action<GraphNode> NodeSelected;

        readonly PathwayStage stage;
        readonly VisualElement image, overlay;
        readonly List<(VisualElement el, Vector3 local, int prio)> labels = new List<(VisualElement, Vector3, int)>();
        readonly List<Rect> placed = new List<Rect>();
        readonly Dictionary<GraphNode, Label> values = new Dictionary<GraphNode, Label>();
        readonly List<(GraphEdge e, VisualElement el, VisualElement item)> enzymes = new List<(GraphEdge, VisualElement, VisualElement)>();
        readonly ScrollView legend;
        int dragButton = -1;
        Vector2 last;
        string selectedReaction;

        public PathwayStage Stage => stage;

        public Stage3DView(PathwayStage s)
        {
            stage = s;
            AddToClassList("stage-view");
            style.flexGrow = 1;
            image = new VisualElement { pickingMode = PickingMode.Position };
            image.AddToClassList("stage-image");
            image.style.position = Position.Absolute;
            image.style.left = 0; image.style.top = 0; image.style.right = 0; image.style.bottom = 0;
            Add(image);
            overlay = new VisualElement { pickingMode = PickingMode.Ignore };
            overlay.style.position = Position.Absolute;
            overlay.style.left = 0; overlay.style.top = 0; overlay.style.right = 0; overlay.style.bottom = 0;
            overlay.style.overflow = Overflow.Hidden;
            Add(overlay);
            legend = new ScrollView(ScrollViewMode.Vertical);
            legend.AddToClassList("st-legend");
            Add(legend);
            var help = new Label("Arrastrar: girar · botón derecho: desplazar · rueda: acercar hacia el cursor · clic en un número, una enzima de la lista o un metabolito: su ficha") { pickingMode = PickingMode.Ignore };
            help.AddToClassList("stage-help");
            Add(help);

            RegisterCallback<GeometryChangedEvent>(_ => ResizeTexture());
            image.RegisterCallback<PointerDownEvent>(ev => { dragButton = ev.button; last = ev.position; image.CapturePointer(ev.pointerId); });
            image.RegisterCallback<PointerMoveEvent>(ev =>
            {
                if (dragButton < 0) return;
                var d = (Vector2)ev.position - last;
                last = ev.position;
                if (dragButton == 0) stage.Orbit(d.x, d.y); else stage.Pan(d.x, d.y);
            });
            image.RegisterCallback<PointerUpEvent>(ev => { dragButton = -1; image.ReleasePointer(ev.pointerId); });
            RegisterCallback<WheelEvent>(ev =>
            {
                // la rueda acerca hacia el punto bajo el cursor
                float w = contentRect.width, h = contentRect.height;
                var lp = this.WorldToLocal(ev.mousePosition);
                float f = ev.delta.y > 0 ? 1.15f : 0.87f;
                if (w > 1 && h > 1) stage.ZoomAt(new Vector2(lp.x / w, 1f - lp.y / h), f); else stage.Zoom(f);
                ev.StopPropagation();
            });
        }

        void ResizeTexture()
        {
            if (panel == null) return;
            float w = contentRect.width, h = contentRect.height;
            if (float.IsNaN(w) || w < 10 || h < 10) return;
            float k = Screen.width / Mathf.Max(1f, panel.visualTree.layout.width);
            stage.LeftInset = Mathf.Clamp01(306f / w);
            stage.Resize(Mathf.RoundToInt(w * k), Mathf.RoundToInt(h * k));
            image.style.backgroundImage = Background.FromRenderTexture(stage.Texture);
        }

        public void SetPathway(PathwayGraph g)
        {
            stage.Build(g);
            overlay.Clear(); labels.Clear(); values.Clear(); enzymes.Clear(); legend.Clear();
            var lt = new Label("Enzimas y transportadores");
            lt.AddToClassList("st-legend-title");
            legend.Add(lt);
            selectedReaction = null;
            foreach (var (kind, data, world) in stage.Anchors)
            {
                VisualElement el;
                switch (kind)
                {
                    case "node":
                    {
                        var n = (GraphNode)data;
                        el = new VisualElement();
                        el.AddToClassList("st-node");
                        if (n.Virtual) el.AddToClassList("st-node-virtual");
                        var name = new Label(n.Name) { pickingMode = PickingMode.Ignore };
                        name.AddToClassList("st-node-name");
                        el.Add(name);
                        var v = new Label(n.Virtual ? "intermediario" : "") { pickingMode = PickingMode.Ignore };
                        v.AddToClassList("st-node-value");
                        el.Add(v);
                        if (!n.Virtual) values[n] = v;
                        if (n.OtherPathways.Count > 0)
                            el.tooltip = "También en: " + string.Join(", ", n.OtherNames);
                        el.RegisterCallback<ClickEvent>(_ => NodeSelected?.Invoke(n));
                        break;
                    }
                    case "enzyme":
                    {
                        // insignia numerada sobre la proteína + entrada en la leyenda lateral
                        var e = (GraphEdge)data;
                        int num = enzymes.Count + 1;
                        el = new Label(num.ToString());
                        el.AddToClassList("st-badge");
                        if (e.Membrane) el.AddToClassList("st-badge-membrane");
                        el.tooltip = e.Label + "\n" + Format.Ui(e.Equation);
                        el.RegisterCallback<ClickEvent>(_ => Select(e));
                        var item = new VisualElement();
                        item.AddToClassList("st-legend-item");
                        var n = new Label(num.ToString());
                        n.AddToClassList("st-badge");
                        if (e.Membrane) n.AddToClassList("st-badge-membrane");
                        item.Add(n);
                        var col = new VisualElement();
                        col.style.flexShrink = 1;
                        var t = new Label(e.Label);
                        t.AddToClassList("st-legend-name");
                        col.Add(t);
                        string side = e.SideText();
                        string extra = (e.Vitamins.Count > 0 ? string.Join(" · ", e.Vitamins) : "") + (e.Protons != 0 ? $"{(e.Vitamins.Count > 0 ? " · " : "")}{Math.Abs(e.Protons)} H⁺ {(e.Protons > 0 ? "↑" : "↓")}" : "");
                        if (side.Length > 0) { var sl = new Label(Format.Ui(side)); sl.AddToClassList("st-legend-side"); col.Add(sl); }
                        if (extra.Length > 0) { var vl = new Label(extra); vl.AddToClassList("st-legend-vit"); col.Add(vl); }
                        item.Add(col);
                        item.tooltip = Format.Ui(e.Equation);
                        item.RegisterCallback<ClickEvent>(_ => Select(e));
                        legend.Add(item);
                        enzymes.Add((e, el, item));
                        break;
                    }
                    default:
                    {
                        var l = new Label(Format.Ui((string)data)) { pickingMode = PickingMode.Ignore };
                        l.AddToClassList("st-" + kind);
                        el = l;
                        break;
                    }
                }
                el.style.position = Position.Absolute;
                el.style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
                overlay.Add(el);
                labels.Add((el, world, Priority(kind)));
            }
            labels.Sort((x, y) => x.prio.CompareTo(y.prio));
        }

        static int Priority(string kind) => kind switch { "node" => 0, "enzyme" => 1, "protons" => 2, "side-in" => 3, "side-out" => 3, "loop" => 3, _ => 4 };

        static readonly float[] Offsets = { 0f, 1f, -1f, 2f, -2f, 3f, -3f };

        public void SelectReaction(string id) { selectedReaction = id; Refresh(); }

        /// <summary>Acerca la cámara al metabolito con ese id base y resalta su etiqueta unos segundos.</summary>
        public void FocusNode(string baseId)
        {
            foreach (var (kind, data, local) in stage.Anchors)
            {
                if (kind != "node" || ((GraphNode)data).BaseId != baseId) continue;
                stage.FocusOn(stage.transform.TransformPoint(local), 16f);
                foreach (var (el, _, _) in labels) el.RemoveFromClassList("st-node-goal");
                foreach (var (el, l, prio) in labels)
                    if (prio == 0 && l == local) { el.AddToClassList("st-node-goal"); var e = el; el.schedule.Execute(() => e.RemoveFromClassList("st-node-goal")).ExecuteLater(7000); }
                return;
            }
        }

        void Select(GraphEdge e)
        {
            selectedReaction = e.Reaction.Id;
            ReactionSelected?.Invoke(e.Reaction, e.Step);
            Refresh();
        }

        void Refresh()
        {
            foreach (var (e, el, item) in enzymes)
            {
                el.EnableInClassList("st-badge-selected", e.Reaction.Id == selectedReaction);
                item.EnableInClassList("st-legend-selected", e.Reaction.Id == selectedReaction);
            }
        }

        public void UpdateState(Snapshot s, float dt)
        {
            stage.UpdateState(s, dt);
            if (s == null) return;
            foreach (var kv in values) kv.Value.text = Format.Conc(s.Concentrations[kv.Key.SpeciesIndex]);
            foreach (var (e, el, item) in enzymes)
            {
                bool def = s.EnzymeFactors[e.Reaction.Index] < 0.5;
                el.EnableInClassList("st-badge-deficient", def);
                item.EnableInClassList("st-legend-deficient", def);
            }
            float w = contentRect.width, h = contentRect.height;
            if (float.IsNaN(w) || stage.Cam == null) return;
            var cam = stage.Cam;
            // las etiquetas se colocan por prioridad (metabolitos, enzimas, protones, cosustratos,
            // compartimentos); si una choca con otra ya colocada se desplaza en vertical y, si no
            // cabe, las de baja prioridad se ocultan
            placed.Clear();
            foreach (var (el, local, prio) in labels)
            {
                var vp = cam.WorldToViewportPoint(stage.transform.TransformPoint(local));
                bool visible = vp.z > 0 && vp.x > -0.05f && vp.x < 1.05f && vp.y > -0.05f && vp.y < 1.05f;
                if (!visible) { el.style.visibility = Visibility.Hidden; continue; }
                float x = vp.x * w, y = (1 - vp.y) * h;
                float ew = el.resolvedStyle.width, eh = el.resolvedStyle.height;
                if (!float.IsNaN(ew) && ew > 0 && eh > 0)
                {
                    bool ok = false;
                    float bestY = y;
                    foreach (float k in Offsets)
                    {
                        var r = new Rect(x - ew * 0.5f, y + k * (eh + 2) - eh * 0.5f, ew, eh);
                        bool hit = false;
                        foreach (var q in placed) if (q.Overlaps(r)) { hit = true; break; }
                        if (!hit) { ok = true; bestY = r.center.y; placed.Add(r); break; }
                        if (prio == 0 && Math.Abs(k) > 1.5f) break;   // los metabolitos no se alejan de su tarjeta
                    }
                    if (!ok && prio >= 2) { el.style.visibility = Visibility.Hidden; continue; }
                    if (!ok) placed.Add(new Rect(x - ew * 0.5f, y - eh * 0.5f, ew, eh));
                    y = bestY;
                }
                el.style.visibility = Visibility.Visible;
                el.style.left = x;
                el.style.top = y;
            }
        }
    }
}

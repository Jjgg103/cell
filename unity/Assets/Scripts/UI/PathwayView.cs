// Diagrama 2D interactivo de una ruta metabólica (UI Toolkit + Painter2D).
//  · Fondo: compartimentos en franjas horizontales (sangre arriba, citosol, espacio intermembrana,
//    membrana interna, matriz abajo) y membranas dibujadas como bicapas.
//  · Nodos: tarjetas con la estructura química, el nombre y la concentración en vivo. Los
//    intermediarios agrupados por el motor (sin concentración propia) llevan otro borde. «↔ n»
//    indica en cuántas otras rutas aparece el metabolito (conexiones entre rutas).
//  · Aristas: una por reacción o por paso enzimático. Grosor ∝ log|flujo|, color = ΔG, puntos que
//    avanzan en el sentido del flujo neto. Junto a cada una: la enzima (con sus vitaminas) y los
//    cosustratos → coproductos (ATP → ADP, NAD⁺ → NADH, CO₂…). Las proteínas de membrana se dibujan
//    sobre la membrana y las bombas de protones con una flecha «n H⁺».
//  · Escala: se ajusta al ancho; la rueda (Ctrl + rueda en el panel lateral) acerca hacia el punto
//    bajo el cursor y arrastrar desplaza.
//  · Enlaces entre rutas: bajo los productos finales «continúa en …» y bajo los sustratos iniciales
//    «procede de …»; la insignia «↔ n» abre la lista de rutas que comparten el metabolito. Al pulsar
//    uno se abre esa ruta con el mismo compuesto resaltado (CellUI.NavigateTo).
using System;
using System.Collections.Generic;
using System.Linq;
using Cell.Engine;
using Cell.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Cell.UI
{
    public sealed class PathwayView : VisualElement
    {
        public event Action<ReactionInfo, int> ReactionSelected;
        public event Action<GraphNode> NodeSelected;
        /// <summary>Clic en un enlace a otra ruta: (id de la ruta, nodo de partida).</summary>
        public event Action<string, GraphNode> LinkSelected;

        // geometría a escala 1 (luego se escala todo el lienzo)
        const float NodeW = 156, NodeH = 136, UX = 250, UY = 205, PadX = 120, PadY = 70;

        ModelInfo model;
        PathwayGraph graph;
        Snapshot snap;
        readonly VisualElement canvas;
        readonly Dictionary<GraphNode, VisualElement> nodeEls = new Dictionary<GraphNode, VisualElement>();
        readonly Dictionary<GraphNode, Label> nodeValues = new Dictionary<GraphNode, Label>();
        readonly List<(GraphEdge e, VisualElement label, Label side, Label protons)> edgeEls = new List<(GraphEdge, VisualElement, Label, Label)>();
        readonly List<(VisualElement el, BandInfo band)> bandLabels = new List<(VisualElement, BandInfo)>();
        readonly List<Label> loopLabels = new List<Label>();
        readonly Dictionary<GraphNode, VisualElement> linkEls = new Dictionary<GraphNode, VisualElement>();
        VisualElement linkMenu;
        GraphNode goal;            // compuesto resaltado al llegar desde otra ruta
        float goalUntil;
        float minX, minY, contentW, contentH;
        float scale = 1, zoom = 1, panX, panY;
        float phase;
        readonly float minFit;
        string selectedReaction;
        int selectedStep = -1;
        bool dragging;
        Vector2 dragStart;
        Vector2 dragPan0;

        /// <summary>
        /// Vista con alto propio (presentación): el diagrama se desplaza dentro de ella en los dos ejes
        /// y la rueda acerca sin Ctrl. Si es false, el alto sigue al diagrama y desplaza el panel que lo contiene.
        /// </summary>
        public bool Viewport
        {
            get => viewport;
            set
            {
                viewport = value;
                if (value) { style.flexGrow = 1; style.height = StyleKeyword.Null; }
                else style.flexGrow = StyleKeyword.Null;
                Rescale();
            }
        }
        bool viewport;

        /// <param name="large">Vista de presentación (ancho mayor: admite más escala).</param>
        public PathwayView(bool large = false)
        {
            minFit = large ? 0.42f : 0.5f;
            AddToClassList("pathway-view");
            if (large) AddToClassList("pathway-view-large");
            style.overflow = Overflow.Hidden;
            canvas = new VisualElement { pickingMode = PickingMode.Position };
            canvas.AddToClassList("pw-canvas");
            canvas.style.position = Position.Absolute;
            canvas.style.left = 0; canvas.style.top = 0;
            canvas.style.transformOrigin = new TransformOrigin(0, 0);
            canvas.generateVisualContent += Draw;
            Add(canvas);
            RegisterCallback<GeometryChangedEvent>(_ => Rescale());
            RegisterCallback<WheelEvent>(OnWheel, TrickleDown.TrickleDown);
            canvas.RegisterCallback<PointerDownEvent>(OnPointerDown);
            canvas.RegisterCallback<PointerMoveEvent>(OnPointerMove);
            canvas.RegisterCallback<PointerUpEvent>(OnPointerUp);
        }

        public PathwayInfo Pathway => graph?.Pathway;
        public PathwayGraph Graph => graph;
        public float Zoom => zoom;
        /// <summary>Tamaño natural del diagrama (escala 1) en píxeles de la interfaz.</summary>
        public Vector2 ContentSize => new Vector2(contentW, contentH);

        // ------------------------------------------------------------------ construcción
        public void SetPathway(ModelInfo m, PathwayInfo p)
        {
            model = m;
            canvas.Clear();
            nodeEls.Clear(); nodeValues.Clear(); edgeEls.Clear(); bandLabels.Clear(); loopLabels.Clear(); linkEls.Clear();
            linkMenu = null; goal = null;
            selectedReaction = null; selectedStep = -1; panX = 0; panY = 0;
            if (p == null) { graph = null; return; }
            if (graph?.Pathway != p) zoom = 1f;   // otra ruta: se empieza con la escala de ajuste
            graph = PathwayGraph.Build(m, p);

            var b = graph.Bounds;
            minX = b.xMin; minY = b.yMin;
            contentW = (b.width) * UX + 2 * PadX + NodeW;
            contentH = (b.height) * UY + 2 * PadY + NodeH;
            canvas.style.width = contentW;
            canvas.style.height = contentH;

            foreach (var band in graph.Bands)
            {
                var l = new Label(band.Name.ToUpperInvariant()) { pickingMode = PickingMode.Ignore };
                l.AddToClassList("pw-band-label");
                l.AddToClassList("pw-band-" + band.Id);
                canvas.Add(l);
                bandLabels.Add((l, band));
            }

            foreach (var n in graph.Nodes.Values) canvas.Add(MakeNode(n));
            foreach (var n in graph.Nodes.Values)
            {
                var l = MakeLinks(n);
                if (l != null) { canvas.Add(l); linkEls[n] = l; }
            }

            foreach (var e in graph.Edges)
            {
                var lab = MakeEnzymeLabel(e);
                canvas.Add(lab);
                Label side = null, prot = null;
                string st = e.SideText();
                if (st.Length > 0)
                {
                    side = new Label(Format.Ui(st)) { pickingMode = PickingMode.Ignore };
                    side.AddToClassList("pw-side");
                    canvas.Add(side);
                }
                if (e.Protons != 0)
                {
                    prot = new Label($"{Math.Abs(e.Protons)} H⁺") { pickingMode = PickingMode.Ignore };
                    prot.AddToClassList("pw-protons");
                    canvas.Add(prot);
                }
                edgeEls.Add((e, lab, side, prot));
            }

            foreach (var lp in graph.Loops)
            {
                var l = new Label(lp.loop.Label) { pickingMode = PickingMode.Ignore };
                l.AddToClassList("pw-loop-label");
                canvas.Add(l);
                loopLabels.Add(l);
            }

            PlaceAll();
            Rescale();
            canvas.MarkDirtyRepaint();
        }

        VisualElement MakeNode(GraphNode n)
        {
            var node = new VisualElement();
            node.AddToClassList("pw-node");
            node.AddToClassList("pw-card");
            node.AddToClassList("pw-comp-" + n.Compartment);
            if (n.Virtual) node.AddToClassList("pw-node-virtual");
            node.style.width = NodeW;
            node.style.height = NodeH;
            string formula = n.Species != null ? StructureLibrary.Formula(n.Species) : StructureLibrary.Formula(n.Id);
            node.tooltip = $"{n.Name}\n{(formula != "" ? formula : n.Formula)}\n{CompName(n.Compartment)}" +
                           (n.Virtual ? "\nIntermediario: el motor agrupa este paso (sin concentración propia)" : "") +
                           (n.OtherPathways.Count > 0 ? "\nTambién en: " + string.Join(", ", n.OtherPathways.Select(PathwayName)) : "");
            var tex = StructureLibrary.Get(n.Species ?? n.Id);
            var img = new Image { image = tex, scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
            img.AddToClassList("pw-structure");
            if (tex == null)
            {
                var sym = new Label(string.IsNullOrEmpty(n.Formula) ? "•" : n.Formula) { pickingMode = PickingMode.Ignore };
                sym.AddToClassList("pw-symbol");
                img.Add(sym);
            }
            node.Add(img);
            var name = new Label(ShortName(n)) { pickingMode = PickingMode.Ignore };
            name.AddToClassList("pw-node-name");
            var val = new Label(n.Virtual ? "intermediario" : "") { pickingMode = PickingMode.Ignore };
            val.AddToClassList("pw-node-value");
            node.Add(name); node.Add(val);
            if (n.OtherPathways.Count > 0)
            {
                var badge = new Label("↔ " + n.OtherPathways.Count) { tooltip = "Rutas que comparten este metabolito: clic para ir a una de ellas" };
                badge.AddToClassList("pw-link-badge");
                badge.RegisterCallback<ClickEvent>(ev => { if (!dragMoved) ToggleLinkMenu(n); ev.StopPropagation(); });
                node.Add(badge);
            }
            node.RegisterCallback<ClickEvent>(ev => { if (!dragMoved) NodeSelected?.Invoke(n); ev.StopPropagation(); });
            nodeEls[n] = node;
            if (!n.Virtual) nodeValues[n] = val;
            return node;
        }

        const float LinkW = NodeW + 44;

        /// <summary>
        /// Enlaces explícitos bajo un producto final («continúa en …») o un sustrato inicial
        /// («procede de …»): hasta dos rutas y «+n» para ver las demás.
        /// </summary>
        VisualElement MakeLinks(GraphNode n)
        {
            if (n.OtherPathways.Count == 0) return null;
            // productos que siguen en otra ruta (o productos finales) y sustratos iniciales
            bool outgoing = n.Continues.Count > 0 && !n.Source || n.Sink;
            bool incoming = !outgoing && n.Source;
            if (!outgoing && !incoming) return null;
            var list = outgoing ? n.Continues : n.Origins;
            if (list.Count == 0) list = n.OtherPathways;
            var box = new VisualElement();
            box.AddToClassList("pw-links");
            box.AddToClassList(outgoing ? "pw-links-out" : "pw-links-in");
            box.style.width = LinkW;
            var head = new Label(outgoing ? "continúa en ▸" : "◂ procede de") { pickingMode = PickingMode.Ignore };
            head.AddToClassList("pw-links-head");
            box.Add(head);
            int shown = Math.Min(2, list.Count);
            for (int i = 0; i < shown; i++)
            {
                string pid = list[i];
                box.Add(LinkButton(n, pid, PathwayName(pid)));
            }
            if (n.OtherPathways.Count > shown)
            {
                var more = new Label($"+{n.OtherPathways.Count - shown} rutas más…") { tooltip = "Ver todas las rutas conectadas" };
                more.AddToClassList("pw-link-more");
                more.RegisterCallback<ClickEvent>(ev => { if (!dragMoved) ToggleLinkMenu(n); ev.StopPropagation(); });
                box.Add(more);
            }
            return box;
        }

        Label LinkButton(GraphNode n, string pid, string name)
        {
            var b = new Label(name) { tooltip = $"Abrir «{name}» y localizar {n.Name} en ella" };
            b.AddToClassList("pw-link");
            var q = model?.Pathway(pid);
            if (q != null) b.style.borderLeftColor = q.Color;
            b.RegisterCallback<ClickEvent>(ev =>
            {
                if (dragMoved) return;
                CloseLinkMenu();
                LinkSelected?.Invoke(pid, n);
                ev.StopPropagation();
            });
            return b;
        }

        /// <summary>Lista desplegable con todas las rutas que comparten el metabolito.</summary>
        void ToggleLinkMenu(GraphNode n)
        {
            bool same = linkMenu != null && (GraphNode)linkMenu.userData == n;
            CloseLinkMenu();
            if (same) return;
            linkMenu = new VisualElement { userData = n };
            linkMenu.AddToClassList("pw-menu");
            var t = new Label($"{ShortName(n)} también participa en:") { pickingMode = PickingMode.Ignore };
            t.AddToClassList("pw-links-head");
            linkMenu.Add(t);
            for (int i = 0; i < n.OtherPathways.Count; i++) linkMenu.Add(LinkButton(n, n.OtherPathways[i], n.OtherNames[i]));
            var p = NodePos(n);
            linkMenu.style.left = p.x + NodeW * 0.5f - 8;
            linkMenu.style.top = p.y - NodeH * 0.5f;
            linkMenu.RegisterCallback<ClickEvent>(ev => ev.StopPropagation());
            canvas.Add(linkMenu);
        }

        void CloseLinkMenu()
        {
            linkMenu?.RemoveFromHierarchy();
            linkMenu = null;
        }

        VisualElement MakeEnzymeLabel(GraphEdge e)
        {
            var box = new VisualElement();
            box.AddToClassList("pw-enzyme");
            if (e.Membrane) box.AddToClassList("pw-enzyme-membrane");
            var t = new Label(e.Label) { pickingMode = PickingMode.Ignore };
            t.AddToClassList("pw-enzyme-name");
            box.Add(t);
            if (e.Vitamins.Count > 0)
            {
                var row = new VisualElement { pickingMode = PickingMode.Ignore };
                row.AddToClassList("pw-vit-row");
                foreach (var v in e.Vitamins)
                {
                    var c = new Label(VitShort(v)) { pickingMode = PickingMode.Ignore, tooltip = v };
                    c.AddToClassList("pw-vit");
                    row.Add(c);
                }
                box.Add(row);
            }
            box.tooltip = $"{e.Label}{(string.IsNullOrEmpty(e.Ec) ? "" : " · EC " + e.Ec)}\n{Format.Ui(e.Equation)}" +
                          (e.Cofactors.Count > 0 ? "\nCofactores: " + string.Join(", ", e.Cofactors) : "") +
                          (e.Vitamins.Count > 0 ? "\nVitaminas: " + string.Join(", ", e.Vitamins) : "") +
                          "\nClic: ficha de la enzima (cinética, regulación, deficiencia)";
            box.RegisterCallback<ClickEvent>(ev =>
            {
                if (dragMoved) return;
                selectedReaction = e.Reaction.Id; selectedStep = e.Step;
                ReactionSelected?.Invoke(e.Reaction, e.Step);
                RefreshSelection();
                ev.StopPropagation();
            });
            box.RegisterCallback<GeometryChangedEvent>(ev => { if (Mathf.Abs(ev.oldRect.width - ev.newRect.width) > 0.5f || Mathf.Abs(ev.oldRect.height - ev.newRect.height) > 0.5f) PlaceLabels(); });
            return box;
        }

        /// <summary>«B7 (biotina)» → «B7»; «ácido lipoico» → «lipoato».</summary>
        static string VitShort(string v)
        {
            if (v.StartsWith("B") || v.StartsWith("C"))
            {
                int k = v.IndexOf(' ');
                return k > 0 ? v.Substring(0, k) : v;
            }
            return v.Contains("lipo") ? "lipoato" : v;
        }

        string PathwayName(string id) => model?.Pathway(id)?.Name ?? id;
        string CompName(string c) => Engine.Didactic.BandNames.TryGetValue(c, out var n) ? n : model != null && model.CompartmentNames.TryGetValue(c, out var m) ? m : c;

        static string ShortName(GraphNode n)
        {
            string s = n.Name;
            int k = s.IndexOf(" (", StringComparison.Ordinal);
            if (k > 0 && !n.Virtual) s = s.Substring(0, k);
            return s;
        }

        public void SelectReaction(string id, int step = -1) { selectedReaction = id; selectedStep = step; RefreshSelection(); }

        /// <summary>Tarjeta de un nodo (para desplazar el panel hasta ella).</summary>
        public VisualElement NodeElement(GraphNode n) => n != null && nodeEls.TryGetValue(n, out var el) ? el : null;

        /// <summary>
        /// Resalta durante unos segundos el compuesto con ese id base y, si la vista tiene alto propio,
        /// lo centra (acercando si el diagrama está muy reducido). Devuelve el nodo o null.
        /// </summary>
        public GraphNode HighlightNode(string baseId)
        {
            if (goal != null && nodeEls.TryGetValue(goal, out var old)) old.RemoveFromClassList("pw-node-goal");
            goal = graph?.FindNode(baseId);
            if (goal == null) return null;
            goalUntil = Time.realtimeSinceStartup + 7f;
            nodeEls[goal].AddToClassList("pw-node-goal");
            var target = goal;
            schedule.Execute(() => CenterOn(target)).ExecuteLater(40);
            return goal;
        }

        void CenterOn(GraphNode n)
        {
            if (n == null || graph == null || n != goal) return;
            float w = contentRect.width, h = viewport ? contentRect.height : 0;
            if (float.IsNaN(w) || w < 50) return;
            if (viewport && scale < 0.7f) { zoom = Mathf.Clamp(zoom * 0.8f / scale, 0.4f, 3f); Rescale(); }
            var c = NodePos(n);
            panX = w * 0.5f - c.x * scale;
            if (viewport) panY = h * 0.5f - c.y * scale;
            ClampPan();
        }

        void RefreshSelection()
        {
            foreach (var x in edgeEls)
                x.label.EnableInClassList("pw-enzyme-selected", x.e.Reaction.Id == selectedReaction && (selectedStep < 0 || x.e.Step == selectedStep || x.e.Step < 0));
        }

        // ------------------------------------------------------------------ geometría
        public Vector2 ToCanvas(Vector2 grid) => new Vector2(PadX + NodeW * 0.5f + (grid.x - minX) * UX, PadY + NodeH * 0.5f + (grid.y - minY) * UY);
        float RowY(float gridY) => PadY + NodeH * 0.5f + (gridY - minY) * UY;
        Vector2 NodePos(GraphNode n) => ToCanvas(n.Pos);
        Vector2 HubPos(GraphEdge e) => ToCanvas(graph.Hub(e));

        float fitHeight;
        /// <summary>Alto disponible (vista de presentación): con zoom 1 el diagrama entero cabe en pantalla.</summary>
        public float FitHeight
        {
            get => fitHeight;
            set { if (Mathf.Abs(fitHeight - value) < 1f) return; fitHeight = value; Rescale(); }
        }

        bool fitAll;
        /// <summary>true: el diagrama entero cabe en el alto disponible; false: ocupa el ancho (legible, con desplazamiento).</summary>
        public bool FitAll { get => fitAll; set { fitAll = value; Rescale(); } }

        public void SetZoom(float z)
        {
            // botones + / −: acerca hacia el centro de lo que se ve
            var r = contentRect;
            if (float.IsNaN(r.width) || r.width < 50) { zoom = Mathf.Clamp(z, 0.4f, 3f); Rescale(); return; }
            ZoomAround(z, new Vector2(r.width * 0.5f, viewport ? r.height * 0.5f : 0));
        }

        /// <summary>Cambia el zoom dejando fijo el punto del diagrama que está en <paramref name="at"/> (coordenadas de la vista).</summary>
        void ZoomAround(float z, Vector2 at)
        {
            if (graph == null) return;
            var c = (at - new Vector2(panX, panY)) / scale;       // punto del diagrama (escala 1)
            float old = scale;
            zoom = Mathf.Clamp(z, 0.4f, 3f);
            Rescale();
            panX = at.x - c.x * scale;
            if (viewport) panY = at.y - c.y * scale;
            ClampPan();
            if (!viewport && Mathf.Abs(scale - old) > 1e-4f)
            {
                // el alto de la vista cambia: el panel que la contiene se desplaza para dejar fijo el punto
                var sv = GetFirstAncestorOfType<ScrollView>();
                float dy = c.y * (scale - old);
                if (sv != null) schedule.Execute(() => sv.scrollOffset = new Vector2(sv.scrollOffset.x, sv.scrollOffset.y + dy)).ExecuteLater(30);
            }
        }

        void Rescale()
        {
            if (graph == null) return;
            float w = contentRect.width;
            if (float.IsNaN(w) || w < 50) return;
            float fit = Mathf.Clamp(w / contentW, minFit, 1.1f);
            float hAvail = viewport ? contentRect.height : fitHeight;
            if (FitAll && hAvail > 50) fit = Mathf.Clamp(Mathf.Min(w / contentW, (hAvail - 4) / contentH), 0.2f, 1.6f);
            scale = fit * zoom;
            canvas.style.scale = new Scale(new Vector3(scale, scale, 1));
            if (!viewport)
            {
                float h = contentH * scale;
                if (Mathf.Abs(resolvedStyle.height - h) > 1f) style.height = h;
            }
            ClampPan();
        }

        void ClampPan()
        {
            float w = contentRect.width;
            if (float.IsNaN(w)) return;
            float extra = contentW * scale - w;
            panX = extra > 0 ? Mathf.Clamp(panX, -extra, 0) : (w - contentW * scale) * 0.5f;
            if (viewport)
            {
                float h = contentRect.height;
                float extraY = contentH * scale - h;
                panY = float.IsNaN(h) ? 0 : extraY > 0 ? Mathf.Clamp(panY, -extraY, 0) : extraY * -0.5f;
            }
            else panY = 0;
            canvas.style.left = panX;
            canvas.style.top = panY;
        }

        void PlaceAll()
        {
            foreach (var kv in nodeEls)
            {
                var p = NodePos(kv.Key);
                kv.Value.style.left = p.x - NodeW * 0.5f;
                kv.Value.style.top = p.y - NodeH * 0.5f;
            }
            foreach (var kv in linkEls)
            {
                var p = NodePos(kv.Key);
                kv.Value.style.left = p.x - LinkW * 0.5f;
                kv.Value.style.top = p.y + NodeH * 0.5f + 3;
            }
            foreach (var (el, band) in bandLabels)
            {
                el.style.left = 10;
                el.style.top = RowY(band.Y0) + 4;
            }
            PlaceLabels();
        }

        /// <summary>
        /// Coloca la etiqueta de cada enzima y la de sus cosustratos junto al centro de la arista, sin
        /// tapar tarjetas ni otras etiquetas: prueba posiciones a ambos lados y a lo largo de la flecha.
        /// </summary>
        void PlaceLabels()
        {
            if (graph == null) return;
            var blocked = new List<Rect>();
            foreach (var n in nodeEls.Keys)
            {
                var c = NodePos(n);
                blocked.Add(new Rect(c.x - NodeW * 0.5f - 3, c.y - NodeH * 0.5f - 3, NodeW + 6, NodeH + 6));
            }
            foreach (var kv in linkEls)
            {
                var c = NodePos(kv.Key);
                int rows = kv.Value.childCount;
                blocked.Add(new Rect(c.x - LinkW * 0.5f - 2, c.y + NodeH * 0.5f, LinkW + 4, 8 + rows * 19));
            }
            foreach (var x in edgeEls)
                if (x.e.Membrane && x.e.FixedHub.HasValue)
                {
                    var h = HubPos(x.e);
                    blocked.Add(new Rect(h.x - 34, h.y - 50, 68, 100));
                }

            Vector2 Size(VisualElement el, float fallbackW, float fallbackH)
            {
                float w = el.resolvedStyle.width, h = el.resolvedStyle.height;
                if (float.IsNaN(w) || w < 4) w = fallbackW;
                if (float.IsNaN(h) || h < 4) h = fallbackH;
                return new Vector2(w, h);
            }

            Vector2 Place(VisualElement el, Vector2 hub, Vector2 dir, Vector2 normal, float prefSide, Vector2 size)
            {
                float[] along = { 0f, -0.25f, 0.25f, -0.5f, 0.5f, -0.8f, 0.8f };
                float[] side = { 1f, 1.6f, 2.4f, -1f, -1.6f, -2.4f, 3.4f, -3.4f };
                foreach (var sd in side)
                    foreach (var t in along)
                    {
                        var c = hub + dir * (t * 70f) + normal * (sd * prefSide) * (Mathf.Abs(normal.x) > 0.7f ? size.x * 0.5f + 14 : size.y * 0.5f + 12);
                        var r = new Rect(c.x - size.x * 0.5f, c.y - size.y * 0.5f, size.x, size.y);
                        bool clash = false;
                        foreach (var q in blocked) if (q.Overlaps(r)) { clash = true; break; }
                        if (clash) continue;
                        blocked.Add(new Rect(r.x - 3, r.y - 2, r.width + 6, r.height + 4));
                        return r.position;
                    }
                var f = hub + normal * prefSide * 30 - size * 0.5f;
                blocked.Add(new Rect(f, size));
                return f;
            }

            foreach (var x in edgeEls)
            {
                var e = x.e;
                var hub = HubPos(e);
                Vector2 dir = Vector2.right;
                if (e.From.Count > 0 && e.To.Count > 0)
                {
                    var a = Vector2.zero; foreach (var n in e.From) a += NodePos(n); a /= e.From.Count;
                    var b = Vector2.zero; foreach (var n in e.To) b += NodePos(n); b /= e.To.Count;
                    if ((b - a).sqrMagnitude > 1) dir = (b - a).normalized;
                }
                var normal = new Vector2(-dir.y, dir.x);
                if (normal.x < 0 || Mathf.Abs(normal.x) < 0.2f && normal.y < 0) normal = -normal;   // la enzima, a la derecha o abajo
                var size = Size(x.label, Mathf.Min(190, e.Label.Length * 7.2f + 14), 22);
                var pos = Place(x.label, hub, dir, normal, 1f, size);
                x.label.style.left = pos.x; x.label.style.top = pos.y;
                if (x.side != null)
                {
                    var ss = Size(x.side, Mathf.Min(220, x.side.text.Length * 6.4f + 12), 18);
                    var sp = Place(x.side, hub, dir, normal, -1f, ss);
                    x.side.style.left = sp.x; x.side.style.top = sp.y;
                }
                if (x.protons != null)
                {
                    x.protons.style.left = hub.x + 46;
                    x.protons.style.top = hub.y - (e.Protons > 0 ? 62 : -46);
                }
            }
            for (int i = 0; i < graph.Loops.Count && i < loopLabels.Count; i++)
            {
                var (a, b, _, _) = graph.Loops[i];
                var mid = (NodePos(a) + NodePos(b)) * 0.5f;
                var outward = graph.Center.HasValue ? (mid - ToCanvas(graph.Center.Value)).normalized : Vector2.left;
                var p = mid + outward * 90;
                loopLabels[i].style.left = p.x - 80;
                loopLabels[i].style.top = p.y - 14;
            }
            canvas.MarkDirtyRepaint();
        }

        // ------------------------------------------------------------------ interacción
        bool dragMoved;

        void OnWheel(WheelEvent ev)
        {
            bool ctrl = ev.ctrlKey || ev.commandKey;
            if (viewport && ev.shiftKey)
            {
                // Mayús + rueda: desplazamiento vertical
                panY -= ev.delta.y * 30f;
                ClampPan();
                ev.StopPropagation();
                return;
            }
            if (!viewport && !ctrl) return;      // panel lateral sin Ctrl: desplaza el panel
            ZoomAround(zoom * (ev.delta.y > 0 ? 0.85f : 1.18f), this.WorldToLocal(ev.mousePosition));
            ev.StopPropagation();
        }

        void OnPointerDown(PointerDownEvent ev)
        {
            if (ev.button != 0 || ev.target != canvas) return;   // se arrastra desde el fondo
            CloseLinkMenu();
            dragging = true; dragMoved = false;
            dragStart = ev.position; dragPan0 = new Vector2(panX, panY);
            canvas.CapturePointer(ev.pointerId);
        }

        void OnPointerMove(PointerMoveEvent ev)
        {
            if (!dragging) return;
            var d = (Vector2)ev.position - dragStart;
            if (d.magnitude > 4) dragMoved = true;
            panX = dragPan0.x + d.x;
            if (viewport) panY = dragPan0.y + d.y;
            ClampPan();
        }

        void OnPointerUp(PointerUpEvent ev)
        {
            dragging = false;
            canvas.ReleasePointer(ev.pointerId);
            canvas.schedule.Execute(() => dragMoved = false).ExecuteLater(30);
        }

        // ------------------------------------------------------------------ estado
        /// <summary>Actualiza valores y animación (llamar cada fotograma con la última instantánea).</summary>
        public void UpdateState(Snapshot s, float deltaTime)
        {
            snap = s;
            phase += deltaTime;
            if (graph == null || s == null) return;
            foreach (var kv in nodeValues) kv.Value.text = Format.Conc(s.Concentrations[kv.Key.SpeciesIndex]);
            foreach (var x in edgeEls)
            {
                double f = s.EnzymeFactors[x.e.Reaction.Index];
                x.label.EnableInClassList("pw-enzyme-deficient", f < 0.5);
            }
            if (goal != null && nodeEls.TryGetValue(goal, out var ge))
            {
                if (Time.realtimeSinceStartup > goalUntil) { ge.RemoveFromClassList("pw-node-goal"); ge.style.borderTopColor = ge.style.borderBottomColor = ge.style.borderLeftColor = ge.style.borderRightColor = StyleKeyword.Null; goal = null; }
                else
                {
                    var c = Color.Lerp(new Color(1f, 0.85f, 0.2f), Color.white, 0.5f + 0.5f * Mathf.Sin(Time.realtimeSinceStartup * 6f));
                    ge.style.borderTopColor = ge.style.borderBottomColor = ge.style.borderLeftColor = ge.style.borderRightColor = c;
                }
            }
            canvas.MarkDirtyRepaint();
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

        static readonly Dictionary<string, Color> BandColors = new Dictionary<string, Color>
        {
            { "b", new Color(0.30f, 0.06f, 0.09f, 0.55f) },
            { "c", new Color(0.07f, 0.09f, 0.16f, 0.55f) },
            { "ims", new Color(0.17f, 0.08f, 0.22f, 0.6f) },
            { "mem", new Color(0.24f, 0.21f, 0.10f, 0.75f) },
            { "m", new Color(0.22f, 0.10f, 0.05f, 0.6f) },
            { "er", new Color(0.05f, 0.16f, 0.15f, 0.55f) },
        };

        void Draw(MeshGenerationContext ctx)
        {
            if (graph == null) return;
            var p = ctx.painter2D;
            DrawBands(p);
            if (snap == null) return;

            foreach (var x in edgeEls) DrawEdge(p, x.e);
            foreach (var (a, b, _, r) in graph.Loops) DrawLoop(p, NodePos(a), NodePos(b), r);
        }

        void DrawBands(Painter2D p)
        {
            for (int i = 0; i < graph.Bands.Count; i++)
            {
                var b = graph.Bands[i];
                float y0 = RowY(b.Y0), y1 = RowY(b.Y1);
                p.fillColor = BandColors.TryGetValue(b.Id, out var c) ? c : new Color(1, 1, 1, 0.03f);
                p.BeginPath();
                p.MoveTo(new Vector2(0, y0)); p.LineTo(new Vector2(contentW, y0)); p.LineTo(new Vector2(contentW, y1)); p.LineTo(new Vector2(0, y1));
                p.ClosePath();
                p.Fill();
                if (b.Id == "mem")
                {
                    Bilayer(p, y0 + 7, new Color(0.95f, 0.85f, 0.45f, 0.8f));
                    Bilayer(p, y1 - 7, new Color(0.95f, 0.85f, 0.45f, 0.8f));
                }
                if (i + 1 < graph.Bands.Count)
                {
                    var nb = graph.Bands[i + 1];
                    if (Mathf.Abs(nb.Y0 - b.Y1) < 0.05f && b.Id != "mem" && nb.Id != "mem")
                    {
                        if (b.Id == "c" && nb.Id == "m" || b.Id == "m" && nb.Id == "c")
                        {
                            Bilayer(p, y1 - 9, new Color(0.95f, 0.7f, 0.45f, 0.8f));
                            Bilayer(p, y1 + 9, new Color(0.95f, 0.85f, 0.45f, 0.8f));
                        }
                        else Bilayer(p, y1, b.Id == "b" || nb.Id == "b" ? new Color(1f, 0.6f, 0.6f, 0.85f) : new Color(0.95f, 0.75f, 0.5f, 0.8f));
                    }
                    else if (Mathf.Abs(nb.Y0 - b.Y1) < 0.05f && (b.Id == "c" && nb.Id == "mem" || b.Id == "c" && nb.Id == "ims"))
                        Bilayer(p, y1, new Color(0.95f, 0.7f, 0.45f, 0.8f));   // membrana externa
                }
            }
        }

        /// <summary>Bicapa lipídica esquemática: dos filas de cabezas polares.</summary>
        void Bilayer(Painter2D p, float y, Color c)
        {
            p.fillColor = c;
            for (float x = 6; x < contentW; x += 11)
            {
                Dot(p, new Vector2(x, y - 4), 2.6f);
                Dot(p, new Vector2(x + 5.5f, y + 4), 2.6f);
            }
            p.strokeColor = new Color(c.r, c.g, c.b, 0.35f);
            p.lineWidth = 1.5f;
            p.BeginPath(); p.MoveTo(new Vector2(0, y)); p.LineTo(new Vector2(contentW, y)); p.Stroke();
        }

        void DrawEdge(Painter2D p, GraphEdge e)
        {
            int k = e.Reaction.Index;
            double v = snap.Fluxes[k];
            double dg = snap.DeltaG[k];
            double rate = Math.Abs(v) * 60.0;                      // µmol/g/min
            float lw = 2.2f + 2.8f * Mathf.Clamp((float)Math.Log10(1 + rate * 100), 0, 3);
            var col = DeltaGColor(dg);
            if (rate < 1e-6) col = new Color(0.5f, 0.5f, 0.56f, 0.7f);
            bool sel = e.Reaction.Id == selectedReaction && (selectedStep < 0 || e.Step < 0 || e.Step == selectedStep);
            if (sel) { lw += 2.5f; col = Color.Lerp(col, Color.white, 0.35f); }
            bool forward = v >= 0;
            var hub = HubPos(e);
            var from = forward ? e.From : e.To;
            var to = forward ? e.To : e.From;
            float speed = 30f + 30f * Mathf.Clamp((float)Math.Log10(1 + rate * 100), 0, 3);

            foreach (var a in from) Segment(p, Shrink(NodePos(a), hub), hub, lw, col, false, speed, rate);
            foreach (var b in to) Segment(p, hub, Shrink(NodePos(b), hub), lw, col, true, speed, rate);
            if (from.Count == 0 || to.Count == 0)
            {
                p.fillColor = col;
                Dot(p, hub, lw + 2f);
            }

            if (e.Membrane && e.FixedHub.HasValue)
            {
                // complejo o transportador dibujado sobre la membrana
                var body = new Color(0.45f, 0.35f, 0.75f, 0.95f);
                p.fillColor = body;
                RoundRect(p, new Rect(hub.x - 30, hub.y - 46, 60, 92), 14);
                p.strokeColor = new Color(0.8f, 0.75f, 1f, 0.9f);
                p.lineWidth = 2;
                p.BeginPath(); RoundRectPath(p, new Rect(hub.x - 30, hub.y - 46, 60, 92), 14); p.Stroke();
            }
            else if (e.Membrane)
            {
                p.fillColor = new Color(0.5f, 0.4f, 0.8f, 0.9f);
                RoundRect(p, new Rect(hub.x - 11, hub.y - 18, 22, 36), 8);
            }

            if (e.Protons != 0)
            {
                // flecha de H⁺ a través de la membrana: positivo hacia el espacio intermembrana (arriba)
                float up = e.Protons > 0 ? -1 : 1;
                var a = hub + new Vector2(40, -up * 46);
                var b = hub + new Vector2(40, up * 46);
                var hc = new Color(1f, 0.35f, 0.4f, 0.95f);
                double hRate = rate * Math.Abs(e.Protons);
                Segment(p, a, b, 3.5f, hc, true, speed, hRate);
            }

            // conector discontinuo desde el centro hacia la etiqueta de cosustratos
            var side = edgeEls.Find(x => x.e == e).side;
            if (side != null && !float.IsNaN(side.resolvedStyle.width))
            {
                var c = new Vector2(side.resolvedStyle.left + side.resolvedStyle.width * 0.5f, side.resolvedStyle.top + side.resolvedStyle.height * 0.5f);
                Dashed(p, hub, c, new Color(0.9f, 0.85f, 0.6f, 0.55f), 1.5f, 5, 4);
            }
        }

        void DrawLoop(Painter2D p, Vector2 a, Vector2 b, ReactionInfo r)
        {
            var mid = (a + b) * 0.5f;
            var outward = graph.Center.HasValue ? (mid - ToCanvas(graph.Center.Value)).normalized : Vector2.left;
            var ctrl = mid + outward * 70;
            var col = new Color(0.85f, 0.85f, 0.95f, 0.7f);
            var pts = new List<Vector2>();
            for (int i = 0; i <= 24; i++)
            {
                float t = i / 24f;
                pts.Add((1 - t) * (1 - t) * a + 2 * (1 - t) * t * ctrl + t * t * b);
            }
            // recorta los extremos al borde de las tarjetas
            int s0 = 0, s1 = pts.Count - 1;
            while (s0 < s1 && InsideCard(pts[s0], a)) s0++;
            while (s1 > s0 && InsideCard(pts[s1], b)) s1--;
            for (int i = s0; i < s1; i += 2)
            {
                p.strokeColor = col; p.lineWidth = 2;
                p.BeginPath(); p.MoveTo(pts[i]); p.LineTo(pts[Math.Min(i + 1, s1)]); p.Stroke();
            }
            if (s1 > s0) Arrow(p, pts[s1 - 1], pts[s1], col, 2);
        }

        static bool InsideCard(Vector2 q, Vector2 c) => Mathf.Abs(q.x - c.x) < NodeW * 0.5f + 3 && Mathf.Abs(q.y - c.y) < NodeH * 0.5f + 3;

        Vector2 Shrink(Vector2 node, Vector2 toward)
        {
            // las flechas terminan en el borde de la tarjeta
            var d = toward - node;
            if (d.sqrMagnitude < 1) return node;
            var n = d.normalized;
            float hw = NodeW * 0.5f + 4, hh = NodeH * 0.5f + 4;
            float k = Mathf.Min(Mathf.Abs(n.x) > 1e-4f ? hw / Mathf.Abs(n.x) : float.MaxValue, Mathf.Abs(n.y) > 1e-4f ? hh / Mathf.Abs(n.y) : float.MaxValue);
            return node + n * Mathf.Min(k, d.magnitude * 0.9f);
        }

        /// <summary>Curvatura en los ciclos: los tramos se arquean hacia fuera del centro del ciclo.</summary>
        Vector2 Control(Vector2 a, Vector2 b)
        {
            var mid = (a + b) * 0.5f;
            if (!graph.Center.HasValue) return mid;
            var c = ToCanvas(graph.Center.Value);
            if ((a - c).magnitude < UX * 0.9f || (b - c).magnitude < UX * 0.9f) return mid;
            var o = mid - c;
            if (o.sqrMagnitude < 1) return mid;
            return mid + o.normalized * (b - a).magnitude * 0.18f;
        }

        void Segment(Painter2D p, Vector2 a, Vector2 b, float w, Color col, bool arrow, float speed, double rate)
        {
            var ctrl = Control(a, b);
            bool curved = (ctrl - (a + b) * 0.5f).sqrMagnitude > 1;
            p.strokeColor = col;
            p.lineWidth = w;
            p.lineCap = LineCap.Round;
            p.BeginPath();
            p.MoveTo(a);
            if (curved) p.QuadraticCurveTo(ctrl, b); else p.LineTo(b);
            p.Stroke();
            float len = (b - a).magnitude;
            if (len < 1) return;
            Vector2 Eval(float t) => curved ? (1 - t) * (1 - t) * a + 2 * (1 - t) * t * ctrl + t * t * b : Vector2.Lerp(a, b, t);
            if (arrow) Arrow(p, Eval(0.92f), b, col, w);
            if (rate > 1e-6)
            {
                p.fillColor = new Color(1, 1, 1, 0.9f);
                const float spacing = 30f;
                float off = (phase * speed) % spacing;
                for (float s = off; s < len - 8; s += spacing) Dot(p, Eval(s / len), Mathf.Max(2f, w * 0.42f));
            }
        }

        static void Arrow(Painter2D p, Vector2 from, Vector2 tip, Color col, float w)
        {
            var u = (tip - from).normalized;
            if (u.sqrMagnitude < 0.5f) return;
            var n = new Vector2(-u.y, u.x);
            float hs = 8f + w * 1.4f;
            p.fillColor = col;
            p.BeginPath();
            p.MoveTo(tip);
            p.LineTo(tip - u * hs + n * hs * 0.6f);
            p.LineTo(tip - u * hs - n * hs * 0.6f);
            p.ClosePath();
            p.Fill();
        }

        static void Dashed(Painter2D p, Vector2 a, Vector2 b, Color c, float w, float on, float off)
        {
            float len = (b - a).magnitude;
            if (len < 1) return;
            var u = (b - a) / len;
            p.strokeColor = c; p.lineWidth = w;
            for (float s = 0; s < len; s += on + off)
            {
                p.BeginPath(); p.MoveTo(a + u * s); p.LineTo(a + u * Mathf.Min(len, s + on)); p.Stroke();
            }
        }

        static void RoundRectPath(Painter2D p, Rect r, float rad)
        {
            p.MoveTo(new Vector2(r.xMin + rad, r.yMin));
            p.LineTo(new Vector2(r.xMax - rad, r.yMin));
            p.ArcTo(new Vector2(r.xMax, r.yMin), new Vector2(r.xMax, r.yMin + rad), rad);
            p.LineTo(new Vector2(r.xMax, r.yMax - rad));
            p.ArcTo(new Vector2(r.xMax, r.yMax), new Vector2(r.xMax - rad, r.yMax), rad);
            p.LineTo(new Vector2(r.xMin + rad, r.yMax));
            p.ArcTo(new Vector2(r.xMin, r.yMax), new Vector2(r.xMin, r.yMax - rad), rad);
            p.LineTo(new Vector2(r.xMin, r.yMin + rad));
            p.ArcTo(new Vector2(r.xMin, r.yMin), new Vector2(r.xMin + rad, r.yMin), rad);
            p.ClosePath();
        }

        static void RoundRect(Painter2D p, Rect r, float rad)
        {
            p.BeginPath();
            RoundRectPath(p, r, rad);
            p.Fill();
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
        /// <summary>Sustituye los símbolos que no tiene la fuente de la interfaz (Inter): ⇌ → ⟷, ⇄ → ↔.</summary>
        public static string Ui(string s) => string.IsNullOrEmpty(s) ? s : s.Replace("⇌", "⟷").Replace("⇄", "↔").Replace("<=>", "⟷").Replace("->", "→");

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

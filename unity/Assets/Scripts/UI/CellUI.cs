// Interfaz del simulador (UI Toolkit, construida desde código y con estilo en Resources/UI/CellUI.uss).
//  Panel izquierdo: tiempo, escenario, hormonas/parámetros, orgánulo seleccionado, indicadores.
//  Panel derecho (pestañas): Ruta (diagrama + detalles de reacción + deficiencias enzimáticas),
//  Gráficas (series temporales), Observables (todas las salidas y señales), Ayuda.
using System;
using System.Collections.Generic;
using Cell.Engine;
using Cell.Simulation;
using Cell.World;
using UnityEngine;
using UnityEngine.UIElements;

namespace Cell.UI
{
    public sealed class CellUI : MonoBehaviour
    {
        SimulationRunner runner;
        ModelInfo model;
        OrbitCamera cam;
        CellVisuals visuals;
        FluxParticleSystem flux;
        Transform cellRoot;
        UIDocument doc;
        VisualElement root;
        Snapshot snap;

        // controles
        Button playButton;
        Label timeLabel, speedLabel, scenarioDesc, statusLabel, organelleTitle, organelleDesc, pathwayDesc, errorLabel;
        Slider speedSlider;
        DropdownField scenarioField, pathwayField;
        VisualElement organellePathways, indicators, reactionDetails, observablesList, tabsContent;
        readonly List<(ParameterInfo p, Slider s, Toggle t, Label l)> paramControls = new List<(ParameterInfo, Slider, Toggle, Label)>();
        readonly List<(int idx, Label v)> indicatorLabels = new List<(int, Label)>();
        readonly List<(int idx, Label v)> observableLabels = new List<(int, Label)>();
        readonly List<(int idx, Label v)> signalLabels = new List<(int, Label)>();
        readonly Dictionary<string, VisualElement> tabs = new Dictionary<string, VisualElement>();
        readonly Dictionary<string, Button> tabButtons = new Dictionary<string, Button>();
        PathwayView pathwayView;
        TimeSeriesChart chart;
        ReactionInfo selectedReaction;
        Label rxFlux, rxDg, rxFactor;
        Slider rxFactorSlider;
        VisualElement rxControl;
        string selectedOrganelle;
        // vista de la ruta (presentación): diagrama 2D grande o escena 3D, junto al orgánulo o a pantalla completa
        VisualElement focusPanel, focusChips, leader, focusBody, center;
        Label focusTitle, focusDesc, focusSummary;
        VisualElement focusScroll;
        PathwayView focusView;
        Stage3DView stageView;
        PathwayStage stage;
        Button btn2D, btn3D, btnMax, btnSpin, btnFit;
        bool focusOpen, focus3D, focusMax;
        ScrollView rightScroll, leftScroll;
        VisualElement leftRail, rightRail, leftWrap, rightWrap;
        Label pathwaySummary;
        // lugares de la célula donde transcurre la ruta elegida (marcadores sobre la escena 3D)
        VisualElement placesRow;
        readonly List<string> places = new List<string>();
        readonly List<Label> placeLabels = new List<Label>();
        float placeLinesUntil;
        bool placesHover;
        Dictionary<string, List<Transform>> organelleObjects;
        // navegación entre rutas enlazadas
        readonly List<(string pathway, string node)> history = new List<(string, string)>();
        Button backButton, focusBack;

        /// <summary>Desplaza el panel derecho hasta la ficha (metabolito o enzima) recién abierta.</summary>
        void RevealDetails() => reactionDetails.schedule.Execute(() => { if (rightWrap.style.display != DisplayStyle.None) ScrollToElement(rightScroll, reactionDetails, false); }).ExecuteLater(60);

        /// <summary>Lleva el panel derecho al principio (diagrama completo de la ruta).</summary>
        void RevealDiagram() => rightScroll.scrollOffset = Vector2.zero;

        /// <summary>Alto máximo que se puede desplazar un panel (contenido menos parte visible).</summary>
        static float MaxScroll(ScrollView sv)
        {
            float h = sv.contentContainer.layout.height, vh = sv.contentViewport.layout.height;
            return float.IsNaN(h) || float.IsNaN(vh) ? 0 : Mathf.Max(0, h - vh);
        }

        /// <summary>
        /// Desplaza el panel hasta un elemento calculando la posición a mano. ScrollView.ScrollTo dejaba
        /// el panel derecho bloqueado abajo: tras abrir una ficha no se podía volver a subir al diagrama.
        /// </summary>
        static void ScrollToElement(ScrollView sv, VisualElement el, bool center)
        {
            if (el == null || el.panel == null) return;
            float y = el.ChangeCoordinatesTo(sv.contentContainer, Vector2.zero).y;
            float vh = sv.contentViewport.layout.height;
            float h = el.worldBound.height;
            float target = center ? y + h * 0.5f - vh * 0.5f : y - 8;
            sv.scrollOffset = new Vector2(sv.scrollOffset.x, Mathf.Clamp(target, 0, MaxScroll(sv)));
        }

        /// <summary>Desplazamiento con la rueda fiable (paso grande) aunque el puntero esté sobre controles hijos.</summary>
        static void WheelScroll(ScrollView sv)
        {
            sv.mouseWheelScrollSize = 60;
            sv.verticalScrollerVisibility = ScrollerVisibility.AlwaysVisible;
            sv.RegisterCallback<WheelEvent>(ev =>
            {
                if (ev.ctrlKey || ev.commandKey) return;   // Ctrl + rueda: zoom del diagrama
                float before = sv.scrollOffset.y;
                float after = Mathf.Clamp(before + ev.delta.y * 40f, 0, MaxScroll(sv));
                if (Mathf.Abs(after - before) < 0.01f) return;
                sv.scrollOffset = new Vector2(sv.scrollOffset.x, after);
                ev.StopPropagation();
            }, TrickleDown.TrickleDown);
        }
        float slowTimer, fpsSmoothed = 60;

        public void Init(SimulationRunner r, OrbitCamera c, CellVisuals v, FluxParticleSystem f, Transform cell)
        {
            runner = r; model = r.Model; cam = c; visuals = v; flux = f; cellRoot = cell;
            snap = runner.NewSnapshot();
            BuildDocument();
            runner.StateReset += OnStateReset;
            cam.pointerOverUi = IsPointerOverUi;
        }

        // ================================================================ construcción
        void BuildDocument()
        {
            var ps = ScriptableObject.CreateInstance<PanelSettings>();
            ps.themeStyleSheet = Resources.Load<ThemeStyleSheet>("UI/CellTheme");
            ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            ps.referenceResolution = new Vector2Int(1920, 1080);
            ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            ps.match = 0.5f;
            var go = new GameObject("Interfaz");
            go.SetActive(false);
            go.transform.SetParent(transform, false);
            doc = go.AddComponent<UIDocument>();
            doc.panelSettings = ps;
            go.SetActive(true);

            root = doc.rootVisualElement;
            var uss = Resources.Load<StyleSheet>("UI/CellUI");
            if (uss) root.styleSheets.Add(uss);
            root.AddToClassList("cell-root");

            var left = Panel("panel-left");
            center = new VisualElement { pickingMode = PickingMode.Ignore };
            center.AddToClassList("center");
            var right = Panel("panel-right");
            leftRail = Rail("»", "Mostrar el panel de control", () => SetPanel(true, true));
            rightRail = Rail("«", "Mostrar el panel de rutas", () => SetPanel(false, true));
            leftWrap = Wrap(left, "panel-wrap-left", HideButton("«", () => SetPanel(true, false)));
            rightWrap = Wrap(right, "panel-wrap-right", HideButton("»", () => SetPanel(false, false)));
            root.Add(leftRail); root.Add(leftWrap); root.Add(center); root.Add(rightWrap); root.Add(rightRail);

            leftScroll = (ScrollView)left;
            rightScroll = (ScrollView)right;
            WheelScroll(leftScroll);
            WheelScroll(rightScroll);
            BuildLeft(left);
            BuildRight(right);

            statusLabel = new Label();
            statusLabel.AddToClassList("status-bar");
            statusLabel.pickingMode = PickingMode.Ignore;
            center.Add(statusLabel);
            errorLabel = new Label();
            errorLabel.AddToClassList("error-label");
            errorLabel.style.display = DisplayStyle.None;
            center.Add(errorLabel);
            BuildFocusPanel(center);
        }

        /// <summary>Franja estrecha que sustituye a un panel oculto, con el botón para volver a mostrarlo.</summary>
        VisualElement Rail(string arrow, string tip, Action show)
        {
            var r = new VisualElement();
            r.AddToClassList("rail");
            var b = new Button(show) { text = arrow, tooltip = tip };
            b.AddToClassList("rail-btn");
            r.Add(b);
            r.style.display = DisplayStyle.None;
            return r;
        }

        /// <summary>Muestra u oculta el panel izquierdo (control) o el derecho (rutas).</summary>
        void SetPanel(bool leftPanel, bool visible)
        {
            var panel = leftPanel ? leftWrap : rightWrap;
            var rail = leftPanel ? leftRail : rightRail;
            panel.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            rail.style.display = visible ? DisplayStyle.None : DisplayStyle.Flex;
        }

        /// <summary>Botón de la cabecera de un panel que lo oculta.</summary>
        /// <summary>Envuelve un panel desplazable con su botón de ocultar fijo (no se desplaza con el contenido).</summary>
        static VisualElement Wrap(VisualElement scroll, string cls, Button hide)
        {
            var w = new VisualElement();
            w.AddToClassList("panel-wrap");
            w.AddToClassList(cls);
            scroll.style.flexGrow = 1;
            w.Add(scroll);
            w.Add(hide);
            return w;
        }

        Button HideButton(string arrow, Action hide)
        {
            var b = new Button(hide) { text = arrow, tooltip = "Ocultar este panel" };
            b.AddToClassList("hide-btn");
            return b;
        }

        // ---------------------------------------------------------------- vista de enfoque
        void BuildFocusPanel(VisualElement center)
        {
            leader = new VisualElement { pickingMode = PickingMode.Ignore };
            leader.AddToClassList("focus-leader");
            leader.generateVisualContent += DrawLeader;
            center.Add(leader);

            focusPanel = new VisualElement();
            focusPanel.AddToClassList("focus-panel");
            var head = new VisualElement();
            head.AddToClassList("row");
            head.AddToClassList("focus-head");
            focusTitle = new Label();
            focusTitle.AddToClassList("focus-title");
            head.Add(focusTitle);
            var tools = new VisualElement();
            tools.AddToClassList("row");
            tools.AddToClassList("focus-tools");
            btn2D = ToolButton(tools, "2D", "Diagrama plano con las estructuras químicas", () => SetFocus3D(false));
            btn3D = ToolButton(tools, "3D", "Escena 3D de la ruta dentro de su compartimento", () => SetFocus3D(true));
            focusBack = ToolButton(tools, "← Volver", "Volver a la ruta anterior", GoBack);
            focusBack.style.display = DisplayStyle.None;
            ToolButton(tools, "−", "Alejar (también la rueda del ratón, hacia el punto bajo el cursor)", () => ZoomFocus(0.8f));
            ToolButton(tools, "+", "Acercar (también la rueda del ratón, hacia el punto bajo el cursor)", () => ZoomFocus(1.25f));
            btnFit = ToolButton(tools, "Ver todo", "Alterna entre ver la ruta entera y ajustarla al ancho (más legible)", ResetFocusView);
            btnSpin = ToolButton(tools, "Girar", "Giro automático de la escena 3D", () => { if (stage != null) { stage.autoRotate = !stage.autoRotate; btnSpin.EnableInClassList("chip-active", stage.autoRotate); } });
            btnMax = ToolButton(tools, "Pantalla completa", "Ampliar la vista a toda la ventana (F)", () => SetFocusMax(!focusMax));
            var close = ToolButton(tools, "×", "Cerrar (Esc)", CloseFocus);
            close.AddToClassList("focus-close");
            head.Add(tools);
            focusPanel.Add(head);
            focusChips = new VisualElement();
            focusChips.AddToClassList("wrap-row");
            focusPanel.Add(focusChips);
            focusDesc = new Label();
            focusDesc.AddToClassList("focus-desc");
            focusPanel.Add(focusDesc);
            focusSummary = new Label();
            focusSummary.AddToClassList("pw-summary");
            focusPanel.Add(focusSummary);
            focusBody = new VisualElement();
            focusBody.AddToClassList("focus-body");
            focusPanel.Add(focusBody);
            // el diagrama se mueve dentro de su propio marco: la rueda acerca hacia el cursor y
            // arrastrar lo desplaza en los dos ejes
            focusScroll = new VisualElement();
            focusScroll.AddToClassList("focus-scroll");
            focusView = new PathwayView(true) { Viewport = true };
            focusView.ReactionSelected += (r, step) => { pathwayView.SelectReaction(r.Id, step); ShowReaction(r, step); ShowTab("Ruta"); RevealDetails(); };
            focusView.NodeSelected += ShowNode;
            focusView.LinkSelected += NavigateTo;
            focusScroll.Add(focusView);
            focusBody.Add(focusScroll);
            var hint = new Label("Rueda: acercar hacia el cursor · arrastrar: desplazar · Mayús + rueda: subir y bajar · clic en un metabolito: estructura, concentración y rutas conectadas · «continúa en» / «↔ n»: ir a la ruta enlazada · clic en una enzima: su ficha · Esc: cerrar");
            hint.AddToClassList("hint");
            focusPanel.Add(hint);
            center.Add(focusPanel);
            focusPanel.style.display = DisplayStyle.None;
            UpdateFocusButtons();
        }

        Button ToolButton(VisualElement parent, string text, string tip, Action a)
        {
            var b = new Button(a) { text = text, tooltip = tip };
            b.AddToClassList("tool-btn");
            parent.Add(b);
            return b;
        }

        void UpdateFocusButtons()
        {
            btn2D.EnableInClassList("chip-active", !focus3D);
            btn3D.EnableInClassList("chip-active", focus3D);
            btnSpin.style.display = focus3D ? DisplayStyle.Flex : DisplayStyle.None;
            btnMax.text = focusMax ? "Restaurar" : "Pantalla completa";
            btnFit.text = focus3D ? "Encuadrar" : focusView.FitAll ? "Ajustar al ancho" : "Ver todo";
        }

        void SetFocus3D(bool on)
        {
            focus3D = on;
            if (on && stageView == null)
            {
                stage = PathwayStage.Create();
                stageView = new Stage3DView(stage);
                stageView.ReactionSelected += (r, step) => { pathwayView.SelectReaction(r.Id, step); ShowReaction(r, step); ShowTab("Ruta"); RevealDetails(); };
                stageView.NodeSelected += ShowNode;
                focusBody.Add(stageView);
            }
            focusScroll.style.display = on ? DisplayStyle.None : DisplayStyle.Flex;
            if (stageView != null) stageView.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            stage?.SetActive(on && focusOpen);
            if (on && focusView.Pathway != null && stageView.Stage.Graph?.Pathway != focusView.Pathway)
                stageView.SetPathway(PathwayGraph.Build(model, focusView.Pathway));
            UpdateFocusButtons();
        }

        void SetFocusMax(bool on)
        {
            focusMax = on;
            focusPanel.EnableInClassList("focus-max", on);
            if (on) root.Add(focusPanel); else center.Add(focusPanel);
            leader.MarkDirtyRepaint();
            UpdateFocusButtons();
        }

        void ZoomFocus(float k)
        {
            if (focus3D) stage?.Zoom(1f / k);
            else focusView.SetZoom(focusView.Zoom * k);
        }

        void ResetFocusView()
        {
            if (focus3D) { stage?.ResetView(); return; }
            focusView.FitAll = !focusView.FitAll;
            focusView.SetZoom(1f);
            UpdateFocusButtons();
        }

        void OpenFocus(string pathwayId)
        {
            var p = model.Pathway(pathwayId);
            if (p == null) return;
            focusOpen = true;
            focusPanel.style.display = DisplayStyle.Flex;
            leader.MarkDirtyRepaint();
            focusTitle.text = selectedOrganelle != null && FocusHas(pathwayId) ? $"{organelleTitle.text} · {p.Name}" : p.Name;
            focusView.SetPathway(model, p);
            focusDesc.text = $"{p.Chapter}. {p.Description}";
            var dp = Didactic.Pathway(p.Id);
            focusSummary.text = dp?.Summary != null ? "Ecuación global: " + Format.Ui(dp.Summary) : "";
            focusSummary.style.display = dp?.Summary != null ? DisplayStyle.Flex : DisplayStyle.None;
            foreach (var c in focusChips.Children()) c.EnableInClassList("chip-active", (string)c.userData == pathwayId);
            if (focus3D) stageView.SetPathway(PathwayGraph.Build(model, p));
            stage?.SetActive(focus3D);
            if (pathwayView.Pathway != p) SelectPathway(pathwayId);
            UpdateHighlight();
        }

        public void ExportDiagrams(string dir, float scale) => StartCoroutine(DiagramExporter.Export(model, runner, snap, dir, scale));

        public void Present(string pathwayId, bool threeD, bool fitAll = false)
        {
            SelectPathway(pathwayId);
            PresentPathway(pathwayId, threeD);
            if (fitAll && !threeD) { focusView.FitAll = true; UpdateFocusButtons(); }
        }

        /// <summary>Abre la vista de presentación de una ruta desde el panel derecho (sin orgánulo).</summary>
        void PresentPathway(string pathwayId, bool threeD)
        {
            if (!FocusHas(pathwayId))
            {
                focusChips.Clear();
                foreach (var q in model.Pathways)
                {
                    var b = new Button(() => OpenFocus(q.Id)) { text = q.Name, userData = q.Id };
                    b.AddToClassList("chip");
                    b.style.borderLeftColor = q.Color;
                    focusChips.Add(b);
                }
                selectedOrganelle = null;
            }
            if (threeD != focus3D) SetFocus3D(threeD);
            OpenFocus(pathwayId);
            if (!focusMax) SetFocusMax(true);
        }

        void CloseFocus()
        {
            focusOpen = false;
            focusPanel.style.display = DisplayStyle.None;
            stage?.SetActive(false);
            if (focusMax) SetFocusMax(false);
            leader.MarkDirtyRepaint();
            ClearLineOfSight();
            UpdateHighlight();
        }

        void DrawLeader(MeshGenerationContext ctx)
        {
            DrawPlaces(ctx);
            if (!focusOpen || focusMax || selectedOrganelle == null || selectedOrganelle == "membrana" || Camera.main == null) return;
            var sp = Camera.main.WorldToScreenPoint(selectedPoint);
            if (sp.z <= 0) return;
            var a = leader.WorldToLocal(RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(sp.x, Screen.height - sp.y)));
            var fb = focusPanel.worldBound;
            var b = leader.WorldToLocal(new Vector2(fb.xMin, fb.yMin + 40));
            var p = ctx.painter2D;
            float pulse = 14f + 4f * Mathf.Sin(Time.unscaledTime * 3f);
            var col = new Color(0.55f, 0.85f, 1f, 0.9f);
            p.strokeColor = col;
            p.lineWidth = 2f;
            p.BeginPath();
            p.Arc(a, pulse, 0, 360);
            p.Stroke();
            var dir = (b - a).normalized;
            p.BeginPath();
            p.MoveTo(a + dir * pulse);
            p.LineTo(new Vector2(b.x - 30, b.y));
            p.LineTo(b);
            p.Stroke();
        }

        // ---------------------------------------------------------------- dónde ocurre la ruta
        /// <summary>Orgánulos donde transcurre una ruta: el principal primero y luego los del modelo que la citan.</summary>
        List<string> PathwayPlaces(PathwayInfo p)
        {
            var l = new List<string>();
            if (p == null) return l;
            if (!string.IsNullOrEmpty(p.Organelle) && model.Organelle(p.Organelle) != null) l.Add(p.Organelle);
            foreach (var o in model.Organelles) if (o.Pathways.Contains(p.Id) && !l.Contains(o.Id)) l.Add(o.Id);
            return l;
        }

        Dictionary<string, List<Transform>> OrganelleObjects()
        {
            if (organelleObjects != null) return organelleObjects;
            organelleObjects = new Dictionary<string, List<Transform>>();
            foreach (var t in cellRoot.GetComponentsInChildren<OrganelleTag>(true))
            {
                if (!organelleObjects.TryGetValue(t.organelleId, out var l)) organelleObjects[t.organelleId] = l = new List<Transform>();
                l.Add(t.transform);
            }
            return organelleObjects;
        }

        /// <summary>
        /// Ejemplar representativo de un orgánulo: de los que se ven, el más cercano al centro de la
        /// vista 3D (hay cientos de mitocondrias); null para la membrana y el citosol, que lo envuelven todo.
        /// </summary>
        Transform PlaceObject(string id, out Vector2 screen)
        {
            screen = default;
            var cam3 = Camera.main;
            if (cam3 == null || id == "membrana" || id == "citosol" || !OrganelleObjects().TryGetValue(id, out var list)) return null;
            Transform best = null;
            float bestD = float.MaxValue;
            var mid = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            foreach (var t in list)
            {
                if (t == null) continue;
                var sp = cam3.WorldToScreenPoint(t.position);
                if (sp.z <= 0) continue;
                float d = ((Vector2)sp - mid).sqrMagnitude;
                bool onScreen = sp.x > 0 && sp.x < Screen.width && sp.y > 0 && sp.y < Screen.height;
                if (!onScreen) d += 1e12f;
                if (d < bestD) { bestD = d; best = t; screen = sp; }
            }
            return best;
        }

        /// <summary>Chips «dónde ocurre» de la ruta del panel derecho.</summary>
        void UpdatePlaces(PathwayInfo p)
        {
            places.Clear();
            places.AddRange(PathwayPlaces(p));
            placesRow.Clear();
            var t = new Label("Ocurre en:");
            t.AddToClassList("places-title");
            placesRow.Add(t);
            foreach (var id in places)
            {
                var o = model.Organelle(id);
                string pid = p.Id, oid = id;
                var b = new Button(() => GoToPlace(oid, pid)) { text = "◎ " + (o?.Name ?? id), tooltip = "Señalar y acercar a este lugar de la célula" };
                b.AddToClassList("chip");
                b.AddToClassList("place-chip");
                placesRow.Add(b);
            }
            placeLinesUntil = Time.unscaledTime + 8f;
            UpdateHighlight();
        }

        /// <summary>Vuela hasta el orgánulo donde transcurre la ruta y abre la ruta junto a él.</summary>
        void GoToPlace(string organelleId, string pathwayId)
        {
            Transform t = null;
            if (organelleId != "membrana" && organelleId != "citosol") t = PlaceObject(organelleId, out _);
            else if (OrganelleObjects().TryGetValue(organelleId, out var l) && l.Count > 0) t = l[0];
            var point = organelleId == "membrana" || t == null ? Vector3.zero : t.position;
            SelectOrganelle(organelleId, point, t);
            if (FocusHas(pathwayId)) OpenFocus(pathwayId);
        }

        /// <summary>Resalta (pulso) el orgánulo abierto o, si no hay ninguno, los lugares de la ruta elegida.</summary>
        void UpdateHighlight()
        {
            if (visuals == null) return;
            if (focusOpen && selectedOrganelle != null && !focusMax) visuals.Select(selectedOrganelle);
            else visuals.Select(places);
        }

        /// <summary>Marcadores sobre la célula: anillo pulsante en cada lugar de la ruta y, unos segundos
        /// después de elegirla (o al pasar el ratón por «Ocurre en»), una línea hasta el panel de rutas.</summary>
        void DrawPlaces(MeshGenerationContext ctx)
        {
            int used = 0;
            bool show = !focusOpen && places.Count > 0 && Camera.main != null && rightWrap.style.display != DisplayStyle.None;
            if (show)
            {
                bool lines = placesHover || Time.unscaledTime < placeLinesUntil;
                var p = ctx.painter2D;
                var row = placesRow.worldBound;
                var b = leader.WorldToLocal(new Vector2(row.xMin, row.center.y));
                b.x = leader.layout.width;
                float pulse = 12f + 4f * Mathf.Sin(Time.unscaledTime * 3f);
                foreach (var id in places)
                {
                    if (PlaceObject(id, out var sp) == null) continue;
                    if (sp.x < 0 || sp.x > Screen.width || sp.y < 0 || sp.y > Screen.height) continue;
                    var a = leader.WorldToLocal(RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(sp.x, Screen.height - sp.y)));
                    if (a.x < 0 || a.x > leader.layout.width) continue;
                    var col = new Color(1f, 0.85f, 0.3f, 0.95f);
                    p.strokeColor = col;
                    p.lineWidth = 2.5f;
                    p.BeginPath(); p.Arc(a, pulse, 0, 360); p.Stroke();
                    p.lineWidth = 1.2f;
                    p.BeginPath(); p.Arc(a, pulse + 7, 0, 360); p.Stroke();
                    if (lines)
                    {
                        var dir = (b - a).normalized;
                        p.strokeColor = new Color(1f, 0.85f, 0.3f, 0.6f);
                        p.lineWidth = 1.5f;
                        p.BeginPath(); p.MoveTo(a + dir * (pulse + 7)); p.LineTo(b); p.Stroke();
                    }
                    if (used >= placeLabels.Count)
                    {
                        var l = new Label { pickingMode = PickingMode.Ignore };
                        l.AddToClassList("place-marker");
                        leader.Add(l);
                        placeLabels.Add(l);
                    }
                    var lab = placeLabels[used++];
                    lab.text = model.Organelle(id)?.Name ?? id;
                    lab.style.left = a.x + pulse + 10;
                    lab.style.top = a.y - 10;
                    lab.style.display = DisplayStyle.Flex;
                }
            }
            for (int i = used; i < placeLabels.Count; i++) placeLabels[i].style.display = DisplayStyle.None;
        }

        /// <summary>Al elegir una ruta en el desplegable: si ninguno de sus lugares se ve, vuelve a la vista general.</summary>
        void EnsurePlacesVisible()
        {
            if (focusOpen || places.Count == 0) return;
            foreach (var id in places)
            {
                if (id == "membrana" || id == "citosol") return;
                if (PlaceObject(id, out var sp) != null && sp.x > 0 && sp.x < Screen.width && sp.y > 0 && sp.y < Screen.height) return;
            }
            cam.ResetView();
        }

        // ---------------------------------------------------------------- navegación entre rutas
        /// <summary>
        /// Abre otra ruta desde un compuesto de la actual («continúa en», «↔ n» o «Conecta con las
        /// rutas»): la ruta se muestra con ese mismo compuesto resaltado y centrado, y su ficha abierta.
        /// </summary>
        void NavigateTo(string pathwayId, GraphNode from) => NavigateTo(pathwayId, from?.BaseId, true);

        void NavigateTo(string pathwayId, string baseId, bool remember)
        {
            var cur = pathwayView.Pathway;
            if (model.Pathway(pathwayId) == null) return;
            if (remember && cur != null && cur.Id != pathwayId)
            {
                history.Add((cur.Id, baseId));
                if (history.Count > 30) history.RemoveAt(0);
            }
            SelectPathway(pathwayId);
            if (focusOpen) OpenFocus(pathwayId);
            UpdateBackButtons();
            if (baseId == null) return;
            var n = pathwayView.HighlightNode(baseId);
            if (focusOpen)
            {
                if (focus3D) stageView?.FocusNode(baseId);
                else focusView.HighlightNode(baseId);
            }
            if (n == null) return;
            ShowNode(n, false);
            // en el panel derecho se muestra el compuesto dentro del diagrama de la nueva ruta
            var el = pathwayView.NodeElement(n);
            rightScroll.schedule.Execute(() => ScrollToElement(rightScroll, el, true)).ExecuteLater(120);
        }

        void GoBack()
        {
            if (history.Count == 0) return;
            var (pid, node) = history[history.Count - 1];
            history.RemoveAt(history.Count - 1);
            NavigateTo(pid, node, false);
        }

        void UpdateBackButtons()
        {
            bool any = history.Count > 0;
            string name = any ? model.Pathway(history[history.Count - 1].pathway)?.Name : null;
            foreach (var b in new[] { backButton, focusBack })
            {
                if (b == null) continue;
                b.style.display = any ? DisplayStyle.Flex : DisplayStyle.None;
                b.text = any && b == backButton ? $"← Volver a «{name}»" : "← Volver";
                b.tooltip = any ? $"Volver a «{name}»" : "Volver a la ruta anterior";
            }
        }

        /// <summary>Consume / produce / cofactores / vitaminas de una reacción o de un paso.</summary>
        static void ChemList(VisualElement parent, List<SideItem> inp, List<SideItem> outp, List<string> cof, List<string> vit, int protons)
        {
            var box = new VisualElement();
            box.AddToClassList("chem-box");
            void Row(string k, string v, string cls)
            {
                if (string.IsNullOrEmpty(v)) return;
                var r = new VisualElement();
                r.AddToClassList("chem-row");
                var a = new Label(k); a.AddToClassList("chem-key");
                var b = new Label(Format.Ui(v)); b.AddToClassList(cls);
                r.Add(a); r.Add(b);
                box.Add(r);
            }
            Row("Consume", string.Join(" + ", inp.ConvertAll(x => x.Text)), "chem-in");
            Row("Produce", string.Join(" + ", outp.ConvertAll(x => x.Text)), "chem-out");
            Row("Cofactores", string.Join(", ", cof), "chem-cof");
            Row("Vitaminas", string.Join(", ", vit), "chem-vit");
            if (protons != 0) Row("Protones", $"{Math.Abs(protons)} H⁺ {(protons > 0 ? "de la matriz al espacio intermembrana" : "del espacio intermembrana a la matriz")}", "chem-h");
            if (box.childCount > 0) parent.Add(box);
        }

        /// <summary>Clic en un nodo del diagrama: especie del modelo o intermediario didáctico.</summary>
        void ShowNode(GraphNode n) => ShowNode(n, true);

        void ShowNode(GraphNode n, bool reveal)
        {
            if (!n.Virtual) { ShowSpecies(model.Species[n.SpeciesIndex], n, reveal); return; }
            selectedReaction = null;
            reactionDetails.Clear();
            DetailsHeader();
            Text(reactionDetails, n.Name, "rx-title");
            Text(reactionDetails, $"{(string.IsNullOrEmpty(n.Formula) ? "" : n.Formula + " · ")}{(model.CompartmentNames.TryGetValue(n.Compartment ?? "", out var cn) ? cn : n.Compartment)}", "hint");
            var tex = StructureLibrary.Get(n.Id);
            if (tex != null)
            {
                var img = new Image { image = tex, scaleMode = ScaleMode.ScaleToFit };
                img.AddToClassList("species-structure");
                reactionDetails.Add(img);
            }
            Text(reactionDetails, "Intermediario enzimático: el modelo agrupa los pasos de esta secuencia en una sola reacción cinética, así que no tiene concentración propia; se dibuja para mostrar la química completa de la ruta.", "hint");
            PathwayLinks(n);
            ShowTab("Ruta");
            if (reveal) RevealDetails();
        }

        /// <summary>Botón al principio de cada ficha para volver a ver la ruta entera en el panel derecho.</summary>
        void DetailsHeader()
        {
            var b = new Button(RevealDiagram) { text = "↑ Ver la ruta completa", tooltip = "Subir al diagrama de la ruta" };
            b.AddToClassList("btn");
            b.AddToClassList("details-up");
            reactionDetails.Add(b);
        }

        void PathwayLinks(GraphNode n)
        {
            if (n == null || n.OtherPathways.Count == 0) return;
            var sec = new VisualElement();
            sec.AddToClassList("subsection");
            Text(sec, n.Sink ? "Continúa en las rutas" : n.Source ? "Procede de las rutas" : "Conecta con las rutas", "section-title");
            Text(sec, $"Clic: abrir la ruta con «{n.Name}» resaltado. «← Volver» regresa a esta.", "hint");
            var w = new VisualElement();
            w.AddToClassList("wrap-row");
            for (int i = 0; i < n.OtherPathways.Count; i++)
            {
                string pid = n.OtherPathways[i];
                var q = model.Pathway(pid);
                var b = new Button(() => NavigateTo(pid, n)) { text = (n.Sink ? "→ " : n.Source ? "← " : "↔ ") + n.OtherNames[i] };
                b.AddToClassList("chip");
                if (q != null) b.style.borderLeftColor = q.Color;
                w.Add(b);
            }
            sec.Add(w);
            reactionDetails.Add(sec);
        }

        // ---------------------------------------------------------------- ficha de metabolito
        void ShowSpecies(SpeciesInfo sp) => ShowSpecies(sp, null, true);

        void ShowSpecies(SpeciesInfo sp, GraphNode node, bool reveal)
        {
            selectedReaction = null;
            reactionDetails.Clear();
            DetailsHeader();
            Text(reactionDetails, sp.Name, "rx-title");
            string formula = StructureLibrary.Formula(sp.Id);
            Text(reactionDetails, $"{(formula != "" ? formula : sp.Formula)} · {(model.CompartmentNames.TryGetValue(sp.Compartment, out var cn) ? cn : sp.Compartment)}", "hint");
            var tex = StructureLibrary.Get(sp.Id);
            if (tex != null)
            {
                var img = new Image { image = tex, scaleMode = ScaleMode.ScaleToFit };
                img.AddToClassList("species-structure");
                reactionDetails.Add(img);
                Text(reactionDetails, "Forma iónica predominante a pH 7 (como en las figuras del Lehninger). Grupos abreviados en naranja.", "hint");
            }
            var conc = KeyValue(reactionDetails, "Concentración", "", "Valor actual en la simulación");
            conc.text = Format.Conc(snap.Concentrations[sp.Index]);
            var uses = new List<string>();
            foreach (var r in model.Reactions)
            {
                bool inR = false;
                foreach (var t in r.Substrates) inR |= t.Species == sp.Id;
                foreach (var t in r.Products) inR |= t.Species == sp.Id;
                if (inR) uses.Add(r.Id);
            }
            if (uses.Count > 0) Text(reactionDetails, "Participa en: " + string.Join(", ", uses), "hint");
            PathwayLinks(node);
            var row = new VisualElement();
            row.AddToClassList("row");
            var plot = new Button(() => { chart.AddSeries(1, sp.Index, sp.Name, sp.Unit); ShowTab("Gráficas"); }) { text = "Graficar en el tiempo" };
            plot.AddToClassList("btn");
            row.Add(plot);
            reactionDetails.Add(row);
            ShowTab("Ruta");
            if (reveal) RevealDetails();
        }

        static VisualElement Panel(string cls)
        {
            var v = new ScrollView(ScrollViewMode.Vertical);
            v.AddToClassList("panel");
            v.AddToClassList(cls);
            return v;
        }

        static VisualElement Section(VisualElement parent, string title)
        {
            var s = new VisualElement();
            s.AddToClassList("section");
            var t = new Label(title);
            t.AddToClassList("section-title");
            s.Add(t);
            parent.Add(s);
            return s;
        }

        static Label Text(VisualElement parent, string text, string cls = "text")
        {
            var l = new Label(text);
            l.AddToClassList(cls);
            parent.Add(l);
            return l;
        }

        void BuildLeft(VisualElement left)
        {
            var head = new VisualElement();
            head.AddToClassList("header");
            var hrow = new VisualElement();
            hrow.AddToClassList("row");
            Text(hrow, "Hepatocito", "title").style.flexGrow = 1;
            head.Add(hrow);
            Text(head, $"Simulador bioquímico · {model.Species.Count} especies · {model.Reactions.Count} reacciones · {model.Pathways.Count} rutas", "subtitle");
            left.Add(head);

            // --- tiempo
            var time = Section(left, "Tiempo simulado");
            timeLabel = Text(time, "0 s", "time-label");
            var row = new VisualElement();
            row.AddToClassList("row");
            playButton = new Button(() => { runner.playing = !runner.playing; UpdatePlayButton(); });
            playButton.AddToClassList("btn");
            var reset = new Button(() => runner.ApplyScenario(CurrentScenarioId())) { text = "Reiniciar" };
            reset.AddToClassList("btn");
            row.Add(playButton); row.Add(reset);
            time.Add(row);
            UpdatePlayButton();
            speedSlider = new Slider("Velocidad", 0f, 4f) { value = (float)Math.Log10(runner.speed) };
            speedSlider.AddToClassList("slider");
            speedSlider.RegisterValueChangedCallback(e => { runner.speed = Math.Pow(10, e.newValue); UpdateSpeedLabel(); });
            time.Add(speedSlider);
            speedLabel = Text(time, "", "hint");
            UpdateSpeedLabel();

            // --- escenario
            var sc = Section(left, "Escenario fisiológico o patológico");
            var names = model.Scenarios.ConvertAll(s => s.Name);
            int initial = Math.Max(0, model.Scenarios.FindIndex(s => s.Id == runner.startScenario));
            scenarioField = new DropdownField(names, initial);
            scenarioField.AddToClassList("dropdown");
            scenarioField.RegisterValueChangedCallback(_ =>
            {
                runner.ApplyScenario(CurrentScenarioId());
                UpdateScenarioDesc();
            });
            sc.Add(scenarioField);
            scenarioDesc = Text(sc, "", "hint");
            UpdateScenarioDesc();

            // --- parámetros
            var pr = Section(left, "Hormonas y parámetros");
            foreach (var p in model.Parameters)
            {
                bool isSwitch = p.Min == 0 && p.Max == 1 && !p.Log;
                if (isSwitch)
                {
                    var t = new Toggle(p.Name) { value = p.Value > 0.5, tooltip = p.Description };
                    t.AddToClassList("toggle");
                    t.RegisterValueChangedCallback(e => runner.SetParameter(p.Id, e.newValue ? 1 : 0));
                    pr.Add(t);
                    paramControls.Add((p, null, t, null));
                    continue;
                }
                float lo = p.Log ? (float)Math.Log10(Math.Max(p.Min, 1e-6)) : (float)p.Min;
                float hi = p.Log ? (float)Math.Log10(Math.Max(p.Max, 1e-6)) : (float)p.Max;
                float val = p.Log ? (float)Math.Log10(Math.Max(p.Value, 1e-6)) : (float)p.Value;
                var s = new Slider(p.Name, lo, hi) { value = val, tooltip = p.Description };
                s.AddToClassList("slider");
                var l = Text(pr, "", "param-value");
                s.RegisterValueChangedCallback(e =>
                {
                    double x = p.Log ? Math.Pow(10, e.newValue) : e.newValue;
                    runner.SetParameter(p.Id, x);
                    l.text = $"{Format.Num(x)} {p.Unit}";
                });
                pr.Insert(pr.IndexOf(l), s);
                l.text = $"{Format.Num(p.Value)} {p.Unit}";
                paramControls.Add((p, s, null, l));
            }

            // --- orgánulo
            var org = Section(left, "Orgánulo");
            organelleTitle = Text(org, "Haz clic en un orgánulo de la célula", "organelle-title");
            organelleDesc = Text(org, "", "hint");
            organellePathways = new VisualElement();
            organellePathways.AddToClassList("wrap-row");
            org.Add(organellePathways);
            var orow = new VisualElement();
            orow.AddToClassList("row");
            var focus = new Button(FocusSelected) { text = "Acercar" };
            focus.AddToClassList("btn");
            var whole = new Button(() => { cam.ResetView(); selectedOrganelle = null; CloseFocus(); }) { text = "Vista general" };
            whole.AddToClassList("btn");
            orow.Add(focus); orow.Add(whole);
            org.Add(orow);

            // --- indicadores clave
            var ind = Section(left, "Indicadores");
            indicators = new VisualElement();
            ind.Add(indicators);
            foreach (var id in new[] { "glucose_output", "glycogen", "atp_adp_c", "energy_charge", "dpsi", "o2_consumption", "ketone_output", "nadh_nad_m", "lipogenesis", "urea_output" })
            {
                int i = model.ObservableIndex(id);
                if (i < 0) continue;
                var o = model.Observables[i];
                indicatorLabels.Add((i, KeyValue(indicators, o.Name, o.Unit, o.Description)));
            }
        }

        Label KeyValue(VisualElement parent, string key, string unit, string tooltip)
        {
            var row = new VisualElement { tooltip = tooltip };
            row.AddToClassList("kv");
            var k = new Label(key);
            k.AddToClassList("kv-key");
            var v = new Label("—");
            v.AddToClassList("kv-value");
            var u = new Label(unit);
            u.AddToClassList("kv-unit");
            row.Add(k); row.Add(v); row.Add(u);
            parent.Add(row);
            return v;
        }

        void BuildRight(VisualElement right)
        {
            var tabRow = new VisualElement();
            tabRow.AddToClassList("tab-row");
            right.Add(tabRow);
            tabsContent = new VisualElement();
            right.Add(tabsContent);
            foreach (var name in new[] { "Ruta", "Gráficas", "Observables", "Ayuda" })
            {
                var content = new VisualElement();
                content.AddToClassList("tab-content");
                tabs[name] = content;
                tabsContent.Add(content);
                var b = new Button(() => ShowTab(name)) { text = name };
                b.AddToClassList("tab");
                tabButtons[name] = b;
                tabRow.Add(b);
            }
            BuildPathwayTab(tabs["Ruta"]);
            BuildChartTab(tabs["Gráficas"]);
            BuildObservablesTab(tabs["Observables"]);
            BuildHelpTab(tabs["Ayuda"]);
            ShowTab("Ruta");
        }

        void ShowTab(string name)
        {
            foreach (var kv in tabs) kv.Value.style.display = kv.Key == name ? DisplayStyle.Flex : DisplayStyle.None;
            foreach (var kv in tabButtons) kv.Value.EnableInClassList("tab-active", kv.Key == name);
        }

        // ---------------------------------------------------------------- pestaña Ruta
        void BuildPathwayTab(VisualElement t)
        {
            var names = model.Pathways.ConvertAll(p => p.Name);
            pathwayField = new DropdownField("Ruta", names, 0);
            pathwayField.AddToClassList("dropdown");
            pathwayField.RegisterValueChangedCallback(_ =>
            {
                SelectPathway(model.Pathways[pathwayField.index].Id, false);
                EnsurePlacesVisible();
            });
            t.Add(pathwayField);
            pathwayDesc = Text(t, "", "hint");
            pathwaySummary = Text(t, "", "pw-summary");
            placesRow = new VisualElement();
            placesRow.AddToClassList("wrap-row");
            placesRow.AddToClassList("places-row");
            placesRow.RegisterCallback<PointerEnterEvent>(_ => placesHover = true);
            placesRow.RegisterCallback<PointerLeaveEvent>(_ => placesHover = false);
            t.Add(placesRow);
            var prow = new VisualElement();
            prow.AddToClassList("row");
            var big2 = new Button(() => PresentPathway(pathwayView.Pathway.Id, false)) { text = "Ampliar 2D", tooltip = "Diagrama a pantalla completa para presentar" };
            var big3 = new Button(() => PresentPathway(pathwayView.Pathway.Id, true)) { text = "Ver en 3D", tooltip = "Escena 3D de la ruta dentro de su compartimento" };
            foreach (var b in new[] { big2, big3 }) { b.AddToClassList("btn"); b.AddToClassList("btn-accent"); prow.Add(b); }
            backButton = new Button(GoBack) { text = "← Volver", tooltip = "Volver a la ruta anterior" };
            backButton.AddToClassList("btn");
            backButton.style.display = DisplayStyle.None;
            prow.Add(backButton);
            t.Add(prow);
            pathwayView = new PathwayView();
            pathwayView.ReactionSelected += (r, step) => { ShowReaction(r, step); RevealDetails(); };
            pathwayView.NodeSelected += ShowNode;
            pathwayView.LinkSelected += NavigateTo;
            t.Add(pathwayView);
            var legend = new VisualElement();
            legend.AddToClassList("row");
            legend.AddToClassList("legend");
            foreach (var (dg, txt) in new[] { (0.0, "ΔG ≈ 0 (equilibrio)"), (-8.0, "−8 kJ/mol"), (-25.0, "≤ −25 kJ/mol (paso de control)") })
            {
                var sw = new VisualElement();
                sw.AddToClassList("swatch");
                sw.style.backgroundColor = PathwayView.DeltaGColor(dg);
                legend.Add(sw);
                Text(legend, txt, "hint");
            }
            t.Add(legend);
            Text(t, "Grosor ~ log|flujo| · puntos: sentido del flujo neto · etiquetas naranjas: cosustratos → coproductos · insignias verdes: vitaminas/coenzimas · H⁺ rojo: protones bombeados · «continúa en» / «↔ n»: ir a la ruta enlazada con ese compuesto · Ctrl + rueda: zoom hacia el cursor", "hint");
            reactionDetails = new VisualElement();
            reactionDetails.AddToClassList("details");
            t.Add(reactionDetails);
            SelectPathway(model.Pathways[0].Id, false);
        }

        public void SelectPathway(string id, bool syncDropdown = true)
        {
            var p = model.Pathway(id);
            if (p == null) return;
            if (syncDropdown) pathwayField.SetValueWithoutNotify(p.Name);
            pathwayView.SetPathway(model, p);
            pathwayDesc.text = $"{p.Chapter}. {p.Description}";
            var dp = Didactic.Pathway(p.Id);
            pathwaySummary.text = dp?.Summary != null ? "Ecuación global: " + Format.Ui(dp.Summary) : "";
            pathwaySummary.style.display = dp?.Summary != null ? DisplayStyle.Flex : DisplayStyle.None;
            flux?.SetHighlight(new HashSet<string>(p.Reactions));
            UpdatePlaces(p);
            if (focusOpen && focusView.Pathway != p && FocusHas(id)) OpenFocus(id);
            reactionDetails.Clear();
            Text(reactionDetails, "Selecciona una enzima del diagrama para ver su cinética, su regulación y simular una deficiencia.", "hint");
            selectedReaction = null;
            ShowTab("Ruta");
        }

        int selectedStep = -1;

        void ShowReaction(ReactionInfo r) => ShowReaction(r, selectedReaction == r ? selectedStep : -1);

        void ShowReaction(ReactionInfo r, int step)
        {
            selectedReaction = r;
            selectedStep = step;
            reactionDetails.Clear();
            DetailsHeader();
            var dr = Didactic.Reaction(r.Id);
            var st = dr != null && step >= 0 && step < dr.Steps.Count ? dr.Steps[step] : null;
            Text(reactionDetails, st != null ? st.Label : dr?.Label ?? r.Name, "rx-title");
            if (st != null)
            {
                Text(reactionDetails, $"Paso {step + 1} de {dr.Steps.Count} de «{r.Name}»{(string.IsNullOrEmpty(st.Ec) ? "" : " · EC " + st.Ec)}", "hint");
                Text(reactionDetails, Format.Ui(st.Equation), "equation");
                ChemList(reactionDetails, st.In, st.Out, st.Cofactors, st.Vitamins, st.Protons);
                Text(reactionDetails, "Reacción completa en el modelo (" + r.Enzyme + "):", "hint");
            }
            else
                Text(reactionDetails, $"{r.Enzyme}{(string.IsNullOrEmpty(r.Gene) ? "" : " · gen " + r.Gene)}{(string.IsNullOrEmpty(r.Ec) ? "" : " · EC " + r.Ec)}", "hint");
            Text(reactionDetails, Format.Ui(dr?.Equation ?? r.Equation), "equation");
            if (dr != null && st == null)
            {
                ChemList(reactionDetails, dr.In, dr.Out, dr.Cofactors, dr.Vitamins, dr.Protons);
                if (dr.Cotransport.Count > 0) Text(reactionDetails, "Cotransporte / intercambio: " + string.Join(", ", dr.Cotransport), "hint");
            }
            if (dr != null && dr.Steps.Count > 0)
            {
                var sec = new VisualElement();
                sec.AddToClassList("subsection");
                Text(sec, $"Pasos enzimáticos ({dr.Steps.Count})", "section-title");
                for (int i = 0; i < dr.Steps.Count; i++)
                {
                    var x = dr.Steps[i];
                    int k = i;
                    var b = new Button(() => { pathwayView.SelectReaction(r.Id, k); ShowReaction(r, k); }) { text = $"{i + 1}. {x.Label}{(x.Vitamins.Count > 0 ? "  [" + string.Join(", ", x.Vitamins.ConvertAll(v => v.Split(' ')[0])) + "]" : "")}\n{Format.Ui(x.Equation)}" };
                    b.AddToClassList("step-btn");
                    if (i == step) b.AddToClassList("step-btn-active");
                    sec.Add(b);
                }
                reactionDetails.Add(sec);
            }
            else if (dr != null && dr.Parts.Count > 0)
                Text(reactionDetails, "Componentes: " + string.Join(" · ", dr.Parts), "hint");
            if (!string.IsNullOrEmpty(dr?.Note)) Text(reactionDetails, Format.Ui(dr.Note), "rx-note");
            rxFlux = KeyValue(reactionDetails, "Flujo neto", "µmol/g/min", "Velocidad neta de la reacción (positiva en el sentido escrito)");
            rxDg = KeyValue(reactionDetails, "ΔG", "kJ/mol", "ΔG = ΔG°' + RT ln Q (+ término de membrana). Muy negativo: paso irreversible, candidato a regulación.");
            KeyValue(reactionDetails, "ΔG°'", "kJ/mol", "Energía libre estándar transformada (pH 7)").text = double.IsNaN(r.DG0) ? "—" : Format.Num(r.DG0) + (r.Estimated ? " (estimado)" : "");
            KeyValue(reactionDetails, "Vmax", "µmol/g/min", "Capacidad máxima calibrada").text = Format.Num(r.Vmax * 60);
            if (r.Activators.Count > 0) Text(reactionDetails, "Activadores: " + string.Join(", ", r.Activators), "reg-act");
            if (r.Inhibitors.Count > 0) Text(reactionDetails, "Inhibidores: " + string.Join(", ", r.Inhibitors), "reg-inh");
            if (r.Signals.Count > 0) Text(reactionDetails, "Control hormonal/covalente: " + string.Join(", ", r.Signals), "reg-sig");
            if (!string.IsNullOrEmpty(r.Ref)) Text(reactionDetails, "Referencia: " + r.Ref, "ref");
            if (!string.IsNullOrEmpty(r.Notes)) Text(reactionDetails, r.Notes, "hint");
            stageView?.SelectReaction(r.Id);

            var defSec = new VisualElement();
            defSec.AddToClassList("subsection");
            Text(defSec, "Actividad enzimática (deficiencia genética, inhibidor o inducción)", "section-title");
            rxFactorSlider = new Slider("Factor", -2f, 0.7f) { value = (float)Math.Log10(Math.Max(snap.EnzymeFactors[r.Index], 0.01)) };
            rxFactorSlider.AddToClassList("slider");
            rxFactor = Text(defSec, "", "param-value");
            rxFactorSlider.RegisterValueChangedCallback(e =>
            {
                double f = e.newValue <= -1.99f ? 0 : Math.Pow(10, e.newValue);
                runner.SetEnzymeFactor(r.Id, f);
                rxFactor.text = $"×{Format.Num(f)}";
            });
            defSec.Insert(1, rxFactorSlider);
            rxFactor.text = $"×{Format.Num(snap.EnzymeFactors[r.Index])}";
            var brow = new VisualElement();
            brow.AddToClassList("row");
            var normal = new Button(() => { rxFactorSlider.value = 0; }) { text = "Normal (×1)" };
            var ko = new Button(() => { rxFactorSlider.value = -2; }) { text = "Deficiencia total" };
            var mcaBtn = new Button(() => ComputeControl(r)) { text = "Control de flujo" };
            foreach (var b in new[] { normal, ko, mcaBtn }) { b.AddToClassList("btn"); brow.Add(b); }
            defSec.Add(brow);
            rxControl = new VisualElement();
            defSec.Add(rxControl);
            reactionDetails.Add(defSec);
            UpdateReactionLive();
        }

        void ComputeControl(ReactionInfo target)
        {
            rxControl.Clear();
            Text(rxControl, "Calculando coeficientes de control C^J_E (análisis de control metabólico)…", "hint");
            runner.FluxControl(target.Index, c => pendingControl = (target, c));
        }

        volatile object pendingControlBox;
        (ReactionInfo target, double[] c) pendingControl
        {
            set => pendingControlBox = value;
        }

        void ShowPendingControl()
        {
            if (!(pendingControlBox is ValueTuple<ReactionInfo, double[]> res)) return;
            pendingControlBox = null;
            if (selectedReaction != res.Item1 || rxControl == null) return;
            rxControl.Clear();
            var list = new List<(double c, ReactionInfo r)>();
            for (int k = 0; k < res.Item2.Length; k++) if (!double.IsNaN(res.Item2[k])) list.Add((res.Item2[k], model.Reactions[k]));
            list.Sort((a, b) => Math.Abs(b.c).CompareTo(Math.Abs(a.c)));
            double sum = 0;
            foreach (var x in list) sum += x.c;
            Text(rxControl, $"Enzimas que más controlan el flujo de {res.Item1.Id} (teorema de la suma: Σ = {Format.Num(sum)}):", "hint");
            for (int k = 0; k < Math.Min(8, list.Count); k++)
                KeyValue(rxControl, $"{list[k].r.Id} · {list[k].r.Name}", "", "d ln J / d ln E").text = Format.Num(list[k].c);
        }

        void UpdateReactionLive()
        {
            if (selectedReaction == null || rxFlux == null) return;
            rxFlux.text = Format.Num(snap.Fluxes[selectedReaction.Index] * 60);
            rxDg.text = Format.Num(snap.DeltaG[selectedReaction.Index]);
        }

        // ---------------------------------------------------------------- pestaña Gráficas
        void BuildChartTab(VisualElement t)
        {
            var obsNames = model.Observables.ConvertAll(o => o.Name);
            var addObs = new DropdownField("Añadir observable") { choices = obsNames };
            addObs.AddToClassList("dropdown");
            addObs.RegisterValueChangedCallback(_ =>
            {
                if (addObs.index < 0) return;
                var o = model.Observables[addObs.index];
                chart.AddSeries(0, o.Index, o.Name, o.Unit);
                addObs.SetValueWithoutNotify(null);
            });
            t.Add(addObs);
            var metabolites = model.Species.FindAll(s => s.Kind == "metabolite" || s.Kind == "potential");
            var spNames = metabolites.ConvertAll(s => $"{s.Name} [{s.Id}]");
            var addSp = new DropdownField("Añadir especie") { choices = spNames };
            addSp.AddToClassList("dropdown");
            addSp.RegisterValueChangedCallback(_ =>
            {
                if (addSp.index < 0) return;
                var s = metabolites[addSp.index];
                chart.AddSeries(1, s.Index, s.Name, s.Unit);
                addSp.SetValueWithoutNotify(null);
            });
            t.Add(addSp);
            var presets = new VisualElement();
            presets.AddToClassList("wrap-row");
            void Preset(string name, params string[] ids)
            {
                var b = new Button(() =>
                {
                    chart.ClearSeries();
                    foreach (var id in ids)
                    {
                        int oi = model.ObservableIndex(id);
                        if (oi >= 0) { chart.AddSeries(0, oi, model.Observables[oi].Name, model.Observables[oi].Unit); continue; }
                        int si = model.SpeciesIndex(id);
                        if (si >= 0) chart.AddSeries(1, si, model.Species[si].Name, model.Species[si].Unit);
                    }
                }) { text = name };
                b.AddToClassList("btn");
                presets.Add(b);
            }
            Preset("Glucosa", "glucose_output", "glycogen", "glycolysis", "gluconeogenesis", "g6p");
            Preset("Energía", "atp_adp_c", "dpsi", "o2_consumption", "p_o_ratio", "energy_charge");
            Preset("Redox", "nadh_nad_c", "nadh_nad_m", "nadph_nadp", "lactate_pyruvate", "bhb_acac");
            Preset("Lípidos", "beta_oxidation", "ketone_output", "lipogenesis", "vldl_output", "malcoa");
            Preset("Nitrógeno", "urea_output", "alanine_uptake", "nh4_m", "carbp", "orn_m");
            t.Add(presets);
            chart = new TimeSeriesChart();
            chart.Bind(runner.History);
            t.Add(chart);
            chart.AddSeries(0, model.ObservableIndex("glucose_output"), model.Observables[model.ObservableIndex("glucose_output")].Name, "µmol/g/min");
            chart.AddSeries(0, model.ObservableIndex("atp_adp_c"), model.Observables[model.ObservableIndex("atp_adp_c")].Name, "");
        }

        // ---------------------------------------------------------------- pestaña Observables
        void BuildObservablesTab(VisualElement t)
        {
            observablesList = new VisualElement();
            t.Add(observablesList);
            Text(observablesList, "Salidas del modelo", "section-title");
            foreach (var o in model.Observables) observableLabels.Add((o.Index, KeyValue(observablesList, o.Name, o.Unit, o.Description)));
            Text(observablesList, "Señales (0–1)", "section-title");
            for (int i = 0; i < model.Signals.Count; i++)
                signalLabels.Add((i, KeyValue(observablesList, ModelInfo.SignalName(model.Signals[i]), "", "Señal del módulo de señalización")));
        }

        void BuildHelpTab(VisualElement t)
        {
            Text(t, "Cómo usar el simulador", "section-title");
            Text(t,
                "• Cámara: botón derecho (o Alt + izquierdo) para girar, rueda para acercar hacia el punto bajo el cursor, botón central para desplazar, Inicio para la vista general.\n" +
                "• Al elegir una ruta, «Ocurre en» y los anillos amarillos señalan en la célula dónde transcurre; un clic en el lugar acerca la cámara hasta él.\n" +
                "• Enlaces entre rutas: bajo un producto final, «continúa en …»; bajo un sustrato inicial, «procede de …»; la insignia «↔ n» lista todas las rutas que comparten el compuesto. Al pulsar una se abre esa ruta con el compuesto resaltado; «← Volver» regresa.\n" +
                "• Vista ampliada de una ruta: la rueda acerca hacia el cursor, arrastrar desplaza y Mayús + rueda sube y baja.\n" +
                "• Clic en un orgánulo: su descripción y sus rutas. «Acercar» vuela hasta él.\n" +
                "• Las partículas que viajan entre orgánulos son flujos reales del motor: su densidad es proporcional al flujo y su sentido, al sentido neto. Al elegir una ruta se resaltan sus canales.\n" +
                "• Brillos: crestas mitocondriales proporcional a consumo de O₂; núcleo proporcional a programas génicos; membrana verde = capta glucosa, naranja = la libera; rosetas de glucógeno proporcional a reserva.\n" +
                "• Escenarios: aplican condiciones de sangre portal, hormonas y deficiencias enzimáticas (enfermedades). Los deslizadores de hormonas y de actividad enzimática actúan en tiempo real.\n" +
                "• Diagrama de ruta: color = ΔG real de la reacción (azul: casi en equilibrio; rojo: muy exergónica, típicamente un punto de control). Clic en una enzima para su ficha con referencia al Lehninger.",
                "text");
            Text(t, "Fundamento", "section-title");
            Text(t,
                "Motor en C++: ecuaciones diferenciales con leyes de velocidad modulares reversibles (forma de Haldane, K'eq a partir de ΔG°'), " +
                "regulación alostérica, fosforilación por PKA/AMPK, programas transcripcionales, potencial de membrana mitocondrial dinámico " +
                "y un integrador implícito de Rosenbrock. Teoría: Nelson y Cox, Lehninger Principios de Bioquímica (caps. 13–23). " +
                "Detalles en docs/ del proyecto.", "text");
        }

        // ================================================================ selección de orgánulos
        public void SelectOrganelle(string id, Vector3 point, Transform obj = null)
        {
            selectedOrganelle = id;
            selectedObject = obj;
            selectedPoint = point;
            visuals.Select(id);
            placeLinesUntil = 0;
            var o = model.Organelle(id);
            organelleTitle.text = o != null ? o.Name : id;
            organelleDesc.text = o != null ? o.Description : "";
            organellePathways.Clear();
            focusChips.Clear();
            focusTitle.text = organelleTitle.text;
            if (o == null) return;
            foreach (var pid in o.Pathways)
            {
                var p = model.Pathway(pid);
                if (p == null) continue;
                var b = new Button(() => { SelectPathway(pid); OpenFocus(pid); }) { text = p.Name };
                b.AddToClassList("chip");
                b.style.borderLeftColor = p.Color;
                organellePathways.Add(b);
                var fb = new Button(() => OpenFocus(pid)) { text = p.Name, userData = pid };
                fb.AddToClassList("chip");
                fb.style.borderLeftColor = p.Color;
                focusChips.Add(fb);
            }
            // acercar la cámara y mostrar la ruta principal del orgánulo con sus estructuras
            FocusSelected();
            if (o.Pathways.Count > 0) OpenFocus(o.Pathways[0]);
            else CloseFocus();
        }

        bool FocusHas(string pathwayId)
        {
            var o = selectedOrganelle != null ? model.Organelle(selectedOrganelle) : null;
            return o != null && o.Pathways.Contains(pathwayId);
        }

        Vector3 selectedPoint;
        Transform selectedObject;
        Renderer[] allRenderers;
        readonly List<Renderer> hiddenRenderers = new List<Renderer>();

        /// <summary>En la vista de enfoque oculta los orgánulos pequeños que tapan el seleccionado.</summary>
        void ClearLineOfSight()
        {
            foreach (var r in hiddenRenderers) if (r) r.enabled = true;
            hiddenRenderers.Clear();
            if (!focusOpen || selectedObject == null || Camera.main == null) return;
            allRenderers ??= cellRoot.GetComponentsInChildren<Renderer>();
            var from = Camera.main.transform.position;
            var d = selectedPoint - from;
            float len = d.magnitude;
            if (len < 0.5f) return;
            var ray = new Ray(from, d / len);
            foreach (var r in allRenderers)
            {
                if (!r.enabled || r.transform.IsChildOf(selectedObject)) continue;
                var b = r.bounds;
                if (b.size.magnitude > 7f) continue;                 // membrana, RE, núcleo: no
                b.Expand(0.4f);
                if (b.Contains(selectedPoint)) continue;
                if (b.Contains(from) || b.IntersectRay(ray, out float t) && t < len - 0.3f)
                {
                    r.enabled = false;
                    hiddenRenderers.Add(r);
                }
            }
        }

        void FocusSelected()
        {
            if (selectedOrganelle == null) return;
            float dist = selectedOrganelle switch
            {
                "mitocondria" => 7f, "peroxisoma" => 5f, "lisosoma" => 5f, "gotas_lipidicas" => 8f, "glucogeno" => 10f,
                "membrana" => 45f, "citosol" => 30f, _ => 16f
            };
            cam.FocusOn(selectedPoint, dist, 0.32f);   // FOV 45°: deja el orgánulo en el hueco izquierdo
        }

        public bool IsPointerOverUi()
        {
            if (root?.panel == null) return false;
            var mp = Input.mousePosition;
            var panelPos = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(mp.x, Screen.height - mp.y));
            var picked = root.panel.Pick(panelPos);
            return picked != null && picked != root;
        }

        // ================================================================ actualización
        void OnStateReset()
        {
            runner.CopyLatest(snap);
            for (int k = 0; k < paramControls.Count; k++)
            {
                var (p, s, t, l) = paramControls[k];
                double v = snap.Parameters[k];
                if (t != null) t.SetValueWithoutNotify(v > 0.5);
                if (s != null)
                {
                    s.SetValueWithoutNotify(p.Log ? (float)Math.Log10(Math.Max(v, 1e-6)) : (float)v);
                    l.text = $"{Format.Num(v)} {p.Unit}";
                }
            }
            if (selectedReaction != null) ShowReaction(selectedReaction);
        }

        string CurrentScenarioId() => model.Scenarios[Math.Max(0, scenarioField.index)].Id;
        void UpdateScenarioDesc() => scenarioDesc.text = model.Scenarios[Math.Max(0, scenarioField.index)].Description;
        void UpdatePlayButton() => playButton.text = runner.playing ? "Pausa" : "Continuar";

        void UpdateSpeedLabel()
        {
            double s = runner.speed;
            speedLabel.text = s < 60 ? $"{Format.Num(s, 2)} s simulados por segundo" : s < 3600 ? $"{Format.Num(s / 60, 2)} min simulados por segundo" : $"{Format.Num(s / 3600, 2)} h simuladas por segundo";
        }

        void Update()
        {
            if (runner == null || !runner.Ready) return;
            bool fresh = runner.CopyLatest(snap);
            float dt = Time.unscaledDeltaTime;
            fpsSmoothed = Mathf.Lerp(fpsSmoothed, 1f / Mathf.Max(dt, 1e-4f), 0.05f);

            pathwayView.UpdateState(snap, runner.playing ? dt : 0);
            if (focusOpen)
            {
                if (focus3D) stageView?.UpdateState(snap, runner.playing ? dt : 0);
                else focusView.UpdateState(snap, runner.playing ? dt : 0);
                leader.MarkDirtyRepaint();
                if (Input.GetKeyDown(KeyCode.F) && !(root.panel?.focusController?.focusedElement is TextField)) SetFocusMax(!focusMax);
                ClearLineOfSight();
                if (Input.GetKeyDown(KeyCode.Escape)) CloseFocus();
            }
            else if (places.Count > 0) leader.MarkDirtyRepaint();
            chart.Tick(dt);
            ShowPendingControl();

            slowTimer -= dt;
            if (slowTimer <= 0 || fresh && slowTimer <= 0)
            {
                slowTimer = 0.2f;
                timeLabel.text = Format.Time(snap.Time);
                foreach (var (i, l) in indicatorLabels) l.text = Format.Num(snap.Observables[i]);
                if (tabs["Observables"].style.display == DisplayStyle.Flex)
                {
                    foreach (var (i, l) in observableLabels) l.text = Format.Num(snap.Observables[i]);
                    foreach (var (i, l) in signalLabels) l.text = Format.Num(snap.Signals[i]);
                }
                UpdateReactionLive();
                UpdatePlayButton();
                statusLabel.text = $"{fpsSmoothed:0} fps · {flux?.ActiveParticles ?? 0} partículas en GPU · integrador {runner.LastStepWallMs:0.0} ms/paso · {SystemInfo.graphicsDeviceName}";
                if (!string.IsNullOrEmpty(snap.Error))
                {
                    errorLabel.text = "La integración se detuvo: " + snap.Error + ". Pulsa «Reiniciar».";
                    errorLabel.style.display = DisplayStyle.Flex;
                }
                else errorLabel.style.display = DisplayStyle.None;
            }
        }
    }
}

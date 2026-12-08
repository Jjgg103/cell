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
        // vista de enfoque: ruta del orgánulo seleccionado con estructuras, junto al orgánulo en 3D
        VisualElement focusPanel, focusChips, leader;
        Label focusTitle, focusDesc;
        PathwayView focusView;
        bool focusOpen;
        ScrollView rightScroll;

        /// <summary>Desplaza el panel derecho hasta la ficha (metabolito o enzima) recién abierta.</summary>
        void RevealDetails() => reactionDetails.schedule.Execute(() => rightScroll.ScrollTo(reactionDetails)).ExecuteLater(60);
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
            var center = new VisualElement { pickingMode = PickingMode.Ignore };
            center.AddToClassList("center");
            var right = Panel("panel-right");
            root.Add(left); root.Add(center); root.Add(right);

            rightScroll = (ScrollView)right;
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
            var close = new Button(CloseFocus) { text = "×", tooltip = "Cerrar (Esc)" };
            close.AddToClassList("focus-close");
            head.Add(close);
            focusPanel.Add(head);
            focusChips = new VisualElement();
            focusChips.AddToClassList("wrap-row");
            focusPanel.Add(focusChips);
            focusDesc = new Label();
            focusDesc.AddToClassList("hint");
            focusPanel.Add(focusDesc);
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.AddToClassList("focus-scroll");
            focusView = new PathwayView(true, true);
            focusView.ReactionSelected += r => { pathwayView.SelectReaction(r.Id); ShowReaction(r); ShowTab("Ruta"); RevealDetails(); };
            focusView.SpeciesSelected += ShowSpecies;
            scroll.Add(focusView);
            focusPanel.Add(scroll);
            var hint = new Label("Clic en un metabolito: su estructura y concentración · clic en una enzima: cinética y deficiencias (panel derecho) · Esc: cerrar");
            hint.AddToClassList("hint");
            focusPanel.Add(hint);
            center.Add(focusPanel);
            focusPanel.style.display = DisplayStyle.None;
        }

        void OpenFocus(string pathwayId)
        {
            var p = model.Pathway(pathwayId);
            if (p == null) return;
            focusOpen = true;
            focusPanel.style.display = DisplayStyle.Flex;
            focusView.SetPathway(model, p);
            focusDesc.text = $"{p.Chapter}. {p.Description}";
            foreach (var c in focusChips.Children()) c.EnableInClassList("chip-active", (string)c.userData == pathwayId);
            if (pathwayView.Pathway != p) SelectPathway(pathwayId);
        }

        void CloseFocus()
        {
            focusOpen = false;
            focusPanel.style.display = DisplayStyle.None;
            leader.MarkDirtyRepaint();
            ClearLineOfSight();
        }

        void DrawLeader(MeshGenerationContext ctx)
        {
            if (!focusOpen || selectedOrganelle == null || selectedOrganelle == "membrana" || Camera.main == null) return;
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

        // ---------------------------------------------------------------- ficha de metabolito
        void ShowSpecies(SpeciesInfo sp)
        {
            selectedReaction = null;
            reactionDetails.Clear();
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
            var row = new VisualElement();
            row.AddToClassList("row");
            var plot = new Button(() => { chart.AddSeries(1, sp.Index, sp.Name, sp.Unit); ShowTab("Gráficas"); }) { text = "Graficar en el tiempo" };
            plot.AddToClassList("btn");
            row.Add(plot);
            reactionDetails.Add(row);
            ShowTab("Ruta");
            RevealDetails();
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
            Text(head, "Hepatocito", "title");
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
            var whole = new Button(() => { cam.ResetView(); visuals.Select(null); CloseFocus(); }) { text = "Vista general" };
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
            pathwayField.RegisterValueChangedCallback(_ => SelectPathway(model.Pathways[pathwayField.index].Id, false));
            t.Add(pathwayField);
            pathwayDesc = Text(t, "", "hint");
            pathwayView = new PathwayView();
            pathwayView.ReactionSelected += ShowReaction;
            pathwayView.SpeciesSelected += ShowSpecies;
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
            Text(t, "Grosor ~ log|flujo| · puntos: sentido del flujo neto · clic en un metabolito: su estructura · clic en una enzima: detalles", "hint");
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
            flux?.SetHighlight(new HashSet<string>(p.Reactions));
            if (focusOpen && focusView.Pathway != p && FocusHas(id)) OpenFocus(id);
            reactionDetails.Clear();
            Text(reactionDetails, "Selecciona una enzima del diagrama para ver su cinética, su regulación y simular una deficiencia.", "hint");
            selectedReaction = null;
            ShowTab("Ruta");
        }

        void ShowReaction(ReactionInfo r)
        {
            selectedReaction = r;
            reactionDetails.Clear();
            Text(reactionDetails, $"{r.Name}", "rx-title");
            Text(reactionDetails, $"{r.Enzyme}{(string.IsNullOrEmpty(r.Gene) ? "" : " · gen " + r.Gene)}{(string.IsNullOrEmpty(r.Ec) ? "" : " · EC " + r.Ec)}", "hint");
            Text(reactionDetails, r.Equation.Replace("<=>", "⇌").Replace("->", "→"), "equation");
            rxFlux = KeyValue(reactionDetails, "Flujo neto", "µmol/g/min", "Velocidad neta de la reacción (positiva en el sentido escrito)");
            rxDg = KeyValue(reactionDetails, "ΔG", "kJ/mol", "ΔG = ΔG°' + RT ln Q (+ término de membrana). Muy negativo: paso irreversible, candidato a regulación.");
            KeyValue(reactionDetails, "ΔG°'", "kJ/mol", "Energía libre estándar transformada (pH 7)").text = double.IsNaN(r.DG0) ? "—" : Format.Num(r.DG0) + (r.Estimated ? " (estimado)" : "");
            KeyValue(reactionDetails, "Vmax", "µmol/g/min", "Capacidad máxima calibrada").text = Format.Num(r.Vmax * 60);
            if (r.Activators.Count > 0) Text(reactionDetails, "Activadores: " + string.Join(", ", r.Activators), "reg-act");
            if (r.Inhibitors.Count > 0) Text(reactionDetails, "Inhibidores: " + string.Join(", ", r.Inhibitors), "reg-inh");
            if (r.Signals.Count > 0) Text(reactionDetails, "Control hormonal/covalente: " + string.Join(", ", r.Signals), "reg-sig");
            if (!string.IsNullOrEmpty(r.Ref)) Text(reactionDetails, "Referencia: " + r.Ref, "ref");
            if (!string.IsNullOrEmpty(r.Notes)) Text(reactionDetails, r.Notes, "hint");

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
                "• Cámara: botón derecho (o Alt + izquierdo) para girar, rueda para acercar, botón central para desplazar, Inicio para la vista general.\n" +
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
                focusView.UpdateState(snap, runner.playing ? dt : 0);
                leader.MarkDirtyRepaint();
                ClearLineOfSight();
                if (Input.GetKeyDown(KeyCode.Escape)) CloseFocus();
            }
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

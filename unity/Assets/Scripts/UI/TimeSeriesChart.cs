// Gráfica temporal (Painter2D) de hasta 5 series: observables del motor o concentraciones.
// Lee el historial del SimulationRunner (anillo de muestras) a 10 Hz. Cada serie se normaliza a
// su propio rango (autoescala) y la leyenda muestra el valor actual con sus unidades.
using System;
using System.Collections.Generic;
using Cell.Engine;
using Cell.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Cell.UI
{
    public sealed class TimeSeriesChart : VisualElement
    {
        public sealed class Series
        {
            public int Kind;      // 0 observable, 1 especie
            public int Index;
            public string Name, Unit;
            public Color Color;
            public double[] T, Y;
            public int Count;
            public double Min, Max;
            public Label Legend;
        }

        static readonly Color[] Palette =
        {
            new Color(0.35f, 0.75f, 1f), new Color(1f, 0.6f, 0.2f), new Color(0.5f, 0.95f, 0.45f),
            new Color(0.95f, 0.4f, 0.75f), new Color(1f, 0.9f, 0.35f),
        };

        public const int MaxSeries = 5;
        readonly List<Series> series = new List<Series>();
        readonly VisualElement plot, legend;
        readonly Label tMin, tMax, hint;
        History history;
        float refresh;

        public TimeSeriesChart()
        {
            AddToClassList("chart");
            legend = new VisualElement();
            legend.AddToClassList("chart-legend");
            Add(legend);
            plot = new VisualElement();
            plot.AddToClassList("chart-plot");
            plot.generateVisualContent += Draw;
            Add(plot);
            var axis = new VisualElement();
            axis.AddToClassList("chart-axis");
            tMin = new Label(); tMax = new Label();
            var spacer = new VisualElement { style = { flexGrow = 1 } };
            axis.Add(tMin); axis.Add(spacer); axis.Add(tMax);
            Add(axis);
            hint = new Label("Añade series con el selector (observables o especies). Cada curva usa su propia escala.");
            hint.AddToClassList("chart-hint");
            plot.Add(hint);
        }

        public void Bind(History h) => history = h;
        public int Count => series.Count;
        public void ClearSeries() { series.Clear(); legend.Clear(); Refresh(); }

        public void AddSeries(int kind, int index, string name, string unit)
        {
            if (series.Exists(s => s.Kind == kind && s.Index == index)) return;
            if (series.Count >= MaxSeries) RemoveSeries(series[0]);
            var s = new Series
            {
                Kind = kind, Index = index, Name = name, Unit = unit, T = new double[history?.Capacity ?? 4000],
                Y = new double[history?.Capacity ?? 4000],
            };
            s.Color = Palette[Array.FindIndex(Palette, c => !series.Exists(x => x.Color == c)) is int i && i >= 0 ? i : 0];
            s.Legend = new Label { tooltip = "Clic para quitar" };
            s.Legend.AddToClassList("chart-legend-item");
            s.Legend.style.color = s.Color;
            s.Legend.RegisterCallback<ClickEvent>(_ => RemoveSeries(s));
            legend.Add(s.Legend);
            series.Add(s);
            Refresh();
        }

        void RemoveSeries(Series s)
        {
            series.Remove(s);
            legend.Remove(s.Legend);
            Refresh();
        }

        public void Tick(float dt)
        {
            refresh -= dt;
            if (refresh > 0) return;
            refresh = 0.1f;
            Refresh();
        }

        void Refresh()
        {
            hint.style.display = series.Count == 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if (history == null) return;
            double t0 = double.MaxValue, t1 = double.MinValue;
            foreach (var s in series)
            {
                s.Count = history.Read(s.Kind, s.Index, s.T, s.Y);
                s.Min = double.MaxValue; s.Max = double.MinValue;
                for (int i = 0; i < s.Count; i++)
                {
                    if (double.IsNaN(s.Y[i])) continue;
                    s.Min = Math.Min(s.Min, s.Y[i]); s.Max = Math.Max(s.Max, s.Y[i]);
                }
                if (s.Count > 0) { t0 = Math.Min(t0, s.T[0]); t1 = Math.Max(t1, s.T[s.Count - 1]); }
                string cur = s.Count > 0 ? Format.Num(s.Y[s.Count - 1]) : "—";
                string range = s.Count > 1 ? $"  [{Format.Num(s.Min)} – {Format.Num(s.Max)}]" : "";
                s.Legend.text = $"● {s.Name}: {cur} {s.Unit}{range}";
            }
            if (t1 > t0) { tMin.text = Format.Time(t0); tMax.text = Format.Time(t1); }
            else { tMin.text = ""; tMax.text = ""; }
            plot.MarkDirtyRepaint();
        }

        void Draw(MeshGenerationContext ctx)
        {
            var r = plot.contentRect;
            if (r.width < 10 || r.height < 10) return;
            var p = ctx.painter2D;
            // rejilla
            p.strokeColor = new Color(1, 1, 1, 0.08f);
            p.lineWidth = 1;
            for (int k = 1; k < 4; k++)
            {
                float y = r.height * k / 4f;
                p.BeginPath(); p.MoveTo(new Vector2(0, y)); p.LineTo(new Vector2(r.width, y)); p.Stroke();
            }
            double t0 = double.MaxValue, t1 = double.MinValue;
            foreach (var s in series)
                if (s.Count > 0) { t0 = Math.Min(t0, s.T[0]); t1 = Math.Max(t1, s.T[s.Count - 1]); }
            if (!(t1 > t0)) return;
            foreach (var s in series)
            {
                if (s.Count < 2) continue;
                double lo = s.Min, hi = s.Max;
                if (hi - lo < 1e-12 * Math.Max(1, Math.Abs(hi))) { lo -= 0.5 * Math.Max(Math.Abs(lo), 1e-9); hi += 0.5 * Math.Max(Math.Abs(hi), 1e-9); }
                double pad = (hi - lo) * 0.08;
                lo -= pad; hi += pad;
                p.strokeColor = s.Color;
                p.lineWidth = 2f;
                p.lineJoin = LineJoin.Round;
                p.BeginPath();
                // como mucho ~2 puntos por píxel
                int step = Math.Max(1, s.Count / Mathf.Max(1, (int)(r.width * 2)));
                bool first = true;
                for (int i = 0; i < s.Count; i += step)
                {
                    if (double.IsNaN(s.Y[i])) continue;
                    float x = (float)((s.T[i] - t0) / (t1 - t0)) * r.width;
                    float y = r.height - (float)((s.Y[i] - lo) / (hi - lo)) * r.height;
                    if (first) { p.MoveTo(new Vector2(x, y)); first = false; } else p.LineTo(new Vector2(x, y));
                }
                p.Stroke();
            }
        }
    }
}

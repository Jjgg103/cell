// Envoltorio gestionado del motor bioquímico. Un CellEngine no es seguro entre hilos:
// SimulationRunner lo usa exclusivamente desde su hilo de simulación.
using System;

namespace Cell.Engine
{
    public sealed class CellEngine : IDisposable
    {
        IntPtr h;

        public int SpeciesCount { get; }
        public int ReactionCount { get; }
        public int ObservableCount { get; }
        public int SignalCount { get; }
        public string DescriptionJson { get; }

        public static string Version => CellNative.Str(CellNative.cell_version());
        public static string LastError => CellNative.Str(CellNative.cell_last_error());

        /// <summary>Crea el simulador a partir del texto JSON del modelo.</summary>
        public CellEngine(string modelJson)
        {
            h = CellNative.cell_create_from_string(CellNative.Utf8(modelJson));
            if (h == IntPtr.Zero) throw new InvalidOperationException("No se pudo crear el motor: " + LastError);
            SpeciesCount = CellNative.cell_species_count(h);
            ReactionCount = CellNative.cell_reaction_count(h);
            ObservableCount = CellNative.cell_observable_count(h);
            SignalCount = CellNative.cell_signal_count(h);
            DescriptionJson = CellNative.Str(CellNative.cell_describe(h));
        }

        public double Time => CellNative.cell_time(Check());
        public void Reset() => CellNative.cell_reset(Check());

        /// <summary>Avanza dt segundos simulados. Devuelve los pasos del integrador o −1 si falla.</summary>
        public int Advance(double dt, int maxSteps = 100000) => CellNative.cell_advance(Check(), dt, maxSteps);

        public void GetConcentrations(double[] o) => CellNative.cell_get_concentrations(Check(), o, o.Length);
        public void GetFluxes(double[] o) => CellNative.cell_get_fluxes(Check(), o, o.Length);
        public void GetDeltaG(double[] o) => CellNative.cell_get_delta_g(Check(), o, o.Length);
        public void GetSignals(double[] o) => CellNative.cell_get_signals(Check(), o, o.Length);
        public void GetObservables(double[] o) => CellNative.cell_get_observables(Check(), o, o.Length);
        public void SetConcentrations(double[] v) => CellNative.cell_set_concentrations(Check(), v, v.Length);

        public bool SetConcentration(string id, double v) => CellNative.cell_set_concentration(Check(), CellNative.Utf8(id), v) == 1;
        public bool SetParameter(string id, double v) => CellNative.cell_set_parameter(Check(), CellNative.Utf8(id), v) == 1;
        public double GetParameter(string id) => CellNative.cell_get_parameter(Check(), CellNative.Utf8(id));
        public bool SetEnzymeFactor(string reactionOrGene, double f) => CellNative.cell_set_enzyme_factor(Check(), CellNative.Utf8(reactionOrGene), f) == 1;
        public double GetEnzymeFactor(int reaction) => CellNative.cell_get_enzyme_factor(Check(), reaction);
        public bool ApplyScenario(string id) => CellNative.cell_apply_scenario(Check(), CellNative.Utf8(id)) == 1;

        /// <summary>Coeficiente de control de flujo C^J_E (análisis de control metabólico).</summary>
        public double FluxControl(int target, int enzyme, double settle = 1800) => CellNative.cell_flux_control(Check(), target, enzyme, settle);

        IntPtr Check()
        {
            if (h == IntPtr.Zero) throw new ObjectDisposedException(nameof(CellEngine));
            return h;
        }

        public void Dispose()
        {
            if (h != IntPtr.Zero) { CellNative.cell_destroy(h); h = IntPtr.Zero; }
        }

        ~CellEngine() { Dispose(); }
    }
}

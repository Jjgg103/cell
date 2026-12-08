// Ejecuta el motor bioquímico en un hilo propio para que el integrador (Rosenbrock, jacobiano
// denso) nunca bloquee el render. Comunicación con el hilo principal:
//  · órdenes (cambiar escenario, hormonas, enzimas…) → cola concurrente que el hilo de simulación
//    ejecuta entre pasos;
//  · estado → doble búfer de instantáneas: el hilo de simulación escribe en la de reserva y la
//    intercambia bajo un candado; el hilo principal lee siempre la última completa.
//  · historial → anillo de muestras (tiempo, observables, concentraciones) para las gráficas.
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Cell.Engine;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Cell.Simulation
{
    public sealed class Snapshot
    {
        public double Time;
        public double[] Concentrations, Fluxes, DeltaG, Signals, Observables, EnzymeFactors, Parameters;
        public long Version;
        public string Error;

        public Snapshot(int ns, int nr, int nsig, int nobs, int npar)
        {
            Parameters = new double[npar];
            Concentrations = new double[ns]; Fluxes = new double[nr]; DeltaG = new double[nr];
            Signals = new double[nsig]; Observables = new double[nobs]; EnzymeFactors = new double[nr];
        }
    }

    /// <summary>Historial en anillo. Solo el hilo de simulación escribe; la lectura copia bajo candado.</summary>
    public sealed class History
    {
        public readonly int Capacity;
        readonly double[] time;
        readonly double[][] obs, conc;
        int head, count;
        readonly object gate = new object();

        public History(int capacity, int nobs, int nspecies)
        {
            Capacity = capacity;
            time = new double[capacity];
            obs = new double[capacity][];
            conc = new double[capacity][];
            for (int i = 0; i < capacity; i++) { obs[i] = new double[nobs]; conc[i] = new double[nspecies]; }
        }

        public void Clear() { lock (gate) { head = 0; count = 0; } }

        public void Add(double t, double[] o, double[] c)
        {
            lock (gate)
            {
                time[head] = t;
                Array.Copy(o, obs[head], o.Length);
                Array.Copy(c, conc[head], c.Length);
                head = (head + 1) % Capacity;
                if (count < Capacity) count++;
            }
        }

        /// <summary>Copia la serie de un observable (kind 0) o de una especie (kind 1) en orden temporal.</summary>
        public int Read(int kind, int index, double[] tOut, double[] yOut)
        {
            lock (gate)
            {
                int n = Math.Min(count, Math.Min(tOut.Length, yOut.Length));
                int start = (head - n + Capacity) % Capacity;
                for (int k = 0; k < n; k++)
                {
                    int i = (start + k) % Capacity;
                    tOut[k] = time[i];
                    yOut[k] = kind == 0 ? obs[i][index] : conc[i][index];
                }
                return n;
            }
        }
    }

    public sealed class SimulationRunner : MonoBehaviour
    {
        [Tooltip("Segundos simulados por segundo real")]
        public double speed = 60;
        public bool playing = true;
        public string startScenario = "postabsortivo";
        public int historyCapacity = 4000;

        public ModelInfo Model { get; private set; }
        public History History { get; private set; }
        public string LoadError { get; private set; }
        public bool Ready => Model != null && engine != null;
        public double LastStepWallMs { get; private set; }

        CellEngine engine;
        Thread thread;
        volatile bool quit;
        readonly ConcurrentQueue<Action<CellEngine>> commands = new ConcurrentQueue<Action<CellEngine>>();
        Snapshot front, back;
        readonly object swapGate = new object();
        double nextSampleTime;

        /// <summary>Se dispara (en el hilo principal) cuando cambia el escenario o se reinicia.</summary>
        public event Action StateReset;
        volatile bool resetPending;

        void Awake()
        {
            try
            {
                string path = Path.Combine(Application.streamingAssetsPath, "hepatocyte.json");
                engine = new CellEngine(File.ReadAllText(path));
                Model = ModelInfo.FromJson(engine.DescriptionJson);
                int ns = engine.SpeciesCount, nr = engine.ReactionCount, nsig = engine.SignalCount, nobs = engine.ObservableCount;
                int npar = Model.Parameters.Count;
                front = new Snapshot(ns, nr, nsig, nobs, npar);
                back = new Snapshot(ns, nr, nsig, nobs, npar);
                History = new History(historyCapacity, nobs, ns);
                if (!string.IsNullOrEmpty(startScenario) && !engine.ApplyScenario(startScenario))
                    Debug.LogWarning("Escenario inicial no válido: " + CellEngine.LastError);
                Capture(front);
                Debug.Log($"Motor del hepatocito {CellEngine.Version}: {ns} especies, {nr} reacciones, {Model.Pathways.Count} rutas");
            }
            catch (Exception e)
            {
                LoadError = e.Message;
                Debug.LogError("No se pudo iniciar el motor: " + e);
                engine?.Dispose();
                engine = null;
            }
        }

        void OnEnable()
        {
            if (engine == null || thread != null) return;
            quit = false;
            thread = new Thread(Loop) { IsBackground = true, Name = "Simulación hepatocito" };
            thread.Start();
        }

        void OnDisable()
        {
            quit = true;
            thread?.Join(2000);
            thread = null;
        }

        void OnDestroy()
        {
            OnDisable();
            engine?.Dispose();
            engine = null;
        }

        void Update()
        {
            if (resetPending) { resetPending = false; StateReset?.Invoke(); }
        }

        /// <summary>Crea una instantánea vacía con las dimensiones del modelo.</summary>
        public Snapshot NewSnapshot() => new Snapshot(front.Concentrations.Length, front.Fluxes.Length, front.Signals.Length, front.Observables.Length, front.Parameters.Length);

        /// <summary>
        /// Copia la última instantánea completa en dst (bajo el candado del intercambio, de modo que el hilo
        /// de simulación nunca escribe en lo que se está leyendo). Devuelve false si no hay versión nueva.
        /// </summary>
        public bool CopyLatest(Snapshot dst)
        {
            lock (swapGate)
            {
                if (dst.Version == front.Version && dst.Version != 0) return false;
                dst.Time = front.Time;
                dst.Version = front.Version;
                dst.Error = front.Error;
                Array.Copy(front.Concentrations, dst.Concentrations, dst.Concentrations.Length);
                Array.Copy(front.Fluxes, dst.Fluxes, dst.Fluxes.Length);
                Array.Copy(front.DeltaG, dst.DeltaG, dst.DeltaG.Length);
                Array.Copy(front.Signals, dst.Signals, dst.Signals.Length);
                Array.Copy(front.Observables, dst.Observables, dst.Observables.Length);
                Array.Copy(front.EnzymeFactors, dst.EnzymeFactors, dst.EnzymeFactors.Length);
                Array.Copy(front.Parameters, dst.Parameters, dst.Parameters.Length);
                return true;
            }
        }

        // ---------------------------------------------------------------- órdenes
        public void Enqueue(Action<CellEngine> cmd) => commands.Enqueue(cmd);
        public void SetParameter(string id, double v) => Enqueue(e => e.SetParameter(id, v));
        public void SetEnzymeFactor(string reactionOrGene, double f) => Enqueue(e => e.SetEnzymeFactor(reactionOrGene, f));
        public void SetConcentration(string id, double v) => Enqueue(e => e.SetConcentration(id, v));

        public void ApplyScenario(string id) => Enqueue(e =>
        {
            e.Reset();
            if (!e.ApplyScenario(id)) Debug.LogWarning("Escenario: " + CellEngine.LastError);
            AfterReset();
        });

        public void ResetState() => Enqueue(e => { e.Reset(); AfterReset(); });

        /// <summary>Calcula C^J_E de todas las enzimas sobre una reacción (lento: se ejecuta en el hilo de simulación).</summary>
        public void FluxControl(int target, Action<double[]> done) => Enqueue(e =>
        {
            var c = new double[e.ReactionCount];
            for (int k = 0; k < c.Length; k++) c[k] = e.FluxControl(target, k, 1200);
            done(c);
        });

        void AfterReset()
        {
            History.Clear();
            nextSampleTime = 0;
            resetPending = true;
        }

        // ---------------------------------------------------------------- hilo de simulación
        void Capture(Snapshot s)
        {
            s.Time = engine.Time;
            engine.GetConcentrations(s.Concentrations);
            engine.GetFluxes(s.Fluxes);
            engine.GetDeltaG(s.DeltaG);
            engine.GetSignals(s.Signals);
            engine.GetObservables(s.Observables);
            for (int k = 0; k < s.EnzymeFactors.Length; k++) s.EnzymeFactors[k] = engine.GetEnzymeFactor(k);
            for (int k = 0; k < s.Parameters.Length; k++) s.Parameters[k] = engine.GetParameter(Model.Parameters[k].Id);
        }

        void Loop()
        {
            var clock = Stopwatch.StartNew();
            double lastWall = clock.Elapsed.TotalSeconds;
            long version = 0;
            const double frame = 1.0 / 60.0;
            while (!quit)
            {
                double now = clock.Elapsed.TotalSeconds;
                double wallDt = Math.Min(now - lastWall, 0.1);   // si el sistema se congela, no saltar horas
                lastWall = now;

                bool changed = false;
                while (commands.TryDequeue(out var cmd))
                {
                    try { cmd(engine); } catch (Exception e) { Debug.LogException(e); }
                    changed = true;
                }

                string error = null;
                if (playing && speed > 0)
                {
                    var t0 = clock.Elapsed.TotalMilliseconds;
                    int steps = engine.Advance(speed * wallDt, 200000);
                    LastStepWallMs = clock.Elapsed.TotalMilliseconds - t0;
                    if (steps < 0) { error = CellEngine.LastError; playing = false; }
                    changed = true;
                }

                if (changed)
                {
                    Capture(back);
                    back.Error = error;
                    back.Version = ++version;
                    // Muestreo del historial: ~25 muestras por segundo real a cualquier velocidad.
                    if (back.Time >= nextSampleTime)
                    {
                        History.Add(back.Time, back.Observables, back.Concentrations);
                        nextSampleTime = back.Time + Math.Max(0.5, speed / 25.0);
                    }
                    lock (swapGate) { var t = front; front = back; back = t; }
                }

                double spent = clock.Elapsed.TotalSeconds - now;
                if (spent < frame) Thread.Sleep((int)((frame - spent) * 1000));
            }
        }
    }
}

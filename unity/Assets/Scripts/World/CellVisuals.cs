// Traduce el estado del motor al aspecto de los orgánulos (cada fotograma, sin asignaciones):
//  · crestas mitocondriales: brillo ∝ consumo de O₂ (cadena respiratoria); membrana externa
//    teñida según ΔΨm;
//  · núcleo: brillo ∝ programas transcripcionales (ayuno / lipogénico);
//  · retículo liso: G6Pasa + HMG-CoA reductasa + CYP2E1;  Golgi: secreción de VLDL;
//  · gotas lipídicas: tamaño ∝ (TAG)^(1/3);  membrana plasmática: verde si capta glucosa,
//    naranja si la libera;  canalículo: secreción de colesterol.
// Los valores de referencia son los del estado postabsortivo calibrado (docs/calibracion.md).
using System.Collections.Generic;
using Cell.Engine;
using Cell.Simulation;
using UnityEngine;

namespace Cell.World
{
    public sealed class CellVisuals : MonoBehaviour
    {
        readonly List<Renderer> cristae = new List<Renderer>(), mitoOuter = new List<Renderer>(), nucleus = new List<Renderer>(),
            ser = new List<Renderer>(), golgi = new List<Renderer>(), membrane = new List<Renderer>(), canal = new List<Renderer>(),
            peroxisomes = new List<Renderer>();
        readonly List<Transform> droplets = new List<Transform>();
        // orgánulos sin brillo de actividad propio: solo se iluminan al resaltarlos
        readonly Dictionary<string, List<Renderer>> plain = new Dictionary<string, List<Renderer>>();
        static readonly HashSet<string> Animated = new HashSet<string> { "mitocondria", "nucleo", "rel", "golgi", "membrana", "canaliculo", "peroxisoma" };
        readonly List<Vector3> dropletScale = new List<Vector3>();
        MaterialPropertyBlock mpb;
        ModelInfo model;
        int oO2, oDpsi, oVldl, oGlc, oBeta, oEtoh, sTag, rG6p, rHmgcr, rCyp, rChol, sigGng, sigLipo;
        double tag0;
        readonly HashSet<string> selected = new HashSet<string>();
        float t;

        public void Init(ModelInfo m, Transform root)
        {
            model = m;
            mpb = new MaterialPropertyBlock();
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                var tag = r.GetComponentInParent<OrganelleTag>();
                string id = tag ? tag.organelleId : "";
                if (r.name == "Crestas") cristae.Add(r);
                else if (id == "mitocondria") mitoOuter.Add(r);
                else if (id == "nucleo" && r.gameObject == tag.gameObject) nucleus.Add(r);
                else if (id == "rel") ser.Add(r);
                else if (id == "golgi") golgi.Add(r);
                else if (id == "membrana") membrane.Add(r);
                else if (id == "canaliculo") canal.Add(r);
                else if (id == "peroxisoma") peroxisomes.Add(r);
                else if (id == "gotas_lipidicas") { droplets.Add(r.transform); dropletScale.Add(r.transform.localScale); }
                if (id != "" && !Animated.Contains(id))
                {
                    if (!plain.TryGetValue(id, out var l)) plain[id] = l = new List<Renderer>();
                    l.Add(r);
                }
            }
            oO2 = m.ObservableIndex("o2_consumption"); oDpsi = m.ObservableIndex("dpsi"); oVldl = m.ObservableIndex("vldl_output");
            oGlc = m.ObservableIndex("glucose_output"); oBeta = m.ObservableIndex("beta_oxidation"); oEtoh = m.ObservableIndex("ethanol_oxidation");
            sTag = m.SpeciesIndex("tag");
            tag0 = sTag >= 0 ? m.Species[sTag].Initial : 1;
            rG6p = m.ReactionIndex("G6PASE"); rHmgcr = m.ReactionIndex("HMGCR"); rCyp = m.ReactionIndex("CYP2E1"); rChol = m.ReactionIndex("CHOL_OUT");
            sigGng = m.Signals.IndexOf("gng_gene"); sigLipo = m.Signals.IndexOf("lipo_gene");
        }

        /// <summary>Orgánulo seleccionado (se resalta con un pulso); null para ninguno.</summary>
        public void Select(string organelleId) => Select(organelleId == null ? null : new[] { organelleId });

        /// <summary>Orgánulos resaltados con un pulso (los lugares donde transcurre una ruta).</summary>
        public void Select(IEnumerable<string> organelleIds)
        {
            selected.Clear();
            if (organelleIds != null) foreach (var id in organelleIds) if (id != null) selected.Add(id);
        }

        static double At(double[] a, int i) => i >= 0 && i < a.Length ? a[i] : 0;

        public void Apply(Snapshot s)
        {
            if (s == null || model == null) return;
            t += Time.deltaTime;
            double o2 = At(s.Observables, oO2) / 1.8;                     // referencia postabsortiva ≈ 1,8 µmol/g/min
            double dpsi = At(s.Observables, oDpsi);
            Set(cristae, (float)o2 * 0.9f, "mitocondria");
            SetTint(mitoOuter, Mathf.Clamp01((float)(dpsi - 90) / 90f), new Color(1f, 0.85f, 0.3f), "mitocondria");
            Set(nucleus, (float)System.Math.Max(At(s.Signals, sigGng), At(s.Signals, sigLipo)) * 1.4f, "nucleo");
            double serFlux = (System.Math.Abs(At(s.Fluxes, rG6p)) + System.Math.Abs(At(s.Fluxes, rHmgcr)) * 20 + System.Math.Abs(At(s.Fluxes, rCyp))) * 60;
            Set(ser, (float)serFlux * 1.2f, "rel");
            Set(golgi, (float)(At(s.Observables, oVldl) / 0.036) * 0.6f, "golgi");
            Set(canal, (float)(System.Math.Abs(At(s.Fluxes, rChol)) / 4e-5) * 0.5f, "canaliculo");
            Set(peroxisomes, 0.2f + (float)At(s.Observables, oEtoh) * 0.3f, "peroxisoma");

            double glc = At(s.Observables, oGlc);
            SetTint(membrane, Mathf.Clamp01((float)System.Math.Abs(glc) / 0.5f), glc >= 0 ? new Color(1f, 0.55f, 0.15f) : new Color(0.3f, 1f, 0.45f), "membrana");

            foreach (var kv in plain)
            {
                if (selected.Contains(kv.Key)) Set(kv.Value, 0.3f, kv.Key);
                else foreach (var r in kv.Value) if (r.HasPropertyBlock()) r.SetPropertyBlock(null);
            }

            if (sTag >= 0 && tag0 > 0)
            {
                float k = Mathf.Pow((float)(s.Concentrations[sTag] / tag0), 1f / 3f);
                k = Mathf.Clamp(k, 0.3f, 2.5f);
                for (int i = 0; i < droplets.Count; i++) droplets[i].localScale = dropletScale[i] * k;
            }
        }

        float Highlight(string id) => selected.Contains(id) ? 0.8f + 0.6f * Mathf.Sin(t * 5f) : 0f;

        void Set(List<Renderer> rs, float activity, string id)
        {
            mpb.Clear();
            mpb.SetFloat("_Activity", Mathf.Clamp(activity, 0f, 3f) + Highlight(id));
            foreach (var r in rs) r.SetPropertyBlock(mpb);
        }

        void SetTint(List<Renderer> rs, float activity, Color tint, string id)
        {
            mpb.Clear();
            mpb.SetFloat("_Activity", Mathf.Clamp(activity, 0f, 3f) + Highlight(id));
            mpb.SetColor("_Tint", tint);
            foreach (var r in rs) r.SetPropertyBlock(mpb);
        }
    }
}

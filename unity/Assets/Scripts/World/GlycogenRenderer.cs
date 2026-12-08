// Rosetas de glucógeno (partículas α, Lehninger cap. 15.5) dibujadas con instanciado por GPU:
// el número visible es proporcional a la concentración de glucógeno del motor. Miles de gránulos
// cuestan unas pocas llamadas de dibujo (Graphics.RenderMeshInstanced, 1023 instancias por lote).
using System.Collections.Generic;
using Cell.Simulation;
using UnityEngine;

namespace Cell.World
{
    public sealed class GlycogenRenderer : MonoBehaviour
    {
        public int maxGranules = 5000;
        [Tooltip("Concentración (mM de glucosa) que llena todos los gránulos")] public float fullScale = 400f;

        Mesh mesh;
        Material mat;
        Matrix4x4[] matrices;
        int visible;
        float shown;
        MaterialPropertyBlock mpb;

        public void Init(Transform cellRoot, int seed = 11)
        {
            mesh = ProceduralMeshes.Icosphere(1, 0.25f, 4f, seed, "Roseta de glucógeno");
            mat = CellMaterials.Organelle("glucogeno", new Color(1f, 0.93f, 0.55f), new Color(0.9f, 0.7f, 0.1f), 0.4f, 0.5f);
            mat.enableInstancing = true;
            mpb = new MaterialPropertyBlock();
            var anchors = new List<AnchorPoint>();
            foreach (var a in cellRoot.GetComponentsInChildren<AnchorPoint>(true)) if (a.anchorId == "glucogeno") anchors.Add(a);
            var rng = new System.Random(seed);
            matrices = new Matrix4x4[maxGranules];
            for (int i = 0; i < maxGranules; i++)
            {
                // los gránulos se agrupan en nubes alrededor de los anclajes (y del REL)
                var a = anchors.Count > 0 ? anchors[i % anchors.Count] : null;
                Vector3 c = a ? a.transform.position : cellRoot.position;
                Vector3 g = new Vector3(Gauss(rng), Gauss(rng), Gauss(rng)) * (a ? a.radius * 1.6f : 4f);
                float s = 0.09f + (float)rng.NextDouble() * 0.09f;
                matrices[i] = Matrix4x4.TRS(c + g, Random.rotationUniform, Vector3.one * s);
            }
        }

        static float Gauss(System.Random r)
        {
            double u1 = 1.0 - r.NextDouble(), u2 = r.NextDouble();
            return (float)(System.Math.Sqrt(-2.0 * System.Math.Log(u1)) * System.Math.Cos(2 * System.Math.PI * u2));
        }

        public void Apply(Snapshot s, int glycogenIndex, int gsIndex, int gpIndex)
        {
            if (s == null || glycogenIndex < 0 || matrices == null) return;
            float target = Mathf.Clamp01((float)s.Concentrations[glycogenIndex] / fullScale) * maxGranules;
            shown = Mathf.Lerp(shown, target, 1f - Mathf.Exp(-Time.deltaTime * 4f));
            visible = Mathf.Clamp(Mathf.RoundToInt(shown), 0, maxGranules);
            // brillo: recambio (síntesis + degradación) del glucógeno
            float turnover = gsIndex >= 0 && gpIndex >= 0 ? (float)(System.Math.Abs(s.Fluxes[gsIndex]) + System.Math.Abs(s.Fluxes[gpIndex])) * 60f : 0;
            mpb.SetFloat("_Activity", Mathf.Clamp(turnover * 1.5f, 0.05f, 2.5f));
        }

        void Update()
        {
            if (visible <= 0 || mesh == null) return;
            var rp = new RenderParams(mat) { matProps = mpb, receiveShadows = true };
            for (int start = 0; start < visible; start += 1023)
                Graphics.RenderMeshInstanced(rp, mesh, 0, matrices, Mathf.Min(1023, visible - start), start);
        }
    }
}

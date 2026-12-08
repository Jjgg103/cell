// Tráfico metabólico visible: partículas en GPU que viajan entre orgánulos con densidad
// proporcional al flujo de la reacción de cada canal ("channels" del modelo).
//  · Compute shader (Resources/Shaders/FluxParticles.compute): integra las posiciones en GPU.
//  · Sombreador Cell/FluxParticle: genera quads orientados a la cámara desde SV_VertexID.
//  · Graphics.RenderPrimitives: una sola llamada de dibujo para todas las partículas.
// La CPU solo sube cada fotograma la tabla de canales (≈ 18 × 48 bytes).
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Cell.Engine;
using Cell.Simulation;
using UnityEngine;

namespace Cell.World
{
    public sealed class FluxParticleSystem : MonoBehaviour
    {
        [Tooltip("Partículas reservadas por canal")] public int poolPerChannel = 1024;
        [Tooltip("Partículas por (µmol/g/min × ganancia del canal)")] public float density = 4f;
        public float particleSize = 0.16f;
        public float baseSpeed = 0.22f;

        [StructLayout(LayoutKind.Sequential)]
        struct ChannelGpu
        {
            public int fromStart, fromCount, toStart, toCount;
            public Vector4 color;
            public float active, dir, speed, size;
        }

        ComputeShader cs;
        Material mat;
        ComputeBuffer particles, channelBuf, anchorBuf;
        ChannelGpu[] channels;
        float[] smoothedActive;
        List<ChannelInfo> infos;
        int kernel;
        HashSet<string> highlight;
        public bool Supported { get; private set; }
        public int ActiveParticles { get; private set; }

        public void Init(ModelInfo model, Transform cellRoot)
        {
            Supported = SystemInfo.supportsComputeShaders;
            if (!Supported) { Debug.LogWarning("La GPU no admite compute shaders: se desactivan las partículas de flujo."); return; }
            cs = Resources.Load<ComputeShader>("Shaders/FluxParticles");
            mat = new Material(Resources.Load<Shader>("Shaders/FluxParticle")) { name = "Partículas de flujo" };
            kernel = cs.FindKernel("Update");

            // Anclajes agrupados por id
            var groups = new Dictionary<string, List<AnchorPoint>>();
            foreach (var a in cellRoot.GetComponentsInChildren<AnchorPoint>(true))
            {
                if (!groups.TryGetValue(a.anchorId, out var l)) groups[a.anchorId] = l = new List<AnchorPoint>();
                l.Add(a);
            }
            var anchors = new List<Vector4>();
            var ranges = new Dictionary<string, (int start, int count)>();
            foreach (var kv in groups)
            {
                ranges[kv.Key] = (anchors.Count, kv.Value.Count);
                foreach (var a in kv.Value)
                {
                    var p = a.transform.position;
                    anchors.Add(new Vector4(p.x, p.y, p.z, a.radius * a.transform.lossyScale.x));
                }
            }
            if (anchors.Count == 0) anchors.Add(Vector4.zero);

            infos = model.Channels;
            channels = new ChannelGpu[Mathf.Max(1, infos.Count)];
            smoothedActive = new float[channels.Length];
            for (int i = 0; i < infos.Count; i++)
            {
                var c = infos[i];
                ranges.TryGetValue(c.From, out var f);
                ranges.TryGetValue(c.To, out var t);
                if (f.count == 0 || t.count == 0) Debug.LogWarning($"Canal {c.Id}: faltan anclajes '{c.From}' o '{c.To}'");
                channels[i] = new ChannelGpu
                {
                    fromStart = f.start, fromCount = f.count, toStart = t.start, toCount = t.count,
                    color = c.Color, size = particleSize, speed = baseSpeed, dir = 1,
                };
            }

            int total = channels.Length * poolPerChannel;
            particles = new ComputeBuffer(total, 48);
            particles.SetData(new byte[total * 48]);
            channelBuf = new ComputeBuffer(channels.Length, Marshal.SizeOf<ChannelGpu>());
            anchorBuf = new ComputeBuffer(anchors.Count, 16);
            anchorBuf.SetData(anchors);
            cs.SetBuffer(kernel, "_Particles", particles);
            cs.SetBuffer(kernel, "_Channels", channelBuf);
            cs.SetBuffer(kernel, "_Anchors", anchorBuf);
            cs.SetInt("_Pool", poolPerChannel);
            cs.SetInt("_ChannelCount", channels.Length);
            mat.SetBuffer("_Particles", particles);
        }

        /// <summary>Resalta los canales cuyas reacciones pertenecen a la ruta seleccionada (null = todos).</summary>
        public void SetHighlight(HashSet<string> reactions) => highlight = reactions;

        /// <summary>Actualiza densidades y sentidos a partir de la última instantánea.</summary>
        public void Apply(Snapshot s)
        {
            if (!Supported || s == null || infos == null) return;
            float dt = Time.deltaTime;
            int sum = 0;
            for (int i = 0; i < infos.Count; i++)
            {
                var c = infos[i];
                double v = c.ReactionIndex >= 0 ? s.Fluxes[c.ReactionIndex] : 0;
                float rate = (float)System.Math.Abs(v) * 60f;          // µmol/g/min
                float target = Mathf.Min(poolPerChannel, rate * c.Gain * density);
                if (rate > 1e-5f) target = Mathf.Max(target, 2f);
                smoothedActive[i] = Mathf.Lerp(smoothedActive[i], target, 1f - Mathf.Exp(-dt * 3f));
                bool on = highlight == null || highlight.Contains(c.Reaction);
                var col = c.Color;
                col.a = on ? 1f : 0.18f;
                channels[i].color = col;
                channels[i].size = particleSize * (on && highlight != null ? 1.5f : 1f);
                channels[i].active = smoothedActive[i];
                channels[i].dir = v >= 0 ? 1f : -1f;
                channels[i].speed = baseSpeed * (0.7f + 0.3f * Mathf.Log10(1f + rate * c.Gain));
                sum += (int)smoothedActive[i];
            }
            ActiveParticles = sum;
        }

        void Update()
        {
            if (!Supported || particles == null) return;
            channelBuf.SetData(channels);
            cs.SetFloat("_DeltaTime", Time.deltaTime);
            cs.SetFloat("_Time", Time.time);
            int total = channels.Length * poolPerChannel;
            cs.Dispatch(kernel, (total + 255) / 256, 1, 1);
            var rp = new RenderParams(mat)
            {
                worldBounds = new Bounds(Vector3.zero, Vector3.one * 200f),
                shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off,
                receiveShadows = false,
            };
            Graphics.RenderPrimitives(rp, MeshTopology.Triangles, total * 6, 1);
        }

        void OnDestroy()
        {
            particles?.Release();
            channelBuf?.Release();
            anchorBuf?.Release();
        }
    }
}

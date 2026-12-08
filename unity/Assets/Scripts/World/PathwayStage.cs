// Escena 3D de una ruta metabólica dentro de su compartimento. Se construye a partir del mismo
// grafo que el diagrama 2D (PathwayGraph) y se dibuja con una cámara propia en una RenderTexture
// que la interfaz muestra en la vista de presentación (las etiquetas las pone la interfaz encima).
//  · Compartimentos: volúmenes translúcidos apilados (sangre, citosol, espacio intermembrana,
//    matriz) separados por bicapas lipídicas (cabezas polares instanciadas).
//  · Metabolitos: tarjetas con la estructura química orientadas siempre hacia la cámara.
//  · Reacciones: tubos con punta de flecha; el color sigue al ΔG y las partículas avanzan en el
//    sentido del flujo neto, más densas y rápidas cuanto mayor es el flujo.
//  · Enzimas: proteínas globulares en el centro de cada reacción; las de membrana (transportadores,
//    complejos respiratorios, ATP sintasa) atraviesan la bicapa.
//  · Cosustratos y coproductos: arcos que salen del plano de la ruta hacia la cámara (ATP → ADP,
//    NAD⁺ → NADH, CO₂…), con sus propias partículas.
//  · Bombas de protones: corrientes de H⁺ (rojas) que cruzan la membrana interna en el sentido real.
using System;
using System.Collections.Generic;
using Cell.Engine;
using Cell.Simulation;
using Cell.UI;
using UnityEngine;

namespace Cell.World
{
    public sealed class PathwayStage : MonoBehaviour
    {
        public const int Layer = 30;
        const float SX = 3.1f, SY = 2.45f, Depth = 3.4f;
        static readonly Vector3 Origin = new Vector3(0, -3000, 0);

        public Camera Cam { get; private set; }
        public RenderTexture Texture { get; private set; }
        public PathwayGraph Graph => graph;

        // cámara orbital propia
        public float yaw = -16f, pitch = 10f, distance = 30f;
        public Vector3 target;
        public bool autoRotate;
        /// <summary>Fracción del ancho de la imagen tapada a la izquierda (leyenda de enzimas).</summary>
        public float LeftInset;
        float goalYaw, goalPitch, goalDistance;
        Vector3 goalTarget;

        Transform root;
        PathwayGraph graph;
        float cx, cy, halfW, halfH;
        readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();
        readonly List<Transform> cards = new List<Transform>();
        Mesh sphere, cone;
        Material particleMat, lipidMat;
        readonly List<Matrix4x4> lipids = new List<Matrix4x4>();

        /// <summary>Recorrido animado: partículas de una reacción a lo largo de una curva.</summary>
        sealed class Path
        {
            public Vector3[] Pts;
            public float Length;
            public int Reaction;
            public float Gain = 1;
            public Color Tint;           // a: 0 → color de ΔG
            public bool Forward = true;  // sentido de la curva respecto al sentido escrito de la reacción
            public float Size = 0.16f;
        }

        sealed class EdgeVisual
        {
            public GraphEdge Edge;
            public List<Material> Tubes = new List<Material>();
            public List<Transform> Arrows = new List<Transform>();
            public List<(Transform t, bool forwardTip)> ArrowTips = new List<(Transform, bool)>();
            public Transform Protein;
            public Material ProteinMat;
        }

        readonly List<Path> paths = new List<Path>();
        readonly List<EdgeVisual> edges = new List<EdgeVisual>();
        Snapshot snap;
        float phase;

        /// <summary>Anclajes de las etiquetas que dibuja la interfaz encima de la imagen.</summary>
        public readonly List<(string kind, object data, Vector3 world)> Anchors = new List<(string, object, Vector3)>();

        public static PathwayStage Create()
        {
            var go = new GameObject("Escena 3D de la ruta");
            go.transform.position = Origin;
            var st = go.AddComponent<PathwayStage>();
            st.Init();
            return st;
        }

        void Init()
        {
            root = new GameObject("Contenido").transform;
            root.SetParent(transform, false);
            var camGo = new GameObject("Cámara de la ruta");
            camGo.transform.SetParent(transform, false);
            Cam = camGo.AddComponent<Camera>();
            Cam.cullingMask = 1 << Layer;
            Cam.clearFlags = CameraClearFlags.SolidColor;
            Cam.backgroundColor = new Color(0.025f, 0.03f, 0.055f, 1f);
            Cam.fieldOfView = 38f;
            Cam.nearClipPlane = 0.2f;
            Cam.farClipPlane = 400f;
            Cam.allowHDR = false;
            Cam.allowMSAA = true;
            Cam.enabled = false;
            if (Camera.main != null) Camera.main.cullingMask &= ~(1 << Layer);

            var light = new GameObject("Luz de la ruta").AddComponent<Light>();
            light.transform.SetParent(transform, false);
            light.type = LightType.Directional;
            light.intensity = 0.9f;
            light.cullingMask = 1 << Layer;
            light.transform.rotation = Quaternion.Euler(35, -25, 0);

            sphere = ProceduralMeshes.Icosphere(1, 0f, 1f, 0, "Partícula");
            cone = Cone(14);
            particleMat = NewUnlit(Color.white, null, additive: true);
            particleMat.enableInstancing = true;
            owned.Remove(particleMat);   // permanente: no se destruye al cambiar de ruta
            lipidMat = new Material(CellMaterials.OrganelleShader) { enableInstancing = true, name = "Cabezas polares" };
            lipidMat.SetColor("_Color", new Color(0.95f, 0.8f, 0.45f));
            lipidMat.SetColor("_EmissionColor", new Color(0.35f, 0.25f, 0.08f));
            lipidMat.SetFloat("_Activity", 0.6f);
            lipidMat.SetFloat("_Pulse", 0f);
        }

        public void SetActive(bool on)
        {
            Cam.enabled = on;
            enabled = on;
        }

        /// <summary>Ajusta la RenderTexture al tamaño en píxeles del panel que la muestra.</summary>
        public void Resize(int w, int h)
        {
            w = Mathf.Clamp(w, 64, 4096); h = Mathf.Clamp(h, 64, 4096);
            if (Texture != null && Texture.width == w && Texture.height == h) return;
            if (Texture != null) { Cam.targetTexture = null; Texture.Release(); Destroy(Texture); }
            Texture = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4, name = "Ruta 3D" };
            Texture.Create();
            Cam.targetTexture = Texture;
            Cam.aspect = (float)w / h;
            if (graph != null) ResetView();   // reencuadrar al cambiar el tamaño del panel
        }

        // ================================================================= construcción
        Vector3 W(Vector2 g) => new Vector3((g.x - cx) * SX, -(g.y - cy) * SY, 0);

        public void Build(PathwayGraph g)
        {
            Clear();
            graph = g;
            if (g == null) return;
            var b = g.Bounds;
            cx = b.center.x; cy = b.center.y;
            halfW = (b.width * 0.5f + 1.1f) * SX;
            halfH = (b.height * 0.5f + 0.9f) * SY;

            BuildBands(g);

            foreach (var n in g.Nodes.Values) BuildCard(n);
            foreach (var e in g.Edges) BuildEdge(g, e);
            foreach (var (a, bn, loop, r) in g.Loops)
            {
                var pa = W(a.Pos); var pb = W(bn.Pos);
                var mid = (pa + pb) * 0.5f;
                var o = g.Center.HasValue ? (mid - W(g.Center.Value)).normalized : Vector3.left;
                var pts = Bezier(pa, mid + o * 1.6f + Vector3.forward * -0.6f, pb, 20);
                Trim(ref pts, 0.75f, 0.75f);
                AddTube(pts, 0.035f, new Color(0.8f, 0.8f, 0.9f, 0.6f), null);
                if (r != null) paths.Add(new Path { Pts = pts, Length = Len(pts), Reaction = r.Index, Tint = new Color(0.85f, 0.85f, 1f, 1f), Size = 0.08f, Gain = 0.5f });
                Anchors.Add(("loop", loop.Label, mid + o * 1.9f));
            }
            ResetView();
        }

        void Clear()
        {
            foreach (Transform c in root) Destroy(c.gameObject);
            foreach (var o in owned) if (o) Destroy(o);
            owned.Clear(); cards.Clear(); paths.Clear(); edges.Clear(); Anchors.Clear(); lipids.Clear();
        }

        void BuildBands(PathwayGraph g)
        {
            var cols = new Dictionary<string, Color>
            {
                { "b", new Color(0.75f, 0.1f, 0.15f, 0.10f) }, { "c", new Color(0.25f, 0.35f, 0.7f, 0.06f) },
                { "ims", new Color(0.55f, 0.25f, 0.7f, 0.10f) }, { "mem", new Color(0.9f, 0.75f, 0.3f, 0.10f) },
                { "m", new Color(0.85f, 0.4f, 0.15f, 0.09f) }, { "er", new Color(0.2f, 0.7f, 0.6f, 0.07f) },
            };
            for (int i = 0; i < g.Bands.Count; i++)
            {
                var band = g.Bands[i];
                float y0 = -(band.Y0 - cy) * SY, y1 = -(band.Y1 - cy) * SY;
                var box = Box($"Compartimento {band.Name}", new Vector3(0, (y0 + y1) * 0.5f, 0), new Vector3(halfW * 2, Mathf.Abs(y0 - y1), Depth),
                              cols.TryGetValue(band.Id, out var c) ? c : new Color(1, 1, 1, 0.04f));
                Anchors.Add(("band", band.Name, new Vector3(-halfW + 0.3f, Mathf.Max(y0, y1) - 0.25f, Depth * 0.5f)));
                // membrana interna: una sola bicapa gruesa en el centro de la banda (los complejos la atraviesan)
                if (band.Id == "mem") Bilayer((y0 + y1) * 0.5f, Mathf.Abs(y0 - y1) * 0.55f);
                if (i + 1 < g.Bands.Count)
                {
                    var nb = g.Bands[i + 1];
                    if (Mathf.Abs(nb.Y0 - band.Y1) > 0.05f || band.Id == "mem" || nb.Id == "mem") continue;
                    bool cm = band.Id == "c" && nb.Id == "m" || band.Id == "m" && nb.Id == "c";
                    if (cm)
                    {
                        Bilayer(y1 + 0.32f, 0.45f);   // membrana externa
                        Bilayer(y1 - 0.32f, 0.45f);   // membrana interna
                    }
                    else Bilayer(y1, 0.5f);           // membrana plasmática, externa mitocondrial o del RE
                }
            }
        }

        /// <summary>Bicapa lipídica: dos capas de cabezas polares y un núcleo hidrófobo translúcido.</summary>
        void Bilayer(float y, float thickness)
        {
            const float step = 0.24f;
            float h = thickness * 0.5f;
            for (float x = -halfW; x <= halfW; x += step)
                for (float z = -Depth * 0.5f; z <= Depth * 0.5f; z += step)
                {
                    float j = Mathf.PerlinNoise(x * 3.1f, z * 2.7f) * 0.04f;
                    lipids.Add(Matrix4x4.TRS(transform.position + new Vector3(x, y + h + j, z), Quaternion.identity, Vector3.one * 0.1f));
                    lipids.Add(Matrix4x4.TRS(transform.position + new Vector3(x + step * 0.5f, y - h - j, z + step * 0.5f), Quaternion.identity, Vector3.one * 0.1f));
                }
            Box("Núcleo hidrófobo", new Vector3(0, y, 0), new Vector3(halfW * 2, thickness * 0.8f, Depth), new Color(0.95f, 0.85f, 0.5f, 0.16f));
        }

        void BuildCard(GraphNode n)
        {
            var p = W(n.Pos);
            var go = new GameObject("Metabolito " + n.Name) { layer = Layer };
            go.transform.SetParent(root, false);
            go.transform.localPosition = p;
            var back = Quad(go.transform, "Fondo", new Vector3(2.0f, 1.7f, 1), new Vector3(0, 0, 0.01f),
                            NewUnlit(n.Virtual ? new Color(0.16f, 0.17f, 0.24f, 0.92f) : CompColor(n.Compartment), null));
            var tex = StructureLibrary.Get(n.Species ?? n.Id);
            if (tex != null)
            {
                float aspect = (float)tex.width / Mathf.Max(1, tex.height);
                float w = 1.85f, h = w / aspect;
                if (h > 1.3f) { h = 1.3f; w = h * aspect; }
                Quad(go.transform, "Estructura", new Vector3(w, h, 1), new Vector3(0, 0.15f, 0), NewUnlit(Color.white, tex));
            }
            cards.Add(go.transform);
            Anchors.Add(("node", n, p + new Vector3(0, -1.05f, 0)));
        }

        static Color CompColor(string comp) => comp switch
        {
            "b" => new Color(0.22f, 0.06f, 0.09f, 0.92f),
            "m" => new Color(0.2f, 0.09f, 0.05f, 0.92f),
            "ims" => new Color(0.16f, 0.07f, 0.2f, 0.92f),
            _ => new Color(0.06f, 0.08f, 0.15f, 0.92f),
        };

        void BuildEdge(PathwayGraph g, GraphEdge e)
        {
            var ev = new EdgeVisual { Edge = e };
            edges.Add(ev);
            var hub = W(g.Hub(e));
            Vector3 center = g.Center.HasValue ? W(g.Center.Value) : hub;
            bool ring = g.Center.HasValue;
            int ri = e.Reaction.Index;

            Vector3[] Curve(Vector3 a, Vector3 b)
            {
                var mid = (a + b) * 0.5f;
                if (ring && (a - center).magnitude > SX * 0.9f && (b - center).magnitude > SX * 0.9f)
                {
                    var o = mid - center; o.z = 0;
                    if (o.sqrMagnitude > 0.01f) mid += o.normalized * (b - a).magnitude * 0.18f;
                }
                return Bezier(a, mid, b, 14);
            }

            foreach (var n in e.From)
            {
                var pts = Curve(W(n.Pos), hub);
                Trim(ref pts, 0.8f, 0);
                AddEdgeTube(ev, pts, ri, true, false);
            }
            foreach (var n in e.To)
            {
                var pts = Curve(hub, W(n.Pos));
                Trim(ref pts, 0, 0.8f);
                AddEdgeTube(ev, pts, ri, true, true);
            }

            // enzima: proteína globular o proteína de membrana
            Color pc = Color.Lerp(g.Pathway.Color, Color.white, 0.15f);
            var prot = new GameObject("Enzima " + e.Label) { layer = Layer };
            prot.transform.SetParent(root, false);
            prot.transform.localPosition = hub;
            var mf = prot.AddComponent<MeshFilter>();
            var mr = prot.AddComponent<MeshRenderer>();
            bool big = e.Membrane && (e.Protons != 0 || e.Label.Contains("Complejo") || e.Label.Contains("ATP sintasa"));
            if (e.Membrane)
            {
                mf.sharedMesh = Own(ProceduralMeshes.Capsule(big ? 0.55f : 0.28f, big ? 1.9f : 1.3f, 20, 8, "Proteína de membrana"));
                pc = big ? ComplexColor(e.Label) : new Color(0.55f, 0.45f, 0.9f);
            }
            else
            {
                mf.sharedMesh = Own(ProceduralMeshes.Icosphere(2, 0.18f, 2.2f, e.Label.GetHashCode() & 0xffff, "Enzima"));
                prot.transform.localScale = Vector3.one * 0.34f;
            }
            var pm = Own(new Material(CellMaterials.OrganelleShader) { name = "Enzima" });
            pm.SetColor("_Color", pc);
            pm.SetColor("_EmissionColor", pc * 0.6f);
            pm.SetFloat("_Activity", 0.4f);
            pm.SetFloat("_Rim", 0.9f);
            mr.sharedMaterial = pm;
            ev.Protein = prot.transform;
            ev.ProteinMat = pm;
            Anchors.Add(("enzyme", e, hub + new Vector3(0, e.Membrane ? 0.2f : 0f, -0.9f)));

            // cosustratos → coproductos: arco que sale del plano hacia la cámara
            if (e.In.Count > 0 || e.Out.Count > 0)
            {
                Vector3 dir = Vector3.right;
                if (e.From.Count > 0 && e.To.Count > 0)
                {
                    var a = Vector3.zero; foreach (var n in e.From) a += W(n.Pos); a /= e.From.Count;
                    var b = Vector3.zero; foreach (var n in e.To) b += W(n.Pos); b /= e.To.Count;
                    dir = (b - a).normalized;
                }
                var s0 = hub - dir * 0.9f + Vector3.back * 0.25f;
                var s1 = hub + dir * 0.9f + Vector3.back * 0.25f;
                var apex = hub + Vector3.back * 1.7f;
                var pts = Bezier(s0, apex, s1, 18);
                var col = new Color(1f, 0.78f, 0.35f, 0.9f);
                AddTube(pts, 0.035f, col, null);
                AddCone(pts[pts.Length - 2], pts[pts.Length - 1], 0.11f, col);
                paths.Add(new Path { Pts = pts, Length = Len(pts), Reaction = ri, Tint = new Color(1f, 0.8f, 0.3f, 1f), Size = 0.12f, Gain = 0.6f });
                if (e.In.Count > 0) Anchors.Add(("side-in", string.Join(" + ", e.In.ConvertAll(x => x.Text)), s0 + Vector3.back * 0.1f));
                if (e.Out.Count > 0) Anchors.Add(("side-out", string.Join(" + ", e.Out.ConvertAll(x => x.Text)), s1 + Vector3.back * 0.1f));
            }

            // bombeo de protones a través de la membrana interna
            if (e.Protons != 0)
            {
                float up = e.Protons > 0 ? 1 : -1;
                for (int k = 0; k < 3; k++)
                {
                    var off = new Vector3(0.75f + 0.18f * k, 0, -0.35f + 0.35f * k);
                    var a = hub + off - Vector3.up * up * 1.7f;
                    var b = hub + off + Vector3.up * up * 1.7f;
                    var pts = new[] { a, Vector3.Lerp(a, b, 0.5f) + Vector3.right * 0.15f, b };
                    paths.Add(new Path { Pts = Bezier(pts[0], pts[1], pts[2], 8), Length = (b - a).magnitude, Reaction = ri, Tint = new Color(1f, 0.25f, 0.3f, 1f), Size = 0.14f, Gain = Mathf.Abs(e.Protons) / 3f });
                }
                Anchors.Add(("protons", $"{Math.Abs(e.Protons)} H⁺ {(e.Protons > 0 ? "↑" : "↓")}", hub + new Vector3(1.0f, up * 1.8f, -0.3f)));
            }
        }

        static Color ComplexColor(string label)
        {
            if (label.Contains("Complejo I ") || label.StartsWith("Complejo I (")) return new Color(0.35f, 0.55f, 1f);
            if (label.Contains("II")) return new Color(0.3f, 0.85f, 0.6f);
            if (label.Contains("III")) return new Color(1f, 0.6f, 0.25f);
            if (label.Contains("IV")) return new Color(0.95f, 0.35f, 0.45f);
            if (label.Contains("ATP")) return new Color(0.95f, 0.85f, 0.3f);
            return new Color(0.65f, 0.5f, 1f);
        }

        void AddEdgeTube(EdgeVisual ev, Vector3[] pts, int reaction, bool flux, bool productEnd)
        {
            var m = AddTube(pts, 0.075f, Color.white, null);
            ev.Tubes.Add(m);
            // puntas en ambos extremos: se muestra la del sentido neto
            var tipFwd = AddCone(productEnd ? pts[pts.Length - 2] : pts[1], productEnd ? pts[pts.Length - 1] : pts[0], 0.2f, Color.white, m);
            if (productEnd) ev.ArrowTips.Add((tipFwd, true));
            else ev.ArrowTips.Add((tipFwd, false));
            paths.Add(new Path { Pts = pts, Length = Len(pts), Reaction = reaction, Forward = true, Tint = new Color(0, 0, 0, 0) });
        }

        // ================================================================= primitivas
        Material NewUnlit(Color c, Texture tex, bool additive = false, bool zwrite = false)
        {
            var m = Own(new Material(Shader.Find("Cell/StageUnlit") ?? Resources.Load<Shader>("Shaders/StageUnlit")));
            m.SetColor("_Color", c);
            if (tex != null) m.SetTexture("_MainTex", tex);
            m.SetFloat("_DstBlend", additive ? (float)UnityEngine.Rendering.BlendMode.One : (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", zwrite ? 1 : 0);
            return m;
        }

        T Own<T>(T o) where T : UnityEngine.Object { owned.Add(o); return o; }

        Transform Quad(Transform parent, string name, Vector3 scale, Vector3 pos, Material m)
        {
            var go = new GameObject(name) { layer = Layer };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = QuadMesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go.transform;
        }

        static Mesh quadMesh;
        static Mesh QuadMesh
        {
            get
            {
                if (quadMesh != null) return quadMesh;
                quadMesh = new Mesh { name = "Tarjeta" };
                quadMesh.vertices = new[] { new Vector3(-0.5f, -0.5f), new Vector3(0.5f, -0.5f), new Vector3(-0.5f, 0.5f), new Vector3(0.5f, 0.5f) };
                quadMesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
                quadMesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
                quadMesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
                return quadMesh;
            }
        }

        Material Box(string name, Vector3 center, Vector3 size, Color c)
        {
            var go = new GameObject(name) { layer = Layer };
            go.transform.SetParent(root, false);
            go.transform.localPosition = center;
            go.transform.localScale = size;
            go.AddComponent<MeshFilter>().sharedMesh = BoxMesh;
            var r = go.AddComponent<MeshRenderer>();
            var m = NewUnlit(c, null);
            m.SetFloat("_Rim", 0.8f);
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return m;
        }

        static Mesh boxMesh;
        static Mesh BoxMesh
        {
            get
            {
                if (boxMesh != null) return boxMesh;
                var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
                boxMesh = tmp.GetComponent<MeshFilter>().sharedMesh;
                Destroy(tmp);
                return boxMesh;
            }
        }

        Material AddTube(Vector3[] pts, float radius, Color c, Material shared)
        {
            if (pts.Length < 2) return shared;
            var go = new GameObject("Flecha") { layer = Layer };
            go.transform.SetParent(root, false);
            go.AddComponent<MeshFilter>().sharedMesh = Own(ProceduralMeshes.Tube(pts, radius, 8));
            var r = go.AddComponent<MeshRenderer>();
            var m = shared ?? NewUnlit(c, null, zwrite: true);
            m.SetFloat("_Shade", 1);
            m.SetFloat("_Rim", 0.5f);
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return m;
        }

        Transform AddCone(Vector3 from, Vector3 tip, float size, Color c, Material shared = null)
        {
            var go = new GameObject("Punta") { layer = Layer };
            go.transform.SetParent(root, false);
            var d = tip - from;
            go.transform.localPosition = tip - d.normalized * size * 1.6f;
            go.transform.localRotation = Quaternion.LookRotation(d.sqrMagnitude > 1e-6f ? d : Vector3.right);
            go.transform.localScale = new Vector3(size, size, size * 1.8f);
            go.AddComponent<MeshFilter>().sharedMesh = cone;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = shared ?? NewUnlit(c, null, zwrite: true);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go.transform;
        }

        static Mesh Cone(int sides)
        {
            var v = new List<Vector3> { new Vector3(0, 0, 1), Vector3.zero };
            for (int i = 0; i <= sides; i++)
            {
                float a = i * Mathf.PI * 2 / sides;
                v.Add(new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0));
            }
            var t = new List<int>();
            for (int i = 0; i < sides; i++)
            {
                t.AddRange(new[] { 0, 2 + i, 3 + i });
                t.AddRange(new[] { 1, 3 + i, 2 + i });
            }
            var m = new Mesh { name = "Cono" };
            m.SetVertices(v);
            m.SetTriangles(t, 0);
            m.RecalculateNormals();
            return m;
        }

        static Vector3[] Bezier(Vector3 a, Vector3 c, Vector3 b, int n)
        {
            var pts = new Vector3[n + 1];
            for (int i = 0; i <= n; i++)
            {
                float t = i / (float)n;
                pts[i] = (1 - t) * (1 - t) * a + 2 * (1 - t) * t * c + t * t * b;
            }
            return pts;
        }

        /// <summary>Recorta la curva para que no entre en las tarjetas de los extremos.</summary>
        static void Trim(ref Vector3[] pts, float startR, float endR)
        {
            var l = new List<Vector3>(pts);
            var a = pts[0]; var b = pts[pts.Length - 1];
            while (l.Count > 2 && startR > 0 && (l[1] - a).magnitude < startR) l.RemoveAt(0);
            if (startR > 0 && l.Count >= 2) l[0] = a + (l[1] - a).normalized * Mathf.Min(startR, (l[1] - a).magnitude);
            while (l.Count > 2 && endR > 0 && (l[l.Count - 2] - b).magnitude < endR) l.RemoveAt(l.Count - 1);
            if (endR > 0 && l.Count >= 2) l[l.Count - 1] = b + (l[l.Count - 2] - b).normalized * Mathf.Min(endR, (l[l.Count - 2] - b).magnitude);
            pts = l.ToArray();
        }

        static float Len(Vector3[] p) { float s = 0; for (int i = 1; i < p.Length; i++) s += (p[i] - p[i - 1]).magnitude; return s; }

        static Vector3 Along(Vector3[] p, float d)
        {
            for (int i = 1; i < p.Length; i++)
            {
                float l = (p[i] - p[i - 1]).magnitude;
                if (d <= l) return Vector3.Lerp(p[i - 1], p[i], l > 1e-6f ? d / l : 0);
                d -= l;
            }
            return p[p.Length - 1];
        }

        // ================================================================= cámara
        public void ResetView()
        {
            float tan = Mathf.Tan(Cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float aspect = Mathf.Max(Cam.aspect * (1f - LeftInset), 0.3f);   // la leyenda ocupa la izquierda
            float d = Mathf.Max(halfH / tan, halfW / (tan * aspect)) * 1.1f + Depth * 0.6f;
            goalDistance = Mathf.Clamp(d, 6f, 200f);
            float visibleW = 2f * goalDistance * tan * Cam.aspect;
            goalTarget = Vector3.left * visibleW * LeftInset * 0.5f;
            goalYaw = -10f; goalPitch = 7f;
        }

        public void Orbit(float dx, float dy) { goalYaw += dx * 0.3f; goalPitch = Mathf.Clamp(goalPitch - dy * 0.3f, -80f, 80f); autoRotate = false; }
        public void Zoom(float factor) => goalDistance = Mathf.Clamp(goalDistance * factor, 3f, 220f);

        /// <summary>
        /// Acerca o aleja manteniendo fijo el punto del plano del diagrama que está bajo el cursor
        /// (<paramref name="viewport"/> en coordenadas 0–1 de la imagen, origen abajo a la izquierda).
        /// </summary>
        public void ZoomAt(Vector2 viewport, float factor)
        {
            if (Cam == null) { Zoom(factor); return; }
            var ray = Cam.ViewportPointToRay(new Vector3(viewport.x, viewport.y, 0));
            var plane = new Plane(transform.forward, transform.position);
            if (!plane.Raycast(ray, out float t) || t > 1000f) { Zoom(factor); return; }
            var p = ray.GetPoint(t) - transform.position;
            float nd = Mathf.Clamp(goalDistance * factor, 3f, 220f);
            float k = nd / Mathf.Max(goalDistance, 1e-3f);
            goalTarget = p + (goalTarget - p) * k;
            goalDistance = nd;
        }
        public void Pan(float dx, float dy)
        {
            var rot = Quaternion.Euler(goalPitch, goalYaw, 0);
            goalTarget += (rot * Vector3.left * dx + rot * Vector3.up * dy) * goalDistance * 0.0012f;
        }

        /// <summary>Acerca la cámara a un punto de la escena (centro de una enzima o de un metabolito).</summary>
        public void FocusOn(Vector3 worldPoint, float dist)
        {
            goalTarget = worldPoint - transform.position;
            goalDistance = dist;
        }

        // ================================================================= cada fotograma
        public void UpdateState(Snapshot s, float dt)
        {
            snap = s;
            phase += dt;
        }

        static Color DgColor(double dg) => PathwayView.DeltaGColor(dg);

        readonly Matrix4x4[] batch = new Matrix4x4[1023];
        readonly Vector4[] colors = new Vector4[1023];
        MaterialPropertyBlock mpb;

        void LateUpdate()
        {
            if (Cam == null || !Cam.enabled) return;
            if (autoRotate) goalYaw += Time.unscaledDeltaTime * 6f;
            float k = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 6f);
            yaw = Mathf.LerpAngle(yaw, goalYaw, k);
            pitch = Mathf.Lerp(pitch, goalPitch, k);
            distance = Mathf.Lerp(distance, goalDistance, k);
            target = Vector3.Lerp(target, goalTarget, k);
            var rot = Quaternion.Euler(pitch, yaw, 0);
            Cam.transform.SetPositionAndRotation(transform.position + target - rot * Vector3.forward * distance, rot);

            foreach (var c in cards) if (c) c.rotation = Cam.transform.rotation;

            // lípidos
            mpb ??= new MaterialPropertyBlock();
            for (int i = 0; i < lipids.Count; i += 1023)
            {
                int n = Mathf.Min(1023, lipids.Count - i);
                lipids.CopyTo(i, batch, 0, n);
                Graphics.DrawMeshInstanced(sphere, 0, lipidMat, batch, n, null, UnityEngine.Rendering.ShadowCastingMode.Off, false, Layer, Cam);
            }

            if (snap == null || graph == null) return;

            // color y sentido de cada reacción
            foreach (var ev in edges)
            {
                int ri = ev.Edge.Reaction.Index;
                double v = snap.Fluxes[ri];
                double rate = Math.Abs(v) * 60.0;
                var col = rate < 1e-6 ? new Color(0.45f, 0.45f, 0.5f, 0.75f) : DgColor(snap.DeltaG[ri]);
                foreach (var m in ev.Tubes) m.SetColor("_Color", col);
                foreach (var (t, fwdTip) in ev.ArrowTips) t.gameObject.SetActive(rate > 1e-6 && (v >= 0) == fwdTip);
                float act = Mathf.Clamp((float)Math.Log10(1 + rate * 100) * 0.6f, 0.05f, 2f);
                ev.ProteinMat.SetFloat("_Activity", act);
                double f = snap.EnzymeFactors[ri];
                ev.ProteinMat.SetColor("_EmissionColor", f < 0.5 ? new Color(0.9f, 0.1f, 0.1f) : ev.ProteinMat.GetColor("_Color") * 0.6f);
            }

            // partículas
            int count = 0;
            void Flush()
            {
                if (count == 0) return;
                mpb.SetVectorArray("_Color", colors);
                Graphics.DrawMeshInstanced(sphere, 0, particleMat, batch, count, mpb, UnityEngine.Rendering.ShadowCastingMode.Off, false, Layer, Cam);
                count = 0;
            }
            foreach (var p in paths)
            {
                double v = snap.Fluxes[p.Reaction];
                double rate = Math.Abs(v) * 60.0 * p.Gain;
                if (rate < 1e-6) continue;
                float lg = Mathf.Clamp((float)Math.Log10(1 + rate * 300), 0, 3.2f);
                float spacing = Mathf.Lerp(1.3f, 0.32f, lg / 3.2f);
                float speed = 0.6f + 0.9f * lg;
                bool fwd = (v >= 0) == p.Forward;
                Color c = p.Tint.a > 0 ? p.Tint : Color.Lerp(DgColor(snap.DeltaG[p.Reaction]), Color.white, 0.55f);
                float off = (phase * speed) % spacing;
                for (float d = off; d < p.Length; d += spacing)
                {
                    float pos = fwd ? d : p.Length - d;
                    var w = transform.position + Along(p.Pts, pos);
                    batch[count] = Matrix4x4.TRS(w, Quaternion.identity, Vector3.one * p.Size);
                    colors[count] = c;
                    if (++count == 1023) Flush();
                }
            }
            Flush();
        }

        void OnDestroy()
        {
            Clear();
            if (Texture != null) { Texture.Release(); Destroy(Texture); }
        }
    }
}

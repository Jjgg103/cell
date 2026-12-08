// Generadores de mallas procedurales para los orgánulos del hepatocito.
// Todas las mallas se generan en espacio local, en micrómetros (1 unidad = 1 µm).
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Cell.World
{
    public static class ProceduralMeshes
    {
        // ------------------------------------------------------------------ utilidades
        static Mesh Finish(string name, List<Vector3> v, List<int> t, List<Vector3> n = null, List<Vector2> uv = null)
        {
            var m = new Mesh { name = name };
            if (v.Count > 65000) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(v);
            m.SetTriangles(t, 0);
            if (uv != null) m.SetUVs(0, uv);
            if (n != null) m.SetNormals(n); else m.RecalculateNormals();
            m.RecalculateBounds();
            m.RecalculateTangents();
            return m;
        }

        /// <summary>Ruido de valor 3D suave y barato (suficiente para deformar superficies).</summary>
        public static float Noise(Vector3 p, int seed)
        {
            float s = seed * 17.13f;
            return (Mathf.PerlinNoise(p.x + s, p.y - s) + Mathf.PerlinNoise(p.y + 3.1f * s, p.z + 1.7f) +
                    Mathf.PerlinNoise(p.z - s, p.x + 2.3f)) / 1.5f - 1f;
        }

        // ------------------------------------------------------------------ icoesfera
        /// <summary>Icoesfera de radio 1 con deformación opcional por ruido (núcleo, gotas, gránulos).</summary>
        public static Mesh Icosphere(int subdivisions, float noiseAmp = 0f, float noiseFreq = 1.5f, int seed = 0, string name = "Esfera")
        {
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            var v = new List<Vector3>
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
            };
            for (int i = 0; i < v.Count; i++) v[i] = v[i].normalized;
            var f = new List<int>
            {
                0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
                3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
            };
            for (int s = 0; s < subdivisions; s++)
            {
                var cache = new Dictionary<long, int>();
                int Mid(int a, int b)
                {
                    long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                    if (cache.TryGetValue(key, out int idx)) return idx;
                    v.Add(((v[a] + v[b]) * 0.5f).normalized);
                    return cache[key] = v.Count - 1;
                }
                var nf = new List<int>(f.Count * 4);
                for (int i = 0; i < f.Count; i += 3)
                {
                    int a = f[i], b = f[i + 1], c = f[i + 2];
                    int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                    nf.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
                }
                f = nf;
            }
            if (noiseAmp > 0)
                for (int i = 0; i < v.Count; i++) v[i] *= 1f + noiseAmp * Noise(v[i] * noiseFreq, seed);
            return Finish(name, v, f);
        }

        // ------------------------------------------------------------------ caja redondeada
        /// <summary>
        /// Caja de esquinas redondeadas (célula poliédrica): se subdivide un cubo y cada vértice se
        /// proyecta sobre la superficie a distancia "radius" de la caja interior.
        /// </summary>
        public static Mesh RoundedBox(Vector3 size, float radius, int res, float noiseAmp, int seed, string name = "Membrana")
        {
            var v = new List<Vector3>();
            var t = new List<int>();
            var n = new List<Vector3>();
            Vector3 half = size * 0.5f;
            Vector3 inner = half - Vector3.one * radius;
            Vector3[] normals = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
            foreach (var face in normals)
            {
                Vector3 a = new Vector3(face.y, face.z, face.x), b = Vector3.Cross(face, a);
                int start = v.Count;
                for (int j = 0; j <= res; j++)
                for (int i = 0; i <= res; i++)
                {
                    Vector3 cube = face + (2f * i / res - 1f) * a + (2f * j / res - 1f) * b;   // [-1,1]³ sobre la cara
                    Vector3 p = Vector3.Scale(cube, half);
                    Vector3 core = new Vector3(Mathf.Clamp(p.x, -inner.x, inner.x), Mathf.Clamp(p.y, -inner.y, inner.y), Mathf.Clamp(p.z, -inner.z, inner.z));
                    Vector3 dir = (p - core).normalized;
                    Vector3 q = core + dir * radius;
                    q += dir * noiseAmp * Noise(q * 0.12f, seed);
                    v.Add(q);
                    n.Add(dir);
                }
                for (int j = 0; j < res; j++)
                for (int i = 0; i < res; i++)
                {
                    int k = start + j * (res + 1) + i;
                    t.AddRange(new[] { k, k + res + 1, k + 1, k + 1, k + res + 1, k + res + 2 });
                }
            }
            var m = Finish(name, v, t);
            m.RecalculateNormals();
            return m;
        }

        // ------------------------------------------------------------------ cápsula (mitocondria)
        public static Mesh Capsule(float radius, float length, int sides = 20, int rings = 8, string name = "Capsula")
        {
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var t = new List<int>();
            float half = length * 0.5f;
            int rows = 2 * rings + 2;
            for (int r = 0; r <= rows; r++)
            {
                float lat, y;
                if (r <= rings) { lat = Mathf.PI * 0.5f * (1f - (float)r / rings); y = half; }
                else { lat = -Mathf.PI * 0.5f * (float)(r - rings - 1) / rings; y = -half; }
                float cr = Mathf.Cos(lat), sr = Mathf.Sin(lat);
                for (int s = 0; s <= sides; s++)
                {
                    float a = 2 * Mathf.PI * s / sides;
                    var dir = new Vector3(cr * Mathf.Cos(a), sr, cr * Mathf.Sin(a));
                    v.Add(dir * radius + new Vector3(0, y, 0));
                    n.Add(dir);
                }
            }
            for (int r = 0; r < rows; r++)
            for (int s = 0; s < sides; s++)
            {
                int k = r * (sides + 1) + s;
                t.AddRange(new[] { k, k + 1, k + sides + 1, k + 1, k + sides + 2, k + sides + 1 });
            }
            return Finish(name, v, t, n);
        }

        /// <summary>Crestas mitocondriales: láminas onduladas transversales dentro de la cápsula.</summary>
        public static Mesh Cristae(float radius, float length, int count, string name = "Crestas")
        {
            var v = new List<Vector3>();
            var t = new List<int>();
            int seg = 12;
            for (int c = 0; c < count; c++)
            {
                float y = -length * 0.5f + length * (c + 0.5f) / count;
                bool fromLeft = c % 2 == 0;   // las crestas nacen alternativamente de cada lado
                float reach = radius * 1.4f;
                for (int side = 0; side < 2; side++)   // dos caras para verse por dentro y por fuera
                {
                    int start = v.Count;
                    for (int i = 0; i <= seg; i++)
                    for (int j = 0; j <= 1; j++)
                    {
                        float u = (float)i / seg;
                        float x = (fromLeft ? -radius * 0.95f : radius * 0.95f) + (fromLeft ? 1 : -1) * reach * u;
                        float z = (j * 2 - 1) * radius * 0.75f * Mathf.Sqrt(Mathf.Max(0, 1 - Mathf.Pow(x / radius, 2)));
                        float wave = 0.12f * radius * Mathf.Sin(u * Mathf.PI * 2f + c);
                        v.Add(new Vector3(x, y + wave + (side == 0 ? 0.01f : -0.01f), z));
                    }
                    for (int i = 0; i < seg; i++)
                    {
                        int k = start + i * 2;
                        if (side == 0) t.AddRange(new[] { k, k + 1, k + 2, k + 1, k + 3, k + 2 });
                        else t.AddRange(new[] { k, k + 2, k + 1, k + 1, k + 2, k + 3 });
                    }
                }
            }
            return Finish(name, v, t);
        }

        // ------------------------------------------------------------------ tubos
        /// <summary>Tubo a lo largo de una polilínea suavizada (REL, canalículo biliar, sinusoide).</summary>
        public static Mesh Tube(IList<Vector3> path, float radius, int sides = 10, bool capEnds = false, string name = "Tubo", float radiusJitter = 0f, int seed = 0)
        {
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var t = new List<int>();
            var uv = new List<Vector2>();
            Vector3 prevNormal = Vector3.zero;
            float along = 0;
            for (int i = 0; i < path.Count; i++)
            {
                Vector3 fwd = (i < path.Count - 1 ? path[i + 1] - path[i] : path[i] - path[i - 1]).normalized;
                if (i > 0 && i < path.Count - 1) fwd = (path[i + 1] - path[i - 1]).normalized;
                Vector3 normal = prevNormal == Vector3.zero ? Vector3.Cross(fwd, Mathf.Abs(fwd.y) < 0.9f ? Vector3.up : Vector3.right).normalized
                                                            : Vector3.ProjectOnPlane(prevNormal, fwd).normalized;
                prevNormal = normal;
                Vector3 bin = Vector3.Cross(fwd, normal);
                if (i > 0) along += (path[i] - path[i - 1]).magnitude;
                float r = radius * (1f + radiusJitter * Noise(path[i] * 0.7f, seed));
                for (int s = 0; s <= sides; s++)
                {
                    float a = 2 * Mathf.PI * s / sides;
                    Vector3 d = Mathf.Cos(a) * normal + Mathf.Sin(a) * bin;
                    v.Add(path[i] + d * r);
                    n.Add(d);
                    uv.Add(new Vector2((float)s / sides, along));
                }
            }
            for (int i = 0; i < path.Count - 1; i++)
            for (int s = 0; s < sides; s++)
            {
                int k = i * (sides + 1) + s;
                t.AddRange(new[] { k, k + sides + 1, k + 1, k + 1, k + sides + 1, k + sides + 2 });
            }
            if (capEnds)
            {
                for (int e = 0; e < 2; e++)
                {
                    int ring = e == 0 ? 0 : (path.Count - 1) * (sides + 1);
                    Vector3 c = path[e == 0 ? 0 : path.Count - 1];
                    Vector3 dir = e == 0 ? (path[0] - path[1]).normalized : (path[path.Count - 1] - path[path.Count - 2]).normalized;
                    int ci = v.Count;
                    v.Add(c); n.Add(dir); uv.Add(Vector2.zero);
                    for (int s = 0; s < sides; s++)
                        if (e == 0) t.AddRange(new[] { ci, ring + s, ring + s + 1 });
                        else t.AddRange(new[] { ci, ring + s + 1, ring + s });
                }
            }
            return Finish(name, v, t, n, uv);
        }

        /// <summary>Camino aleatorio suave (red de túbulos del retículo liso).</summary>
        public static List<Vector3> RandomWalk(Vector3 start, int steps, float step, float turn, System.Random rng, Bounds limits)
        {
            var pts = new List<Vector3> { start };
            Vector3 dir = Random3(rng).normalized;
            Vector3 p = start;
            for (int i = 0; i < steps; i++)
            {
                dir = (dir + turn * Random3(rng)).normalized;
                Vector3 next = p + dir * step;
                if (!limits.Contains(next)) { dir = (limits.center - p).normalized; next = p + dir * step; }
                p = next;
                pts.Add(p);
            }
            return pts;
        }

        public static Vector3 Random3(System.Random rng) =>
            new Vector3((float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1);

        // ------------------------------------------------------------------ cisternas
        /// <summary>
        /// Cisterna aplanada y curvada (aparato de Golgi, retículo rugoso): elipsoide muy achatado
        /// doblado sobre un arco de radio "bend".
        /// </summary>
        public static Mesh Cisterna(float width, float depth, float thickness, float bend, int res = 24, string name = "Cisterna")
        {
            var sphere = Icosphere(3, 0, 1, 0, name);
            var v = sphere.vertices;
            for (int i = 0; i < v.Length; i++)
            {
                var p = new Vector3(v[i].x * width * 0.5f, v[i].y * thickness * 0.5f, v[i].z * depth * 0.5f);
                // pinzamiento del borde (las cisternas se dilatan en los extremos)
                float edge = Mathf.Abs(v[i].x);
                p.y *= 0.6f + 0.8f * edge * edge;
                // flexión: el eje x se enrolla sobre un arco
                if (bend > 0)
                {
                    float ang = p.x / bend;
                    float r = bend - p.y;
                    p = new Vector3(Mathf.Sin(ang) * r, bend - Mathf.Cos(ang) * r, p.z);
                }
                v[i] = p;
            }
            sphere.vertices = v;
            sphere.RecalculateNormals();
            sphere.RecalculateBounds();
            return sphere;
        }

        /// <summary>Lámina curvada en casquete esférico alrededor del núcleo (retículo rugoso).</summary>
        public static Mesh ShellPatch(float radius, float thetaSpan, float phiSpan, float thickness, int res, int seed, string name = "RER")
        {
            var v = new List<Vector3>();
            var t = new List<int>();
            for (int layer = 0; layer < 2; layer++)
            {
                int start = v.Count;
                float r0 = radius + (layer == 0 ? thickness : -thickness) * 0.5f;
                for (int j = 0; j <= res; j++)
                for (int i = 0; i <= res; i++)
                {
                    float th = (i / (float)res - 0.5f) * thetaSpan;
                    float ph = (j / (float)res - 0.5f) * phiSpan;
                    var dir = new Vector3(Mathf.Cos(ph) * Mathf.Sin(th), Mathf.Sin(ph), Mathf.Cos(ph) * Mathf.Cos(th));
                    float wob = 0.25f * Noise(dir * 3f, seed);
                    v.Add(dir * (r0 + wob));
                }
                for (int j = 0; j < res; j++)
                for (int i = 0; i < res; i++)
                {
                    int k = start + j * (res + 1) + i;
                    if (layer == 0) t.AddRange(new[] { k, k + res + 1, k + 1, k + 1, k + res + 1, k + res + 2 });
                    else t.AddRange(new[] { k, k + 1, k + res + 1, k + 1, k + res + 2, k + res + 1 });
                }
            }
            return Finish(name, v, t);
        }

        /// <summary>Combina varias mallas con sus matrices en una sola (menos llamadas de dibujo).</summary>
        public static Mesh Combine(string name, List<(Mesh mesh, Matrix4x4 m)> parts)
        {
            var ci = new CombineInstance[parts.Count];
            for (int i = 0; i < parts.Count; i++) ci[i] = new CombineInstance { mesh = parts[i].mesh, transform = parts[i].m };
            var m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            m.CombineMeshes(ci, true, true);
            m.RecalculateBounds();
            return m;
        }
    }
}

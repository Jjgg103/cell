// Construye proceduralmente el modelo 3D del hepatocito (escala: 1 unidad = 1 µm).
//
// Anatomía (Lehninger cap. 1 y libros de histología): célula poliédrica de ~25 µm. La cara
// sinusoidal (basolateral, −X) tiene microvellosidades hacia el espacio de Disse; la cara lateral
// (+X) forma con la célula vecina el canalículo biliar. Núcleo central (a veces dos), retículo
// rugoso en láminas paralelas alrededor del núcleo, retículo liso tubular entremezclado con
// rosetas de glucógeno, ~1000–2000 mitocondrias (aquí 80 representativas), Golgi cerca del
// canalículo, peroxisomas, lisosomas y gotas de lípido.
//
// Cada orgánulo lleva un OrganelleTag (selección) y puntos AnchorPoint (origen/destino de las
// partículas de flujo). El editor (Cell ▸ Generar modelos 3D) guarda el resultado como prefab en
// Resources/Models/Hepatocito.prefab; CellApp lo carga y, si no existe, llama a Build().
using System.Collections.Generic;
using UnityEngine;

namespace Cell.World
{
    public static class CellBuilder
    {
        public const int MitochondriaCount = 80;

        public static GameObject Build(int seed = 7)
        {
            var rng = new System.Random(seed);
            Random.InitState(seed);   // orientaciones reproducibles
            var root = new GameObject("Hepatocito");
            var cr = root.AddComponent<CellRoot>();
            Vector3 size = cr.cellSize;
            Vector3 half = size * 0.5f;

            // ---------------------------------------------------------------- membrana plasmática
            var membrane = Part(root.transform, "Membrana plasmática", "membrana",
                ProceduralMeshes.RoundedBox(size, 3.5f, 28, 0.6f, seed, "Membrana"),
                CellMaterials.Membrane("membrana", new Color(1f, 0.78f, 0.62f), 0.28f, 2.5f));
            var box = membrane.AddComponent<BoxCollider>();
            box.size = size;

            // Microvellosidades de la cara sinusoidal (−X)
            var villus = ProceduralMeshes.Capsule(0.07f, 0.7f, 6, 2, "Microvellosidad");
            var parts = new List<(Mesh, Matrix4x4)>();
            for (float y = -half.y + 2.5f; y < half.y - 2.5f; y += 1.1f)
            for (float z = -half.z + 2.5f; z < half.z - 2.5f; z += 1.1f)
            {
                float jy = (float)rng.NextDouble() * 0.5f, jz = (float)rng.NextDouble() * 0.5f;
                var pos = new Vector3(-half.x - 0.3f, y + jy, z + jz);
                parts.Add((villus, Matrix4x4.TRS(pos, Quaternion.Euler(0, 0, 90 + (float)rng.NextDouble() * 20 - 10), Vector3.one)));
            }
            Part(membrane.transform, "Microvellosidades", null, ProceduralMeshes.Combine("Microvellosidades", parts),
                CellMaterials.Membrane("microvellosidades", new Color(1f, 0.72f, 0.55f), 0.55f, 1.5f));

            // ---------------------------------------------------------------- sinusoide (sangre)
            var sinPath = new List<Vector3>();
            for (int i = 0; i <= 24; i++) sinPath.Add(new Vector3(-half.x - 5f, Mathf.Sin(i * 0.4f) * 0.6f, -24 + 2 * i));
            var sinus = Part(root.transform, "Sinusoide hepático", "membrana", ProceduralMeshes.Tube(sinPath, 3.2f, 24, false, "Sinusoide"),
                CellMaterials.Membrane("sinusoide", new Color(0.95f, 0.25f, 0.25f), 0.22f, 2f));
            foreach (var p in new[] { -12f, -6f, 0f, 6f, 12f })
                Anchor(sinus.transform, "sinusoide", new Vector3(-half.x - 5f, 0, p), 2.2f);

            // ---------------------------------------------------------------- canalículo biliar
            var canPath = new List<Vector3>();
            for (int i = 0; i <= 16; i++) canPath.Add(new Vector3(half.x - 0.2f, half.y * 0.45f + Mathf.Sin(i * 0.7f) * 0.3f, -half.z + 1 + i * (size.z - 2) / 16f));
            var can = Part(root.transform, "Canalículo biliar", "canaliculo", ProceduralMeshes.Tube(canPath, 0.9f, 14, true, "Canaliculo"),
                CellMaterials.Organelle("canaliculo", new Color(0.62f, 0.78f, 0.25f), new Color(0.15f, 0.25f, 0.02f), 0.6f, 0.7f));
            can.AddComponent<CapsuleCollider>().direction = 2;
            var cc = can.GetComponent<CapsuleCollider>();
            cc.center = new Vector3(half.x, half.y * 0.45f, 0); cc.radius = 1.2f; cc.height = size.z;
            foreach (var p in new[] { -6f, 0f, 6f }) Anchor(can.transform, "canaliculo", new Vector3(half.x - 0.2f, half.y * 0.45f, p), 0.6f);

            // ---------------------------------------------------------------- núcleo
            Vector3 nucC = new Vector3(0.5f, -1.5f, 0.5f);
            float nucR = 4.3f;
            var nucleus = Part(root.transform, "Núcleo", "nucleo", ProceduralMeshes.Icosphere(4, 0.06f, 1.2f, seed, "Envoltura nuclear"),
                CellMaterials.Membrane("nucleo", new Color(0.5f, 0.5f, 1f), 0.42f, 1.8f));
            nucleus.transform.localPosition = nucC;
            nucleus.transform.localScale = Vector3.one * nucR;
            nucleus.AddComponent<SphereCollider>().radius = 1f;
            var nucleolus = Part(nucleus.transform, "Nucléolo", null, ProceduralMeshes.Icosphere(3, 0.15f, 2f, seed + 1, "Nucleolo"),
                CellMaterials.Organelle("nucleolo", new Color(0.35f, 0.2f, 0.6f), new Color(0.25f, 0.1f, 0.5f), 0.3f, 0.5f));
            nucleolus.transform.localPosition = new Vector3(0.25f, 0.15f, -0.1f);
            nucleolus.transform.localScale = Vector3.one * 0.3f;
            var chromParts = new List<(Mesh, Matrix4x4)>();
            var blob = ProceduralMeshes.Icosphere(1, 0.2f, 3f, seed + 2, "Cromatina");
            for (int i = 0; i < 70; i++)
            {
                Vector3 p = ProceduralMeshes.Random3(rng) * 0.85f;
                if (p.magnitude > 0.85f) continue;
                chromParts.Add((blob, Matrix4x4.TRS(p, Quaternion.identity, Vector3.one * (0.06f + (float)rng.NextDouble() * 0.08f))));
            }
            Part(nucleus.transform, "Cromatina", null, ProceduralMeshes.Combine("Cromatina", chromParts),
                CellMaterials.Organelle("cromatina", new Color(0.4f, 0.35f, 0.85f), new Color(0.12f, 0.1f, 0.35f), 0.2f, 0.4f));
            for (int i = 0; i < 8; i++)
                Anchor(nucleus.transform, "nucleo", Random.onUnitSphere * 1.0f, 0.15f);

            // ---------------------------------------------------------------- retículo rugoso
            var rerParts = new List<(Mesh, Matrix4x4)>();
            var ribParts = new List<(Mesh, Matrix4x4)>();
            var ribosome = ProceduralMeshes.Icosphere(0, 0, 1, 0, "Ribosoma");
            for (int k = 0; k < 9; k++)
            {
                float r = nucR + 1.1f + 0.65f * (k % 3);
                var patch = ProceduralMeshes.ShellPatch(r, 1.3f, 0.9f, 0.18f, 18, seed + k, "Lamina RER");
                var rot = Quaternion.Euler((float)rng.NextDouble() * 80 - 40, k * 40 + (float)rng.NextDouble() * 20, 0);
                rerParts.Add((patch, Matrix4x4.TRS(nucC, rot, Vector3.one)));
                for (int q = 0; q < 140; q++)
                {
                    float th = ((float)rng.NextDouble() - 0.5f) * 1.3f, ph = ((float)rng.NextDouble() - 0.5f) * 0.9f;
                    var dir = new Vector3(Mathf.Cos(ph) * Mathf.Sin(th), Mathf.Sin(ph), Mathf.Cos(ph) * Mathf.Cos(th));
                    ribParts.Add((ribosome, Matrix4x4.TRS(nucC + rot * (dir * (r + 0.15f * (q % 2 == 0 ? 1 : -1))), Quaternion.identity, Vector3.one * 0.07f)));
                }
            }
            var rer = Part(root.transform, "Retículo endoplásmico rugoso", "rer", ProceduralMeshes.Combine("RER", rerParts),
                CellMaterials.Organelle("rer", new Color(0.35f, 0.55f, 0.95f), new Color(0.05f, 0.1f, 0.3f), 0.5f, 0.8f));
            Part(rer.transform, "Ribosomas", null, ProceduralMeshes.Combine("Ribosomas", ribParts),
                CellMaterials.Organelle("ribosomas", new Color(0.2f, 0.25f, 0.6f), Color.black, 0.2f, 0.3f));
            var rerCol = rer.AddComponent<SphereCollider>();
            rerCol.center = nucC; rerCol.radius = nucR + 2.6f;

            // ---------------------------------------------------------------- retículo liso
            var limits = new Bounds(new Vector3(-6.5f, 0, 0), new Vector3(10, size.y - 6, size.z - 6));
            var serParts = new List<(Mesh, Matrix4x4)>();
            var serPoints = new List<Vector3>();
            for (int k = 0; k < 14; k++)
            {
                var start = limits.center + Vector3.Scale(ProceduralMeshes.Random3(rng), limits.extents);
                var walk = ProceduralMeshes.RandomWalk(start, 26, 0.55f, 0.7f, rng, limits);
                serParts.Add((ProceduralMeshes.Tube(walk, 0.17f, 6, true, "Tubulo REL", 0.3f, seed + k), Matrix4x4.identity));
                serPoints.Add(walk[walk.Count / 2]);
            }
            var ser = Part(root.transform, "Retículo endoplásmico liso", "rel", ProceduralMeshes.Combine("REL", serParts),
                CellMaterials.Organelle("rel", new Color(0.35f, 0.85f, 0.75f), new Color(0.05f, 0.25f, 0.2f), 0.55f, 0.8f));
            var serCol = ser.AddComponent<BoxCollider>();
            serCol.center = limits.center; serCol.size = limits.size * 0.8f;
            for (int i = 0; i < serPoints.Count; i += 2) Anchor(ser.transform, "rel", serPoints[i], 0.5f);

            // ---------------------------------------------------------------- aparato de Golgi
            Vector3 golgiC = new Vector3(8.5f, 4.0f, 0f);
            var golgiParts = new List<(Mesh, Matrix4x4)>();
            for (int k = 0; k < 6; k++)
            {
                var cis = ProceduralMeshes.Cisterna(4.2f - k * 0.25f, 2.4f, 0.28f, 3.2f + k * 0.3f, 24, "Cisterna");
                golgiParts.Add((cis, Matrix4x4.TRS(new Vector3(0, k * 0.42f, 0), Quaternion.identity, Vector3.one)));
            }
            var vesicle = ProceduralMeshes.Icosphere(1, 0, 1, 0, "Vesicula");
            for (int k = 0; k < 24; k++)
                golgiParts.Add((vesicle, Matrix4x4.TRS(new Vector3((float)rng.NextDouble() * 5 - 2.5f, (float)rng.NextDouble() * 3 - 0.8f, (float)rng.NextDouble() * 3 - 1.5f),
                    Quaternion.identity, Vector3.one * 0.22f)));
            var golgi = Part(root.transform, "Aparato de Golgi", "golgi", ProceduralMeshes.Combine("Golgi", golgiParts),
                CellMaterials.Organelle("golgi", new Color(1f, 0.75f, 0.3f), new Color(0.35f, 0.2f, 0.02f), 0.5f, 0.8f));
            golgi.transform.localPosition = golgiC;
            golgi.transform.localRotation = Quaternion.Euler(0, 0, -35);
            var gcol = golgi.AddComponent<SphereCollider>();
            gcol.center = new Vector3(0, 1, 0); gcol.radius = 2.6f;
            Anchor(golgi.transform, "golgi", new Vector3(0, 1, 0), 1.2f);

            // ---------------------------------------------------------------- mitocondrias
            var mitoRoot = new GameObject("Mitocondrias");
            mitoRoot.transform.SetParent(root.transform, false);
            var capsule = ProceduralMeshes.Capsule(0.5f, 1.4f, 18, 6, "Mitocondria");
            var cristae = ProceduralMeshes.Cristae(0.5f, 1.4f, 7, "Crestas");
            var outer = CellMaterials.Membrane("mitocondria_ext", new Color(1f, 0.45f, 0.35f), 0.38f, 1.6f);
            var inner = CellMaterials.Organelle("crestas", new Color(1f, 0.5f, 0.32f), new Color(1f, 0.35f, 0.12f), 0.4f, 0.6f);
            var occupied = new List<(Vector3 c, float r)> { (nucC, nucR + 0.8f), (golgiC + new Vector3(0, 1, 0), 2.8f) };
            int placed = 0;
            for (int tries = 0; placed < MitochondriaCount && tries < 5000; tries++)
            {
                var p = Vector3.Scale(ProceduralMeshes.Random3(rng), half - Vector3.one * 2.6f);
                if (!Free(p, 1.3f, occupied)) continue;
                occupied.Add((p, 1.1f));
                var m = new GameObject("Mitocondria " + (placed + 1));
                m.transform.SetParent(mitoRoot.transform, false);
                m.transform.localPosition = p;
                m.transform.localRotation = Random.rotationUniform;
                float s = 0.8f + (float)rng.NextDouble() * 0.5f;
                m.transform.localScale = new Vector3(s, s * (0.8f + (float)rng.NextDouble() * 0.9f), s);
                m.AddComponent<MeshFilter>().sharedMesh = capsule;
                m.AddComponent<MeshRenderer>().sharedMaterial = outer;
                var col = m.AddComponent<CapsuleCollider>();
                col.radius = 0.5f; col.height = 2.4f; col.direction = 1;
                m.AddComponent<OrganelleTag>().organelleId = "mitocondria";
                Part(m.transform, "Crestas", null, cristae, inner);
                var a = new GameObject("anclaje");
                a.transform.SetParent(m.transform, false);
                var ap = a.AddComponent<AnchorPoint>();
                ap.anchorId = "mitocondria"; ap.radius = 0.35f;
                placed++;
            }

            // ---------------------------------------------------------------- gotas de lípido
            var dropRoot = new GameObject("Gotas lipídicas");
            dropRoot.transform.SetParent(root.transform, false);
            var dropMesh = ProceduralMeshes.Icosphere(3, 0.02f, 1f, seed, "Gota");
            var dropMat = CellMaterials.Organelle("gotas", new Color(1f, 0.88f, 0.45f), new Color(0.3f, 0.2f, 0.02f), 0.85f, 0.9f);
            for (int k = 0, tries = 0; k < 7 && tries < 2000; tries++)
            {
                var p = Vector3.Scale(ProceduralMeshes.Random3(rng), half - Vector3.one * 3.5f);
                float r = 0.8f + (float)rng.NextDouble() * 0.7f;
                if (!Free(p, r + 0.4f, occupied)) continue;
                occupied.Add((p, r));
                var d = Part(dropRoot.transform, "Gota lipídica " + (k + 1), "gotas_lipidicas", dropMesh, dropMat);
                d.transform.localPosition = p;
                d.transform.localScale = Vector3.one * r;
                d.AddComponent<SphereCollider>().radius = 1f;
                Anchor(d.transform, "gotas", Vector3.zero, 0.6f);
                k++;
            }

            // ---------------------------------------------------------------- peroxisomas y lisosomas
            Scatter(root.transform, rng, occupied, half, "Peroxisomas", "Peroxisoma", "peroxisoma", 28, 0.28f, 0.38f,
                CellMaterials.Organelle("peroxisoma", new Color(0.5f, 0.9f, 0.4f), new Color(0.1f, 0.35f, 0.05f), 0.5f, 0.7f), null, seed);
            Scatter(root.transform, rng, occupied, half, "Lisosomas", "Lisosoma", "lisosoma", 10, 0.3f, 0.45f,
                CellMaterials.Organelle("lisosoma", new Color(0.65f, 0.3f, 0.55f), new Color(0.2f, 0.05f, 0.15f), 0.4f, 0.6f),
                new Bounds(new Vector3(7, 3, 0), new Vector3(10, 10, size.z - 6)), seed + 9);

            // ---------------------------------------------------------------- glucógeno y citosol
            var gly = new GameObject("Glucógeno");
            gly.transform.SetParent(root.transform, false);
            gly.AddComponent<OrganelleTag>().organelleId = "glucogeno";
            var gcolBox = gly.AddComponent<BoxCollider>();
            gcolBox.center = limits.center; gcolBox.size = limits.size * 0.6f;
            for (int k = 0; k < 10; k++)
            {
                var p = limits.center + Vector3.Scale(ProceduralMeshes.Random3(rng), limits.extents * 0.85f);
                Anchor(gly.transform, "glucogeno", p, 1.2f);
            }
            var cyto = new GameObject("Citosol");
            cyto.transform.SetParent(root.transform, false);
            cyto.AddComponent<OrganelleTag>().organelleId = "citosol";
            for (int k = 0, tries = 0; k < 24 && tries < 3000; tries++)
            {
                var p = Vector3.Scale(ProceduralMeshes.Random3(rng), half - Vector3.one * 3f);
                if ((p - nucC).magnitude < nucR + 1.5f) continue;
                Anchor(cyto.transform, "citosol", p, 1.0f);
                k++;
            }
            return root;
        }

        // ------------------------------------------------------------------ ayudas
        static GameObject Part(Transform parent, string name, string organelle, Mesh mesh, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            if (!string.IsNullOrEmpty(organelle)) go.AddComponent<OrganelleTag>().organelleId = organelle;
            return go;
        }

        static void Anchor(Transform parent, string id, Vector3 localPos, float radius)
        {
            var a = new GameObject("anclaje " + id);
            a.transform.SetParent(parent, false);
            a.transform.localPosition = localPos;
            var ap = a.AddComponent<AnchorPoint>();
            ap.anchorId = id;
            ap.radius = radius;
        }

        static bool Free(Vector3 p, float r, List<(Vector3 c, float r)> occupied)
        {
            foreach (var o in occupied) if ((p - o.c).magnitude < r + o.r) return false;
            return true;
        }

        static void Scatter(Transform root, System.Random rng, List<(Vector3, float)> occupied, Vector3 half, string group, string name, string organelle,
                            int count, float rMin, float rMax, Material mat, Bounds? region, int seed)
        {
            var g = new GameObject(group);
            g.transform.SetParent(root, false);
            var mesh = ProceduralMeshes.Icosphere(2, 0.08f, 2f, seed, name);
            for (int k = 0, tries = 0; k < count && tries < 3000; tries++)
            {
                Vector3 p = region.HasValue
                    ? region.Value.center + Vector3.Scale(ProceduralMeshes.Random3(rng), region.Value.extents)
                    : Vector3.Scale(ProceduralMeshes.Random3(rng), half - Vector3.one * 2.5f);
                float r = rMin + (float)rng.NextDouble() * (rMax - rMin);
                if (!Free(p, r + 0.3f, occupied)) continue;
                occupied.Add((p, r));
                var o = Part(g.transform, name + " " + (k + 1), organelle, mesh, mat);
                o.transform.localPosition = p;
                o.transform.localScale = Vector3.one * r;
                o.AddComponent<SphereCollider>().radius = 1f;
                k++;
            }
        }
    }
}

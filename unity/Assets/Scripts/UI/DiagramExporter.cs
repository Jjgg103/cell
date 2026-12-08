// Exporta los diagramas 2D de todas las rutas como PNG a su tamaño natural (sin el límite de la
// pantalla), para el informe en LaTeX. Usa un panel de UI Toolkit que dibuja en una
// RenderTexture. Se activa con «-cellExportDiagrams <carpeta> [escala]».
using System.Collections;
using System.IO;
using Cell.Engine;
using Cell.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Cell.UI
{
    public static class DiagramExporter
    {
        public static IEnumerator Export(ModelInfo model, SimulationRunner runner, Snapshot snap, string dir, float scale)
        {
            Directory.CreateDirectory(dir);
            var ps = ScriptableObject.CreateInstance<PanelSettings>();
            ps.themeStyleSheet = Resources.Load<ThemeStyleSheet>("UI/CellTheme");
            ps.scaleMode = PanelScaleMode.ConstantPixelSize;
            ps.scale = scale;
            ps.clearColor = true;
            ps.colorClearValue = new Color(0.024f, 0.031f, 0.055f, 1f);
            var go = new GameObject("Exportador de diagramas");
            go.SetActive(false);
            var doc = go.AddComponent<UIDocument>();
            doc.panelSettings = ps;
            go.SetActive(true);
            var root = doc.rootVisualElement;
            var uss = Resources.Load<StyleSheet>("UI/CellUI");
            if (uss) root.styleSheets.Add(uss);
            root.AddToClassList("cell-root");
            root.style.color = new Color(0.88f, 0.9f, 0.94f);

            foreach (var p in model.Pathways)
            {
                var view = new PathwayView(true);
                view.SetPathway(model, p);
                var size = view.ContentSize;
                var rt = new RenderTexture(Mathf.CeilToInt(size.x * scale), Mathf.CeilToInt(size.y * scale), 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                rt.Create();
                ps.targetTexture = rt;
                root.Clear();
                view.style.width = size.x;
                view.style.height = size.y;
                view.style.marginTop = 0; view.style.marginBottom = 0;
                root.Add(view);
                for (int i = 0; i < 8; i++)
                {
                    runner.CopyLatest(snap);
                    view.UpdateState(snap, 0.05f);
                    yield return null;
                }
                yield return new WaitForEndOfFrame();
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                File.WriteAllBytes(Path.Combine(dir, p.Id + ".png"), tex.EncodeToPNG());
                Object.Destroy(tex);
                ps.targetTexture = null;
                rt.Release();
                Object.Destroy(rt);
                Debug.Log($"[diagramas] {p.Id}: {size.x * scale:0}×{size.y * scale:0}");
            }
            Object.Destroy(go);
            Application.Quit();
        }
    }
}

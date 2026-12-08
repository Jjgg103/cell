// Punto de entrada de la aplicación. Monta la escena completa desde código, de modo que funciona
// en cualquier escena (incluso vacía):
//   1. SimulationRunner: motor C++ (libcellengine) en un hilo propio.
//   2. Célula 3D: carga el prefab Resources/Models/Hepatocito (generado por el editor con
//      Cell ▸ Generar modelos 3D) o, si no existe, la construye proceduralmente.
//   3. Partículas de flujo (compute shader), glucógeno instanciado y visuales de actividad.
//   4. Cámara orbital, luces, selección de orgánulos y la interfaz UI Toolkit.
using Cell.Simulation;
using Cell.UI;
using Cell.World;
using UnityEngine;

namespace Cell
{
    public sealed class CellApp : MonoBehaviour
    {
        SimulationRunner runner;
        CellVisuals visuals;
        FluxParticleSystem flux;
        GlycogenRenderer glycogen;
        CellUI ui;
        OrbitCamera orbit;
        Camera cam;
        int glyIdx, gsIdx, gpIdx;
        Snapshot snap;
        Vector2 downPos;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (FindFirstObjectByType<CellApp>() == null) new GameObject("Hepatocito (aplicación)").AddComponent<CellApp>();
        }

        void Start()
        {
            Application.targetFrameRate = 120;
            QualitySettings.vSyncCount = 1;

            runner = gameObject.AddComponent<SimulationRunner>();
            if (!runner.Ready)
            {
                Debug.LogError("Motor no disponible: " + runner.LoadError +
                               "\nEjecuta scripts/build.sh para copiar libcellengine.so y hepatocyte.json al proyecto.");
                return;
            }

            SetupCamera();
            SetupLights();

            var prefab = Resources.Load<GameObject>("Models/Hepatocito");
            var cell = prefab ? Instantiate(prefab) : CellBuilder.Build();
            cell.name = "Hepatocito";
            Debug.Log(prefab ? "Modelo 3D cargado del prefab Resources/Models/Hepatocito" : "Modelo 3D generado proceduralmente (no hay prefab)");

            visuals = cell.AddComponent<CellVisuals>();
            visuals.Init(runner.Model, cell.transform);
            flux = cell.AddComponent<FluxParticleSystem>();
            flux.Init(runner.Model, cell.transform);
            glycogen = cell.AddComponent<GlycogenRenderer>();
            glycogen.Init(cell.transform);
            glyIdx = runner.Model.SpeciesIndex("glycogen");
            gsIdx = runner.Model.ReactionIndex("GS");
            gpIdx = runner.Model.ReactionIndex("GP");

            ui = gameObject.AddComponent<CellUI>();
            ui.Init(runner, orbit, visuals, flux, cell.transform);
            snap = runner.NewSnapshot();
        }

        void SetupCamera()
        {
            cam = Camera.main;
            if (cam == null)
            {
                var go = new GameObject("Cámara");
                go.tag = "MainCamera";
                cam = go.AddComponent<Camera>();
            }
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.035f, 0.04f, 0.07f);
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 500f;
            cam.fieldOfView = 45f;
            cam.allowHDR = true;
            cam.allowMSAA = true;
            orbit = cam.gameObject.AddComponent<OrbitCamera>();
            // el centro de la pantalla queda entre los dos paneles de la interfaz
            cam.rect = new Rect(0, 0, 1, 1);
        }

        static void SetupLights()
        {
            foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None)) Destroy(l.gameObject);
            var key = new GameObject("Luz principal").AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.1f;
            key.color = new Color(1f, 0.96f, 0.9f);
            key.shadows = LightShadows.Soft;
            key.transform.rotation = Quaternion.Euler(40, -30, 0);
            var fill = new GameObject("Luz de relleno").AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.45f;
            fill.color = new Color(0.55f, 0.65f, 1f);
            fill.shadows = LightShadows.None;
            fill.transform.rotation = Quaternion.Euler(-30, 140, 0);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.25f, 0.27f, 0.35f);
            RenderSettings.ambientEquatorColor = new Color(0.15f, 0.13f, 0.16f);
            RenderSettings.ambientGroundColor = new Color(0.08f, 0.06f, 0.06f);
        }

        // -cellFocus <orgánulo> [ruta]: selecciona un orgánulo al arrancar (demostraciones y pruebas)
        float startupFocusAt = 3f;

        void StartupFocus()
        {
            var args = System.Environment.GetCommandLineArgs();
            // -cellExportDiagrams <carpeta> [escala]: exporta los diagramas de todas las rutas y sale
            int ei = System.Array.IndexOf(args, "-cellExportDiagrams");
            if (ei >= 0 && ei + 1 < args.Length)
            {
                float sc = ei + 2 < args.Length && float.TryParse(args[ei + 2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 2f;
                ui.ExportDiagrams(args[ei + 1], sc);
                return;
            }
            // -cellPresent <ruta> [2d|3d]: abre la vista de presentación a pantalla completa
            int pi = System.Array.IndexOf(args, "-cellPresent");
            if (pi >= 0 && pi + 1 < args.Length)
            {
                ui.Present(args[pi + 1], pi + 2 < args.Length && args[pi + 2] == "3d", System.Array.IndexOf(args, "-cellFitAll") >= 0);
                return;
            }
            int i = System.Array.IndexOf(args, "-cellFocus");
            if (i < 0 || i + 1 >= args.Length) return;
            foreach (var t in FindObjectsByType<OrganelleTag>(FindObjectsSortMode.None))
                if (t.organelleId == args[i + 1])
                {
                    ui.SelectOrganelle(t.organelleId, t.organelleId == "membrana" ? Vector3.zero : t.transform.position, t.transform);
                    if (i + 2 < args.Length && !args[i + 2].StartsWith("-")) ui.SelectPathway(args[i + 2]);
                    return;
                }
        }

        void Update()
        {
            if (ui == null) return;
            if (startupFocusAt > 0 && (startupFocusAt -= Time.unscaledDeltaTime) <= 0) StartupFocus();
            runner.CopyLatest(snap);
            visuals.Apply(snap);
            flux.Apply(snap);
            glycogen.Apply(snap, glyIdx, gsIdx, gpIdx);

            // selección de orgánulos: clic izquierdo sin arrastrar y fuera de la interfaz
            if (Input.GetMouseButtonDown(0)) downPos = Input.mousePosition;
            if (Input.GetMouseButtonUp(0) && !Input.GetKey(KeyCode.LeftAlt) && ((Vector2)Input.mousePosition - downPos).sqrMagnitude < 25 && !ui.IsPointerOverUi())
                Pick();
            if (Input.GetKeyDown(KeyCode.Space) && !ui.IsPointerOverUi()) runner.playing = !runner.playing;
        }

        void Pick()
        {
            var ray = cam.ScreenPointToRay(Input.mousePosition);
            var hits = Physics.RaycastAll(ray, 500f);
            if (hits.Length == 0) return;
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            // la membrana y el citosol envuelven todo: se prefieren los orgánulos internos
            RaycastHit? best = null, fallback = null;
            foreach (var h in hits)
            {
                var tag = h.collider.GetComponentInParent<OrganelleTag>();
                if (tag == null) continue;
                if (tag.organelleId == "membrana" || tag.organelleId == "citosol") { fallback ??= h; continue; }
                best = h;
                break;
            }
            var hit = best ?? fallback;
            if (hit == null) return;
            var t = hit.Value.collider.GetComponentInParent<OrganelleTag>();
            ui.SelectOrganelle(t.organelleId, t.organelleId == "membrana" ? Vector3.zero : t.transform.position, t.transform);
        }
    }
}

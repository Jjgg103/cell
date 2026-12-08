// Herramientas de editor del proyecto (menú «Cell») y entrada para el modo batch:
//   Unity -batchmode -quit -projectPath unity -executeMethod Cell.EditorTools.CellProjectSetup.BatchSetup [-cellBuild] [-cellBuildWindows]
//
//  · Generar modelos 3D: ejecuta CellBuilder y guarda mallas (.asset), materiales (.mat) y el prefab
//    Assets/Resources/Models/Hepatocito.prefab, que CellApp carga en tiempo de ejecución.
//  · Crear escena: Assets/Scenes/Hepatocito.unity con el objeto de aplicación y la cámara.
//  · Compilar para Linux: Build/Linux/Hepatocito.x86_64.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cell.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Cell.EditorTools
{
    public static class CellProjectSetup
    {
        const string ModelsDir = "Assets/Resources/Models";
        const string ScenePath = "Assets/Scenes/Hepatocito.unity";

        [MenuItem("Cell/Generar modelos 3D (prefab)")]
        public static void GenerateModels()
        {
            Directory.CreateDirectory(ModelsDir + "/Meshes");
            Directory.CreateDirectory(ModelsDir + "/Materials");
            var cell = CellBuilder.Build();
            try
            {
                var meshes = new HashSet<Mesh>();
                var mats = new HashSet<Material>();
                foreach (var mf in cell.GetComponentsInChildren<MeshFilter>(true)) if (mf.sharedMesh) meshes.Add(mf.sharedMesh);
                foreach (var r in cell.GetComponentsInChildren<Renderer>(true)) foreach (var m in r.sharedMaterials) if (m) mats.Add(m);

                var used = new HashSet<string>();
                foreach (var mesh in meshes)
                {
                    string path = Unique($"{ModelsDir}/Meshes/{Safe(mesh.name)}", ".asset", used);
                    AssetDatabase.DeleteAsset(path);
                    AssetDatabase.CreateAsset(mesh, path);
                }
                foreach (var mat in mats)
                {
                    string path = Unique($"{ModelsDir}/Materials/{Safe(mat.name)}", ".mat", used);
                    AssetDatabase.DeleteAsset(path);
                    AssetDatabase.CreateAsset(mat, path);
                }
                AssetDatabase.SaveAssets();
                string prefabPath = ModelsDir + "/Hepatocito.prefab";
                PrefabUtility.SaveAsPrefabAsset(cell, prefabPath, out bool ok);
                Debug.Log(ok ? $"Prefab guardado: {prefabPath} ({meshes.Count} mallas, {mats.Count} materiales)" : "No se pudo guardar el prefab");
            }
            finally
            {
                Object.DestroyImmediate(cell);
            }
            AssetDatabase.Refresh();
        }

        static string Safe(string s)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s.Replace(' ', '_');
        }

        static string Unique(string basePath, string ext, HashSet<string> used)
        {
            string p = basePath + ext;
            for (int i = 2; used.Contains(p); i++) p = $"{basePath}_{i}{ext}";
            used.Add(p);
            return p;
        }

        [MenuItem("Cell/Crear escena principal")]
        public static void CreateScene()
        {
            Directory.CreateDirectory("Assets/Scenes");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camGo = new GameObject("Cámara") { tag = "MainCamera" };
            camGo.AddComponent<Camera>();
            camGo.transform.position = new Vector3(0, 10, -45);
            new GameObject("Hepatocito (aplicación)").AddComponent<CellApp>();
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            Debug.Log("Escena creada: " + ScenePath);
        }

        [MenuItem("Cell/Compilar para Linux")]
        public static void BuildLinux() => Build(BuildTarget.StandaloneLinux64, "Build/Linux/Hepatocito.x86_64");

        /// <summary>Windows x64 (Direct3D 11). Requiere el módulo «Windows Build Support (Mono)» y
        /// Plugins/x86_64/cellengine.dll (scripts/build_windows.sh).</summary>
        [MenuItem("Cell/Compilar para Windows")]
        public static void BuildWindows() => Build(BuildTarget.StandaloneWindows64, "Build/Windows/Hepatocito.exe");

        static void Build(BuildTarget target, string path)
        {
            PlayerSettings.productName = "Hepatocito";
            PlayerSettings.companyName = "Juan José García Gil";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1920;
            PlayerSettings.defaultScreenHeight = 1080;
            PlayerSettings.colorSpace = ColorSpace.Linear;
            var opts = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = path,
                target = target,
                options = BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(opts);
            Debug.Log($"Compilación {target}: {report.summary.result}, {report.summary.totalSize / (1024 * 1024)} MB, {report.summary.totalErrors} errores");
        }

        /// <summary>Entrada para -batchmode: genera modelos y escena; con -cellBuild compila además el reproductor.</summary>
        public static void BatchSetup()
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            GenerateModels();
            CreateScene();
            var args = System.Environment.GetCommandLineArgs();
            if (args.Contains("-cellBuild")) BuildLinux();
            if (args.Contains("-cellBuildWindows")) BuildWindows();
        }
    }
}

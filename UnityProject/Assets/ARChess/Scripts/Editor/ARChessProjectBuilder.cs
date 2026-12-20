using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.Video;
using ARChess.App;
using ARChess.AR;
using ARChess.Board3D;
using ARChess.Media;
using ARChess.Network;
using ARChess.UI;

namespace ARChess.EditorTools
{
    public static class ARChessProjectBuilder
    {
        private const string VideoClipPath = "Assets/ARChess/Video/ARChessIntro.mp4";
        private const string MainScenePath = "Assets/ARChess/Scenes/MainARChess.unity";
        private const string ApkOutputPath = "../Build/ARChess.apk";

        [MenuItem("AR Chess/1. Setup Project & Build Scene")]
        public static void SetupProjectAndScene()
        {
            Debug.Log("[ARChessBuilder] Starting universal AR Chess project & scene setup (NO Google Play AR dependency)...");

            EnsureFolders();
            ConfigureVideoImporter();
            var preloadedMats = EnsureRuntimeShadersIncluded();
            ConfigurePlayerSettings();
            BuildMainScene(preloadedMats);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[ARChessBuilder] Universal Project & Scene setup COMPLETE!");
        }

        [MenuItem("AR Chess/2. Build Android APK")]
        public static void BuildAndroidAPK()
        {
            SetupProjectAndScene();

            string fullApkPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ApkOutputPath));
            string buildDir = Path.GetDirectoryName(fullApkPath);
            if (!Directory.Exists(buildDir)) Directory.CreateDirectory(buildDir);

            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
            {
                EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);
            }
            EditorUserBuildSettings.buildAppBundle = false;

            var options = new BuildPlayerOptions
            {
                scenes = new[] { MainScenePath },
                locationPathName = fullApkPath,
                target = BuildTarget.Android,
                options = BuildOptions.None
            };

            Debug.Log($"[ARChessBuilder] Building Universal Android APK to: {fullApkPath}");
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            if (summary.result == BuildResult.Succeeded)
            {
                Debug.Log($"[ARChessBuilder] APK BUILD SUCCEEDED! Size: {summary.totalSize / (1024f * 1024f):0.00} MB | Path: {fullApkPath}");
            }
            else
            {
                Debug.LogError($"[ARChessBuilder] APK BUILD FAILED: {summary.result} (Errors: {summary.totalErrors})");
                if (Application.isBatchMode) EditorApplication.Exit(1);
            }
        }

        [MenuItem("AR Chess/3. Export iOS Xcode Project (for IPA on Mac)")]
        public static void ExportIOSXcodeProject()
        {
            SetupProjectAndScene();

            string iosDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "../Build/iOS_Xcode"));
            if (!Directory.Exists(iosDir)) Directory.CreateDirectory(iosDir);

            var options = new BuildPlayerOptions
            {
                scenes = new[] { MainScenePath },
                locationPathName = iosDir,
                target = BuildTarget.iOS,
                options = BuildOptions.None
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result == BuildResult.Succeeded)
            {
                Debug.Log($"[ARChessBuilder] iOS Xcode export succeeded: {iosDir}");
            }
            else
            {
                Debug.LogError($"[ARChessBuilder] iOS export failed: {report.summary.result} (Errors: {report.summary.totalErrors})");
                if (Application.isBatchMode) EditorApplication.Exit(1);
            }
        }

        private static void EnsureFolders()
        {
            string[] dirs =
            {
                "Assets/ARChess/Scenes",
                "Assets/ARChess/Materials"
            };
            foreach (var d in dirs)
            {
                if (!Directory.Exists(d)) Directory.CreateDirectory(d);
            }
            AssetDatabase.Refresh();
        }

        private static void ConfigureVideoImporter()
        {
#if UNITY_EDITOR_LINUX
            Debug.Log("[ARChessBuilder] Headless Linux CI detected — using pre-encoded native iOS H.264 video without Unity re-transcoding.");
            return;
#else
            var importer = AssetImporter.GetAtPath(VideoClipPath) as VideoClipImporter;
            if (importer == null)
            {
                Debug.LogWarning($"[ARChessBuilder] VideoClipImporter not found for {VideoClipPath}");
                return;
            }

            var targetSettings = new VideoImporterTargetSettings
            {
                enableTranscoding = true,
                codec = VideoCodec.H264,
                bitrateMode = VideoBitrateMode.Medium,
                spatialQuality = VideoSpatialQuality.MediumSpatialQuality,
                resizeMode = VideoResizeMode.OriginalSize
            };

            importer.SetTargetSettings("Android", targetSettings);
            importer.SetTargetSettings("iPhone", targetSettings);
            importer.SetTargetSettings("Standalone", targetSettings);
            importer.SaveAndReimport();
            Debug.Log("[ARChessBuilder] Configured H.264 video transcoding for Android & iOS.");
#endif
        }

        private static Material[] EnsureRuntimeShadersIncluded()
        {
            var graphicsAsset = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0];
            var so = new SerializedObject(graphicsAsset);
            var prop = so.FindProperty("m_AlwaysIncludedShaders");

            for (int i = prop.arraySize - 1; i >= 0; i--)
            {
                var sh = prop.GetArrayElementAtIndex(i).objectReferenceValue as Shader;
                if (sh != null && (sh.name == "Standard" || sh.name == "Particles/Standard Unlit"))
                {
                    prop.DeleteArrayElementAtIndex(i);
                }
            }

            string[] lightweightShaders = { "Unlit/Texture", "Unlit/Color", "UI/Default" };
            foreach (var shaderName in lightweightShaders)
            {
                Shader sh = Shader.Find(shaderName);
                if (sh == null) continue;
                bool exists = false;
                for (int i = 0; i < prop.arraySize; i++)
                {
                    if (prop.GetArrayElementAtIndex(i).objectReferenceValue == sh) { exists = true; break; }
                }
                if (!exists)
                {
                    int idx = prop.arraySize;
                    prop.InsertArrayElementAtIndex(idx);
                    prop.GetArrayElementAtIndex(idx).objectReferenceValue = sh;
                }
            }
            so.ApplyModifiedProperties();

            var stdMat = CreateOrLoadMaterial("Assets/ARChess/Materials/ARChess_Standard.mat", "Standard", false);
            var emitMat = CreateOrLoadMaterial("Assets/ARChess/Materials/ARChess_Emissive.mat", "Standard", true);
            var unlitMat = CreateOrLoadMaterial("Assets/ARChess/Materials/ARChess_VideoUnlit.mat", "Unlit/Texture", false);
            var partMat = CreateOrLoadMaterial("Assets/ARChess/Materials/ARChess_Particles.mat", "Particles/Standard Unlit", false);

            AssetDatabase.SaveAssets();
            return new[] { stdMat, emitMat, unlitMat, partMat };
        }

        private static Material CreateOrLoadMaterial(string assetPath, string shaderName, bool emissive)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            Shader sh = Shader.Find(shaderName) ?? Shader.Find("Standard");
            if (mat == null)
            {
                mat = new Material(sh);
                AssetDatabase.CreateAsset(mat, assetPath);
            }
            else
            {
                mat.shader = sh;
            }

            if (emissive)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", new Color(0.8f, 0.7f, 0.3f));
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void ConfigurePlayerSettings()
        {
            PlayerSettings.companyName = "ARChessStudio";
            PlayerSettings.productName = "AR Chess 3D";
            PlayerSettings.bundleVersion = "1.1.0";
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;

            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.archess.firebase3d");
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.iOS, "com.archess.firebase3d");

            // Universal Android compatibility: Android 6.0+ (API 23), BOTH 32-bit ARMv7 AND 64-bit ARM64, ZERO Google Play AR!
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel23;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetIl2CppCompilerConfiguration(NamedBuildTarget.Android, Il2CppCompilerConfiguration.Master);
            PlayerSettings.SetIl2CppCodeGeneration(NamedBuildTarget.Android, Il2CppCodeGeneration.OptimizeSize);
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.Android, ManagedStrippingLevel.Medium);
            EditorUserBuildSettings.androidCreateSymbols = AndroidCreateSymbols.Disabled;
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARMv7 | AndroidArchitecture.ARM64;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.OpenGLES3 });
            PlayerSettings.Android.forceInternetPermission = true;
            PlayerSettings.Android.forceSDCardPermission = false;

            // Universal iOS compatibility (iOS 12+, works on old & new iPhones without ARKit requirement!)
            PlayerSettings.iOS.targetOSVersionString = "12.0";
            PlayerSettings.iOS.cameraUsageDescription = "Камера используется для распознавания AR-маркера и отображения 3D шахматной доски.";
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.iOS, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetArchitecture(NamedBuildTarget.iOS, 1); // ARM64

            // Use standard Legacy Input (fast, zero InputSystem dependencies)
            var playerAsset = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0];
            var pso = new SerializedObject(playerAsset);
            var activeInputProp = pso.FindProperty("activeInputHandler");
            if (activeInputProp != null)
            {
                activeInputProp.intValue = 0; // Legacy Input Manager
                pso.ApplyModifiedProperties();
            }
        }

        private static void BuildMainScene(Material[] preloadedMats)
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // 1. Lights for crisp 3D chess shading
            var sunGo = new GameObject("DirectionalLight");
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1.0f, 0.97f, 0.92f);
            sun.intensity = 1.25f;
            sun.shadows = LightShadows.Soft;
            sunGo.transform.rotation = Quaternion.Euler(52f, -35f, 0f);

            var fillGo = new GameObject("FillLight");
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.color = new Color(0.75f, 0.85f, 1.0f);
            fill.intensity = 0.45f;
            fill.shadows = LightShadows.None;
            fillGo.transform.rotation = Quaternion.Euler(35f, 145f, 0f);

            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.45f, 0.47f, 0.52f);

            // 2. Universal Main Camera (NO ARCore / ARSession dependency!)
            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            camGo.transform.position = Vector3.zero;
            camGo.transform.rotation = Quaternion.identity;
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.07f, 0.12f, 1f);
            cam.fieldOfView = 56f;
            cam.nearClipPlane = 0.08f;
            cam.farClipPlane = 26f;
            camGo.AddComponent<AudioListener>();

            // 3. UI Canvas + EventSystem
            var canvasGo = new GameObject("ARChessCanvas");
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;
            canvasGo.AddComponent<CanvasScaler>();
            canvasGo.AddComponent<GraphicRaycaster>();

            var esGo = new GameObject("EventSystem");
            esGo.AddComponent<EventSystem>();
            esGo.AddComponent<StandaloneInputModule>();

            // 4. AR Chess Application Root
            var appGo = new GameObject("ARChessApp");
            var firebaseSvc = appGo.AddComponent<FirebaseChessService>();

            var anchorCtrl = appGo.AddComponent<ARBoardAnchorController>();
            anchorCtrl.arCamera = cam;
            anchorCtrl.markerPhysicalSizeMeters = 0.15f;

            var board3D = appGo.AddComponent<ChessBoard3DController>();
            board3D.pawnMesh = LoadMeshAsset("Assets/ARChess/Models/Pawn.obj");
            board3D.rookMesh = LoadMeshAsset("Assets/ARChess/Models/Rook.obj");
            board3D.knightMesh = LoadMeshAsset("Assets/ARChess/Models/Knight.obj");
            board3D.bishopMesh = LoadMeshAsset("Assets/ARChess/Models/Bishop.obj");
            board3D.queenMesh = LoadMeshAsset("Assets/ARChess/Models/Queen.obj");
            board3D.kingMesh = LoadMeshAsset("Assets/ARChess/Models/King.obj");
            board3D.preloadedMaterials = preloadedMats;

            var videoCtrl = appGo.AddComponent<ARVideoController>();
            videoCtrl.promoClip = AssetDatabase.LoadAssetAtPath<VideoClip>(VideoClipPath);

            var audioMgr = appGo.AddComponent<ChessAudioManager>();
            audioMgr.moveClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/ARChess/Audio/move.wav");
            audioMgr.captureClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/ARChess/Audio/capture.wav");
            audioMgr.selectClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/ARChess/Audio/select.wav");
            audioMgr.checkClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/ARChess/Audio/check.wav");
            audioMgr.victoryClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/ARChess/Audio/victory.wav");

            var hudCtrl = appGo.AddComponent<ChessHUDController>();

            var gameMgr = appGo.AddComponent<ARChessGameManager>();
            gameMgr.mainCanvas = canvas;
            gameMgr.firebaseService = firebaseSvc;
            gameMgr.arAnchor = anchorCtrl;
            gameMgr.board3D = board3D;
            gameMgr.videoController = videoCtrl;
            gameMgr.audioManager = audioMgr;
            gameMgr.hud = hudCtrl;

            EditorSceneManager.SaveScene(scene, MainScenePath);
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(MainScenePath, true)
            };

            Debug.Log($"[ARChessBuilder] Saved Universal Main Scene: {MainScenePath}");
        }

        private static Mesh LoadMeshAsset(string objPath)
        {
            var all = AssetDatabase.LoadAllAssetsAtPath(objPath);
            foreach (var asset in all)
            {
                if (asset is Mesh mesh) return mesh;
            }
            Debug.LogWarning($"[ARChessBuilder] Mesh not found inside {objPath}");
            return null;
        }
    }
}

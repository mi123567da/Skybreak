using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Skybreak.Editor
{
    public static class SkyBuild
    {
        const string ScenePath = "Assets/Scenes/Relay09.unity";

        static string ReadProjectVersion()
        {
            var version = File.ReadAllText(Path.GetFullPath("../VERSION")).Trim();
            if (!System.Text.RegularExpressions.Regex.IsMatch(version, @"^[0-9]+\.[0-9]+\.[0-9]+$"))
                throw new BuildFailedException("Expected MAJOR.MINOR.PATCH in VERSION");
            return version;
        }

        [MenuItem("Skybreak/Prepare Windows project")]
        public static void Prepare()
        {
            PlayerSettings.companyName = "Skybreak";
            PlayerSettings.productName = "Skybreak";
            PlayerSettings.bundleVersion = ReadProjectVersion();
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, "games.skybreak.relay09");
            PlayerSettings.runInBackground = true;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1440;
            PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.allowFullscreenSwitch = true;
            PlayerSettings.SplashScreen.show = false;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.Standalone, ManagedStrippingLevel.Low);
            const string IconPath = "Assets/Skybreak/Icons/SkybreakIcon.png";
            if (File.Exists(IconPath))
            {
                AssetDatabase.ImportAsset(IconPath, ImportAssetOptions.ForceSynchronousImport);
                var ti = AssetImporter.GetAtPath(IconPath) as TextureImporter;
                if (ti != null)
                {
                    ti.textureType = TextureImporterType.Default;
                    ti.npotScale = TextureImporterNPOTScale.None;
                    ti.alphaIsTransparency = true;
                    ti.mipmapEnabled = false;
                    ti.isReadable = true;
                    ti.maxTextureSize = 1024;
                    ti.SaveAndReimport();
                }
                var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(IconPath);
                if (icon != null)
                {
                    PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
                    var sizes = PlayerSettings.GetIconSizes(NamedBuildTarget.Standalone, IconKind.Application);
                    if (sizes != null && sizes.Length > 0)
                    {
                        var icons = new Texture2D[sizes.Length];
                        for (int i = 0; i < icons.Length; i++) icons[i] = icon;
                        PlayerSettings.SetIcons(NamedBuildTarget.Standalone, icons, IconKind.Application);
                    }
                    Debug.Log("[SKY] Applied game icon from " + IconPath);
                }
            }
            foreach (string old in new[]{"Assets/Readme.asset", "Assets/TutorialInfo", "Assets/Scenes/SampleScene.unity"})
                if (File.Exists(old) || Directory.Exists(old)) AssetDatabase.DeleteAsset(old);
            if (!File.Exists(ScenePath)){
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                EditorSceneManager.SaveScene(scene, ScenePath);
            }
            EditorBuildSettings.scenes = new[] {new EditorBuildSettingsScene(ScenePath, true)};
            if (!AssetDatabase.IsValidFolder("Assets/Resources")) AssetDatabase.CreateFolder("Assets","Resources");
            foreach (var variant in new[]{ "Lit", "Unlit", "LitGlow", "LitMetal", "LitMap", "UnlitAlpha"}) {
                var shader = Shader.Find("Universal Render Pipeline/" + (variant.StartsWith("Unlit") ? "Unlit" : "Lit"));
                if (!shader) throw new Exception("Required URP shader missing");
                var path = "Assets/Resources/Keep" + variant + ".mat";
                if (File.Exists(path)) continue;
                var m = new Material(shader);
                if (variant == "LitGlow") {m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", Color.cyan);}
                if (variant == "LitMetal") m.SetFloat("_Metallic",0.5f);
                if (variant == "LitMap") m.SetTexture("_BaseMap",Texture2D.whiteTexture);
                if (variant == "UnlitAlpha") {
                    m.SetFloat("_Surface",1); m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    m.SetInt("_SrcBlend",5); m.SetInt("_DstBlend",10); m.SetInt("_ZWrite",0);
                    m.renderQueue=3000;
                }
                AssetDatabase.CreateAsset(m,path);
            }
            var urp=AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
            urp.supportsHDR=false;
            urp.supportsCameraDepthTexture=false;
            urp.supportsCameraOpaqueTexture=false;
            urp.msaaSampleCount=4;
            urp.shadowDistance=48;
            urp.shadowCascadeCount=2;
            urp.mainLightShadowmapResolution=2048;
            EditorUtility.SetDirty(urp);
            var renderer=AssetDatabase.LoadAssetAtPath<UniversalRendererData>("Assets/Settings/PC_Renderer.asset");
            renderer.renderingMode=RenderingMode.Forward;
            foreach(var feature in renderer.rendererFeatures){
                if(!feature || feature.name!="ScreenSpaceAmbientOcclusion")continue;
                feature.SetActive(false);
                EditorUtility.SetDirty(feature);
            }
            EditorUtility.SetDirty(renderer);
            AssetDatabase.SaveAssets();
            Debug.Log("[SKY] Windows configuration saved");
        }

        [MenuItem("Skybreak/Build Windows")]
        public static void Windows()
        {
            Prepare();
            if(Application.isBatchMode)EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
            StageBaker.BakeAll();
            BuildWindowsAt(Path.GetFullPath("../Builds/Windows/Skybreak.exe"));
        }

        // A code-only review uses the current settings and baked stages. Never
        // rewrite the developer build, import settings or a previous review.
        [MenuItem("Skybreak/Build Windows Review")]
        public static void WindowsReview()
        {
            var version = ReadProjectVersion();
            if (PlayerSettings.bundleVersion != version)
                throw new BuildFailedException("Unity bundleVersion differs from VERSION");
            var folder = Path.GetFullPath($"../Builds/Skybreak-v{version}-Windows-x64");
            if (Directory.Exists(folder))
                throw new BuildFailedException("Review output already exists: " + folder);
            for (int stage = 0; stage < 5; stage++)
                if (!File.Exists($"Assets/Resources/Stages/Stage{stage}.prefab"))
                    throw new BuildFailedException("Bake all stages before building a review");
            BuildWindowsAt(Path.Combine(folder, "Skybreak.exe"));
        }

        static void BuildWindowsAt(string dest)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                scenes = new []{ScenePath}, target = BuildTarget.StandaloneWindows64,
                locationPathName = dest, options = BuildOptions.CompressWithLz4
            });
            Debug.Log("[SKY] " + report.summary.result + " " + report.summary.totalSize + " bytes");
            if(report.summary.result!=BuildResult.Succeeded) throw new Exception("Windows build failed");
        }
    }
}

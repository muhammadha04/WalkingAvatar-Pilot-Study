using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace WalkingEyeExperiment.EditorTools
{
    /// <summary>
    /// Creates the sky material for the open experimental space as a real project asset under a Resources folder.
    ///
    /// It has to be an asset rather than a material built at runtime: a shader is only included in a player build if
    /// something in the build references it, and Shader.Find for a shader nothing references returns null on the
    /// headset while still working in the editor. That failure mode has already cost this project once, so the sky
    /// is an asset and the runtime only loads it.
    /// </summary>
    [InitializeOnLoad]
    public static class OpenSpaceAssets
    {
        const string Dir = "Assets/ExperimentIntegration/Resources/Environment";
        const string SkyPath = Dir + "/OpenSky.mat";
        const string TexPath = Dir + "/OpenSkyGradient.png";
        const string Request = "Temp/env_assets.request";

        static OpenSpaceAssets() { EditorApplication.update += Poll; }

        static void Poll()
        {
            if (!File.Exists(Request)) return;
            try { Build(); }
            finally { File.Delete(Request); }
        }

        [MenuItem("Walking Study/Environment/Build open-space assets")]
        public static void Build()
        {
            Directory.CreateDirectory(Dir);

            // A generated equirectangular gradient rather than Skybox/Procedural. The procedural sky is an
            // atmospheric model: a thick atmosphere puts a bright scattering band on the horizon, a thin one turns
            // the zenith nearly black, and neither is the even, neutral sky this experiment wants. A gradient also
            // occupies exactly the slot an imported HDR sky would, so swapping one in later changes nothing else.
            var tex = BuildGradientPanorama();
            File.WriteAllBytes(TexPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(TexPath, ImportAssetOptions.ForceUpdate);
            if (AssetImporter.GetAtPath(TexPath) is TextureImporter imp)
            {
                imp.textureShape = TextureImporterShape.Texture2D;
                imp.wrapMode = TextureWrapMode.Repeat;
                imp.mipmapEnabled = true;
                imp.maxTextureSize = 1024;
                imp.SaveAndReimport();
            }
            var panorama = AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath);

            var shader = Shader.Find("Skybox/Panoramic");
            if (shader == null) { Report("SKY ERROR: built-in 'Skybox/Panoramic' shader not found."); return; }
            var sky = AssetDatabase.LoadAssetAtPath<Material>(SkyPath);
            if (sky == null) { sky = new Material(shader); AssetDatabase.CreateAsset(sky, SkyPath); }
            sky.shader = shader;
            sky.SetTexture("_MainTex", panorama);
            sky.SetFloat("_Mapping", 1f);          // latitude-longitude layout
            sky.SetFloat("_ImageType", 0f);        // full sphere
            sky.SetFloat("_Exposure", 1f);
            sky.SetFloat("_Rotation", 0f);
            EditorUtility.SetDirty(sky);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Report($"SKY OK: {SkyPath} (Skybox/Panoramic, generated neutral gradient, no sun and no landmarks)");
        }

        /// <summary>
        /// A vertical grey gradient with no sun, no clouds and no horizontal structure, so nothing in the sky marks a
        /// direction or the location of the upcoming turn. The lower hemisphere is held at the floor colour so the
        /// ground plane meets the sky without a step.
        /// </summary>
        static Texture2D BuildGradientPanorama()
        {
            const int W = 512, H = 256;
            var t = new Texture2D(W, H, TextureFormat.RGBA32, false);
            Color zenith  = new Color(0.760f, 0.790f, 0.830f);
            Color horizon = new Color(0.690f, 0.695f, 0.700f);
            Color ground  = OpenSpaceEnvironment.FloorColour;
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                // v = 0 at the bottom of the sphere, 1 at the top; 0.5 is the horizon.
                float v = (y + 0.5f) / H;
                Color c = v >= 0.5f
                    ? Color.Lerp(horizon, zenith, Mathf.SmoothStep(0f, 1f, (v - 0.5f) / 0.5f))
                    : Color.Lerp(ground, horizon, Mathf.SmoothStep(0f, 1f, v / 0.5f));
                for (int x = 0; x < W; x++) px[y * W + x] = c;
            }
            t.SetPixels32(px);
            t.Apply(false, false);
            return t;
        }

        static void Report(string line)
        {
            Debug.Log("[OpenSpaceAssets] " + line);
            Directory.CreateDirectory("IntegrationEvidence");
            File.AppendAllText("IntegrationEvidence/open-space.txt",
                System.DateTime.Now.ToString("o") + " " + line + "\n");
        }
    }
}

using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace WalkingEyeExperiment.Editor
{
    /// <summary>Shaders fetched with Shader.Find at runtime are stripped from a player build unless something
    /// references them, so the menu laser, the contact shadows and the stick and point-light figures can all be
    /// present in the editor and invisible on the headset. This puts the ones the runtime looks up by name into
    /// Always Included Shaders, once, so a Quest build keeps them.</summary>
    [InitializeOnLoad]
    static class EnsureRuntimeShaders
    {
        static readonly string[] Needed =
        {
            "Universal Render Pipeline/Unlit",
            "Universal Render Pipeline/Lit",
            "Unlit/Color",
            "Sprites/Default"
        };

        static EnsureRuntimeShaders()
        {
            EditorApplication.delayCall += Ensure;
        }

        const string RayMaterial = "Assets/ExperimentIntegration/Resources/StudyPointerRay.mat";

        /// <summary>A material asset under Resources is never stripped, so the laser is guaranteed a shader on the
        /// headset even if Shader.Find comes back empty in the player.</summary>
        static void EnsurePointerMaterial()
        {
            if (AssetDatabase.LoadAssetAtPath<Material>(RayMaterial)) return;
            Shader shader = null;
            foreach (var n in new[] { "Universal Render Pipeline/Unlit", "Unlit/Color", "Sprites/Default" })
            { shader = Shader.Find(n); if (shader) break; }
            if (!shader) return;
            var mat = new Material(shader) { name = "StudyPointerRay" };
            var c = new Color(.36f, .61f, 1f, .85f);
            mat.color = c;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", c);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 0);
            mat.renderQueue = 3100;
            AssetDatabase.CreateAsset(mat, RayMaterial);
            AssetDatabase.SaveAssets();
            Debug.Log("[Shaders] created " + RayMaterial + " so the menu laser keeps its shader in a Quest build.");
        }

        static void Ensure()
        {
            EnsurePointerMaterial();
            var settings = GraphicsSettings.GetGraphicsSettings();
            if (!settings) return;
            var so = new SerializedObject(settings);
            var list = so.FindProperty("m_AlwaysIncludedShaders");
            if (list == null) return;

            var have = new System.Collections.Generic.HashSet<string>();
            for (int i = 0; i < list.arraySize; i++)
            {
                var sh = list.GetArrayElementAtIndex(i).objectReferenceValue as Shader;
                if (sh) have.Add(sh.name);
            }

            int added = 0;
            foreach (var name in Needed)
            {
                if (have.Contains(name)) continue;
                var shader = Shader.Find(name);
                if (!shader) continue;
                list.InsertArrayElementAtIndex(list.arraySize);
                list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = shader;
                added++;
            }
            if (added == 0) return;
            so.ApplyModifiedProperties();
            AssetDatabase.SaveAssetIfDirty(settings);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Shaders] added {added} runtime-looked-up shader(s) to Always Included Shaders so the Quest build keeps them.");
        }
    }
}

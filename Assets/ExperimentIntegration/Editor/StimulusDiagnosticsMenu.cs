using UnityEditor;
using UnityEngine;

namespace WalkingEyeExperiment.Editor
{
    /// <summary>Opens the stimulus inspector during Play Mode: Experiment Integration > Stimulus Inspector.</summary>
    public static class StimulusDiagnosticsMenu
    {
        [MenuItem("Experiment Integration/Stimulus Inspector %#d", false, 40)]
        public static void OpenInspector()
        {
            if (!Application.isPlaying)
            { EditorUtility.DisplayDialog("Stimulus inspector", "Enter Play Mode first — the inspector plays the clips on the real figure.", "OK"); return; }

            var existing = Object.FindFirstObjectByType<StimulusDiagnostics>();
            if (existing) { Object.Destroy(existing.gameObject); return; }      // toggle

            var platform = Object.FindFirstObjectByType<SeatedWalkingPlatform>();
            var camera = Camera.main ?? Object.FindFirstObjectByType<Camera>();
            if (!camera) { Debug.LogError("[Diagnostics] no camera in the scene"); return; }
            var rig = Object.FindFirstObjectByType<OVRCameraRig>();
            Transform head = rig && rig.centerEyeAnchor ? rig.centerEyeAnchor : camera.transform;
            float floor = platform ? platform.ValidatedFloorY : 0f;   // SeatedWalkingPlatform exposes the confirmed floor
            StimulusDiagnostics.Open(platform ? platform.avatarPrefab : null, platform ? platform.avatarRigAsset : null, camera, head, floor);
            Debug.Log("[Diagnostics] stimulus inspector open — library '" + MocapClipLibrary.Folder + "'");
        }

        [MenuItem("Experiment Integration/Motion Library/Use the stimulus set (filtered)", false, 50)]
        public static void UseStimulusSet() => SwitchLibrary("SourceMotion");

        [MenuItem("Experiment Integration/Motion Library/Use every retargeted clip (inspection)", false, 51)]
        public static void UseEveryClip() => SwitchLibrary("SourceMotionAll");

        /// <summary>Points Resources/MotionSource.txt at another baked library and reloads it.</summary>
        static void SwitchLibrary(string folder)
        {
            const string file = "Assets/ExperimentIntegration/Resources/MotionSource.txt";
            if (!System.IO.Directory.Exists("Assets/ExperimentIntegration/Resources/" + folder))
            { EditorUtility.DisplayDialog("Motion library", "Resources/" + folder + " has not been baked yet.", "OK"); return; }
            System.IO.File.WriteAllText(file, folder);
            AssetDatabase.ImportAsset(file);
            MocapClipLibrary.ClearCache();
            var library = MocapClipLibrary.Load();
            Debug.Log($"[Library] active = {MocapClipLibrary.Folder} ({library.Clips.Count} clips)");
            ReportLibrary();
        }

        [MenuItem("Experiment Integration/Report Active Motion Library", false, 41)]
        public static void ReportLibrary()
        {
            MocapClipLibrary.ClearCache();
            var library = MocapClipLibrary.Load();
            var text = new System.Text.StringBuilder();
            text.AppendLine("Resources folder: " + MocapClipLibrary.Folder);
            text.AppendLine("Clips: " + library.Clips.Count + (string.IsNullOrEmpty(library.Error) ? "" : "   ERROR: " + library.Error));
            text.AppendLine("Attribution: " + library.Attribution);
            foreach (var c in library.Clips)
                text.AppendLine($"  {c.info.id,-42} {c.maneuver,-12} T0 {c.T0,6:0.000}s  turn {c.info.measuredTurnDeg,7:+0.0;-0.0}°  " +
                                $"{(c.info.mirrored ? "MIRRORED " : "")}take {c.info.sourceTake}");
            Debug.Log("[Library]\n" + text);
            System.IO.Directory.CreateDirectory("IntegrationEvidence");
            System.IO.File.WriteAllText("IntegrationEvidence/active-motion-library.txt", System.DateTime.Now.ToString("o") + "\n" + text);
        }
    }
}

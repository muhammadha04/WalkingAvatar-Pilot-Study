using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace WalkingEyeExperiment.Editor
{
    /// <summary>
    /// Builds and switches the demonstration profile, and gives the iClone baker a request file so it can be driven
    /// without the menu. Nothing here writes to the scientific libraries: the demonstration set is its own Resources
    /// folder and its own selection file (GuideClipsDemo.txt).
    /// </summary>
    [InitializeOnLoad]
    public static class DemonstrationProfileMenu
    {
        const string Request = "Temp/guide_bake.request";
        const string FlagAsset = "Assets/ExperimentIntegration/Resources/DemoProfile.txt";
        const string SourceFile = "Assets/ExperimentIntegration/Resources/MotionSource.txt";
        const string DemoOut = "Assets/ExperimentIntegration/Resources/DemoMotion";

        static DemonstrationProfileMenu() { EditorApplication.update += Poll; }

        static void Poll()
        {
            if (!File.Exists(Request) || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            string[] lines;
            try { lines = File.ReadAllLines(Request); File.Delete(Request); } catch { return; }
            string folder = "Assets/GuideCharacter", outFolder = DemoOut, select = "GuideClipsDemo.txt";
            bool activate = false;
            foreach (var l in lines.Select(x => x.Trim()))
            {
                if (l.StartsWith("folder=")) folder = l.Substring(7).Trim();
                else if (l.StartsWith("out=")) outFolder = l.Substring(4).Trim();
                else if (l.StartsWith("select=")) select = l.Substring(7).Trim();
                else if (l.StartsWith("activate=")) activate = l.Substring(9).Trim() == "1";
            }
            string report;
            try { report = GuideMotionBaker.Bake(folder, outFolder, select, activate); }
            catch (Exception e) { report = "GUIDE BAKE ERROR " + e; }
            Directory.CreateDirectory("IntegrationEvidence");
            File.WriteAllText("IntegrationEvidence/demo-bake.txt", DateTime.Now.ToString("o") + "\n" + report);
            Debug.Log("[Demo] " + report);
        }

        [MenuItem("Experiment Integration/Demonstration/Turn demonstration profile ON", false, 60)]
        public static void TurnOn() => SetDemo(true);

        [MenuItem("Experiment Integration/Demonstration/Turn demonstration profile OFF", false, 61)]
        public static void TurnOff() => SetDemo(false);

        static void SetDemo(bool on)
        {
            if (on && !Directory.Exists(DemoOut))
            { EditorUtility.DisplayDialog("Demonstration", "The demonstration library has not been baked yet.", "OK"); return; }
            File.WriteAllText(FlagAsset, on ? "1" : "0");
            File.WriteAllText(SourceFile, on ? DemoProfile.Library : "SourceMotion");
            AssetDatabase.ImportAsset(FlagAsset); AssetDatabase.ImportAsset(SourceFile);
            DemoProfile.ClearCache();
            MocapClipLibrary.ClearCache();
            var library = MocapClipLibrary.Load();
            MocapFigure.Profile = DemoProfile.ProfileFor(false);
            Debug.Log($"[Demo] demonstration profile {(on ? "ON" : "OFF")} — library '{MocapClipLibrary.Folder}' " +
                      $"({library.Clips.Count} clips), rendering profile {MocapFigure.Profile}");
        }

        [MenuItem("Experiment Integration/Demonstration/Report demonstration library", false, 62)]
        public static void Report()
        {
            MocapClipLibrary.ClearCache();
            var lib = MocapClipLibrary.Load();
            var text = new System.Text.StringBuilder($"library {MocapClipLibrary.Folder}, {lib.Clips.Count} clips, demo profile {(DemoProfile.Active ? "ON" : "OFF")}\n");
            foreach (var c in lib.Clips)
                text.AppendLine($"  {c.info.id,-34} {c.maneuver,-12} T0 {c.T0,5:0.00}s  turn {c.info.measuredTurnDeg,7:+0.0;-0.0}°  " +
                                $"{(c.info.mirrored ? "mirrored" : "direct  ")}  take {c.info.sourceTake}");
            Debug.Log("[Demo]\n" + text);
            Directory.CreateDirectory("IntegrationEvidence");
            File.WriteAllText("IntegrationEvidence/demo-library.txt", DateTime.Now.ToString("o") + "\n" + text);
        }
    }
}

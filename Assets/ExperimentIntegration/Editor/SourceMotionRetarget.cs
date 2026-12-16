using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace WalkingEyeExperiment.Editor
{
    /// <summary>
    /// Retargets recorded motion-capture events (CMU / LAFAN1 BVH excerpts exported by export_source_events.py) onto the
    /// experiment's display character with Unity's own humanoid retargeting:
    ///  1. the source skeleton is rebuilt from the recording (bone offsets, the recording's own T-pose) and given a humanoid
    ///     Avatar (AvatarBuilder);
    ///  2. every recorded frame is posed on that skeleton and read back as a human pose (HumanPoseHandler: body position,
    ///     body rotation, muscles);
    ///  3. the poses are written as a humanoid AnimationClip (RootT/RootQ + muscle curves), which any humanoid character -
    ///     here HD Aaron - plays. Nothing is smoothed, filtered, mirrored, spliced or edited here;
    ///     events the exporter already mirrored say so ("mirrored": true), and that is carried into SourceIndex.txt.
    /// Each clip is one continuous excerpt of one recording. Output: Assets/SourceMotion/Retargeted/&lt;event&gt;.anim plus
    /// GuideClips.txt / GuideOnsets.txt / SourceIndex.txt, then GuideMotionBaker.BakeAnimFolder bakes the joint data for the
    /// point-light and stick figures from the same clips on the same character.
    /// Trigger: Temp/source_retarget.request (optional lines: events=&lt;dir&gt;, character=&lt;prefab&gt;, activate=1).
    /// Report: IntegrationEvidence/source-retarget.txt
    /// </summary>
    [InitializeOnLoad]
    public static class SourceMotionRetarget
    {
        const string Request = "Temp/source_retarget.request";
        const string DefaultEvents = "SourceMotionData/events";
        const string Folder = "Assets/SourceMotion";
        const string ClipFolder = Folder + "/Retargeted";
        const string OutResources = "Assets/ExperimentIntegration/Resources/SourceMotion";
        const string DefaultCharacter = "Assets/GuideCharacterCC/Prefabs/Guide_L60.prefab";
        static readonly CultureInfo C = CultureInfo.InvariantCulture;

        [Serializable]
        class EventFile
        {
            public string id, source, trial, direction, license;
            public float fps, t0, t0InTrial, excerptStartInTrial, approachBeforeT0, turnDeg;
            public int frames;
            public bool mirrored;   // the exporter reflected this event left-right (absent = false = as recorded)
            public string[] names;
            public int[] parents;
            public float[] offsets, rest, root, rot;
        }

        // Humanoid bone for each source joint name (CMU cgspeed BVH and LAFAN1 BVH skeletons).
        static readonly Dictionary<string, string> HumanMap = new Dictionary<string, string>
        {
            { "Hips", "Hips" },
            // LAFAN1
            { "LeftUpLeg", "LeftUpperLeg" }, { "LeftLeg", "LeftLowerLeg" }, { "LeftFoot", "LeftFoot" }, { "LeftToe", "LeftToes" },
            { "RightUpLeg", "RightUpperLeg" }, { "RightLeg", "RightLowerLeg" }, { "RightFoot", "RightFoot" }, { "RightToe", "RightToes" },
            { "LeftShoulder", "LeftShoulder" }, { "LeftArm", "LeftUpperArm" }, { "LeftForeArm", "LeftLowerArm" }, { "LeftHand", "LeftHand" },
            { "RightShoulder", "RightShoulder" }, { "RightArm", "RightUpperArm" }, { "RightForeArm", "RightLowerArm" }, { "RightHand", "RightHand" },
            { "Neck", "Neck" }, { "Head", "Head" },
            // CMU extras
            { "LeftToeBase", "LeftToes" }, { "RightToeBase", "RightToes" },
        };
        static readonly Dictionary<string, string> SpineLafan = new Dictionary<string, string> { { "Spine", "Spine" }, { "Spine1", "Chest" }, { "Spine2", "UpperChest" } };
        static readonly Dictionary<string, string> SpineCmu = new Dictionary<string, string> { { "LowerBack", "Spine" }, { "Spine", "Chest" }, { "Spine1", "UpperChest" } };

        static SourceMotionRetarget() { EditorApplication.update += Poll; }

        static void Poll()
        {
            if (!File.Exists(Request) || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            string[] lines;
            try { lines = File.ReadAllLines(Request); File.Delete(Request); } catch { return; }
            string events = DefaultEvents, character = DefaultCharacter, outFolder = OutResources;
            bool activate = false, useExclusions = true;
            foreach (var l in lines.Select(x => x.Trim()))
            {
                if (l.StartsWith("events=")) events = l.Substring(7).Trim();
                else if (l.StartsWith("character=")) character = l.Substring(10).Trim();
                else if (l.StartsWith("activate=")) activate = l.Substring(9).Trim() == "1";
                else if (l.StartsWith("out=")) outFolder = l.Substring(4).Trim();
                else if (l.StartsWith("exclusions=")) useExclusions = l.Substring(11).Trim() != "0";
            }
            string rep;
            try { rep = Run(events, character, activate, outFolder, useExclusions); } catch (Exception e) { rep = "RETARGET ERROR " + e; }
            Directory.CreateDirectory("IntegrationEvidence");
            File.WriteAllText("IntegrationEvidence/source-retarget.txt", DateTime.Now.ToString("o") + "\n" + rep);
        }

        public static string Run(string eventsDir, string characterPath, bool activate, string outFolder = OutResources, bool useExclusions = true)
        {
            var report = new StringBuilder();
            var files = Directory.Exists(eventsDir) ? Directory.GetFiles(eventsDir, "*.json").Where(f => !f.EndsWith("index.json")).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray() : new string[0];
            if (files.Length == 0) return "no event files in " + eventsDir;
            Directory.CreateDirectory(ClipFolder);
            var onsets = new StringBuilder("# <clip> <T0 s in the clip> <method>  (written by SourceMotionRetarget from the source analysis)\n");
            var index = new StringBuilder("# id | source take | source | licence | mirrored (1 = left-right mirror image of the take)\n");
            var names = new List<string>();
            // <events>/../exclude.txt: "<id> <reason>" - retargeted for the record, but left out of the stimulus set.
            var exclude = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string exFile = Path.Combine(Path.GetDirectoryName(eventsDir.TrimEnd('/', '\\')) ?? "", "exclude.txt");
            if (useExclusions && File.Exists(exFile))
                foreach (var l in File.ReadAllLines(exFile).Select(x => x.Trim()).Where(x => x.Length > 0 && !x.StartsWith("#")))
                {
                    int sp = l.IndexOf(' '); exclude[sp > 0 ? l.Substring(0, sp) : l] = sp > 0 ? l.Substring(sp + 1).Trim() : "excluded";
                }
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                foreach (var file in files)
                {
                    var ev = JsonUtility.FromJson<EventFile>(File.ReadAllText(file));
                    string err = Retarget(ev, scene, out var clip, out string note);
                    if (err != null) { report.AppendLine($"FAILED {ev?.id ?? file}: {err}"); continue; }
                    string path = ClipFolder + "/" + ev.id + ".anim";
                    var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
                    if (existing) { EditorUtility.CopySerialized(clip, existing); EditorUtility.SetDirty(existing); }
                    else AssetDatabase.CreateAsset(clip, path);
                    if (exclude.TryGetValue(ev.id, out var why)) report.AppendLine($"   {ev.id} NOT SELECTED: {why}");
                    else names.Add(ev.id);
                    bool straight = ev.id.EndsWith("__Straight", StringComparison.OrdinalIgnoreCase);
                    if (!straight)
                        onsets.AppendLine($"{ev.id} {ev.t0.ToString("0.0000", C)} first departure of the gait-template-removed hips path in the original recording (source analysis, {ev.source} {ev.trial} at {ev.t0InTrial.ToString("0.000", C)} s)");
                    string window = $"{ev.excerptStartInTrial.ToString("0.000", C)}-{(ev.excerptStartInTrial + (ev.frames - 1) / ev.fps).ToString("0.000", C)} s";
                    // Attribution has to name the real source: these are differently licensed datasets, and
                    // CC BY 4.0 requires correct credit. Anything unknown says so rather than guessing.
                    string src = ev.source == "LAFAN1"
                        ? $"Ubisoft La Forge Animation Dataset (LAFAN1) {ev.trial}.bvh, {window}"
                        : ev.source == "CMU"
                        ? $"CMU Graphics Lab Motion Capture Database trial {ev.trial} (cgspeed BVH), {window}"
                        : ev.source != null && ev.source.StartsWith("Zenodo")
                        ? $"Full-Body 3D Human Gait Dataset (Zenodo 12818935, CC BY 4.0), Xsens Awinda 60 Hz, {ev.trial}, {window}; "
                          + "joint rotations derived from segment positions; head orientation ESTIMATED, not measured"
                        : $"{ev.source} {ev.trial}, {window}";
                    index.AppendLine($"{ev.id} | {ev.source}:{ev.trial} | {src} | {ev.license} | {(ev.mirrored ? 1 : 0)}");
                    report.AppendLine($"OK {ev.id}: {ev.frames} frames @ {ev.fps:0} Hz, {clip.length:0.00} s, T0 {ev.t0:0.000} s, approach {ev.approachBeforeT0:0.00} s, turn {ev.turnDeg:+0.0;-0.0}° {note}");
                }
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
            AssetDatabase.SaveAssets();
            File.WriteAllText(Folder + "/GuideOnsets.txt", onsets.ToString());
            File.WriteAllText(Folder + "/SourceIndex.txt", index.ToString());
            File.WriteAllText(Folder + "/GuideClips.txt", "# display character for every clip (HD Aaron, CC/iC Unity Tools build)\ncharacter: " + characterPath + "\n" + string.Join("\n", names) + "\n");
            AssetDatabase.Refresh();
            report.AppendLine($"{names.Count} clip(s) -> {ClipFolder}");
            report.AppendLine(GuideMotionBaker.BakeAnimFolder(Folder, outFolder, activate));
            return report.ToString();
        }

        static Vector3 V(float[] a, int i) => new Vector3(a[3 * i], a[3 * i + 1], a[3 * i + 2]);
        static Quaternion Q(float[] a, int i) => new Quaternion(a[4 * i], a[4 * i + 1], a[4 * i + 2], a[4 * i + 3]);

        static string Retarget(EventFile ev, Scene scene, out AnimationClip clip, out string note)
        {
            clip = null; note = "";
            if (ev == null || ev.names == null || ev.names.Length == 0) return "unreadable event file";
            int J = ev.names.Length;
            if (ev.rot.Length != ev.frames * J * 4 || ev.root.Length != ev.frames * 3) return "array sizes do not match frames x joints";
            bool cmu = ev.names.Contains("LowerBack");
            var spine = cmu ? SpineCmu : SpineLafan;

            // 1. Source skeleton in its recorded T-pose.
            var rootGo = new GameObject("SourceRoot_" + ev.id);
            SceneManager.MoveGameObjectToScene(rootGo, scene);
            var t = new Transform[J];
            for (int j = 0; j < J; j++)
            {
                t[j] = new GameObject(ev.names[j]).transform;
                t[j].SetParent(ev.parents[j] < 0 ? rootGo.transform : t[ev.parents[j]], false);
                t[j].localPosition = ev.parents[j] < 0 ? Vector3.zero : V(ev.offsets, j);
                t[j].localRotation = Q(ev.rest, j).normalized;
            }
            float minY = t.Min(x => x.position.y);
            t[0].localPosition = new Vector3(0f, -minY, 0f);   // feet on the ground in the T-pose

            var human = new List<HumanBone>();
            foreach (var x in t)
            {
                string hn = HumanMap.TryGetValue(x.name, out var a) ? a : spine.TryGetValue(x.name, out var b) ? b : null;
                if (hn != null) human.Add(new HumanBone { humanName = hn, boneName = x.name, limit = new HumanLimit { useDefaultValues = true } });
            }
            var skel = new List<SkeletonBone> { new SkeletonBone { name = rootGo.name, position = Vector3.zero, rotation = Quaternion.identity, scale = Vector3.one } };
            foreach (var x in rootGo.GetComponentsInChildren<Transform>().Where(x => x != rootGo.transform))
                skel.Add(new SkeletonBone { name = x.name, position = x.localPosition, rotation = x.localRotation, scale = Vector3.one });
            var hd = new HumanDescription
            {
                human = human.ToArray(), skeleton = skel.ToArray(),
                upperArmTwist = .5f, lowerArmTwist = .5f, upperLegTwist = .5f, lowerLegTwist = .5f,
                armStretch = .05f, legStretch = .05f, feetSpacing = 0f, hasTranslationDoF = false
            };
            var avatar = AvatarBuilder.BuildHumanAvatar(rootGo, hd);
            if (!avatar || !avatar.isValid || !avatar.isHuman) { UnityEngine.Object.DestroyImmediate(rootGo); return "AvatarBuilder could not build a humanoid avatar for the source skeleton"; }
            avatar.name = ev.id + "_sourceAvatar";
            var handler = new HumanPoseHandler(avatar, rootGo.transform);

            // 2. Every recorded frame as a human pose.
            var pose = new HumanPose();
            int M = HumanTrait.MuscleCount;
            var musc = new float[ev.frames, M]; var bodyP = new Vector3[ev.frames]; var bodyQ = new Quaternion[ev.frames];
            for (int f = 0; f < ev.frames; f++)
            {
                t[0].localPosition = V(ev.root, f);
                for (int j = 0; j < J; j++) t[j].localRotation = Q(ev.rot, f * J + j).normalized;
                handler.GetHumanPose(ref pose);
                bodyP[f] = pose.bodyPosition; bodyQ[f] = pose.bodyRotation;
                if (f > 0 && Quaternion.Dot(bodyQ[f], bodyQ[f - 1]) < 0f) bodyQ[f] = new Quaternion(-bodyQ[f].x, -bodyQ[f].y, -bodyQ[f].z, -bodyQ[f].w);
                for (int m = 0; m < M; m++) musc[f, m] = pose.muscles[m];
            }
            handler.Dispose();
            UnityEngine.Object.DestroyImmediate(rootGo);
            UnityEngine.Object.DestroyImmediate(avatar);

            // 3. Humanoid clip. Keys at the recorded frames; clamped-auto tangents (no overshoot between frames).
            var ac = new AnimationClip { name = ev.id, frameRate = ev.fps };
            clip = ac;
            void Curve(string prop, Func<int, float> value)
            {
                var keys = new Keyframe[ev.frames];
                for (int f = 0; f < ev.frames; f++) keys[f] = new Keyframe(f / ev.fps, value(f));
                var c = new AnimationCurve(keys);
                for (int k = 0; k < keys.Length; k++) { AnimationUtility.SetKeyLeftTangentMode(c, k, AnimationUtility.TangentMode.ClampedAuto); AnimationUtility.SetKeyRightTangentMode(c, k, AnimationUtility.TangentMode.ClampedAuto); }
                AnimationUtility.SetEditorCurve(ac, EditorCurveBinding.FloatCurve("", typeof(Animator), prop), c);
            }
            Curve("RootT.x", f => bodyP[f].x); Curve("RootT.y", f => bodyP[f].y); Curve("RootT.z", f => bodyP[f].z);
            Curve("RootQ.x", f => bodyQ[f].x); Curve("RootQ.y", f => bodyQ[f].y); Curve("RootQ.z", f => bodyQ[f].z); Curve("RootQ.w", f => bodyQ[f].w);
            int written = 0; float maxAbs = 0f; string maxName = "";
            for (int m = 0; m < M; m++)
            {
                string n = HumanTrait.MuscleName[m];
                if (IsFinger(n)) continue;          // the recordings have no finger joints: fingers stay at the neutral pose
                int mm = m;
                Curve(n, f => musc[f, mm]); written++;
                for (int f = 0; f < ev.frames; f++) if (Mathf.Abs(musc[f, m]) > maxAbs) { maxAbs = Mathf.Abs(musc[f, m]); maxName = n; }
            }
            var settings = AnimationUtility.GetAnimationClipSettings(ac);
            // Same root settings as the imported guide clips (GuideMotionBaker.SetupClip): root rotation, height and XZ position
            // all "baked into pose", based upon the original - the whole recorded body motion stays in the body, so the
            // character walks and turns exactly as recorded whether or not the Animator applies root motion.
            settings.loopTime = false; settings.loopBlend = false; settings.heightFromFeet = false;
            settings.loopBlendOrientation = true; settings.loopBlendPositionY = true; settings.loopBlendPositionXZ = true;
            settings.keepOriginalOrientation = true; settings.keepOriginalPositionY = true; settings.keepOriginalPositionXZ = true;
            AnimationUtility.SetAnimationClipSettings(ac, settings);
            note = $"({written} muscle curves; largest |muscle| {maxAbs:0.00} on {maxName}{(maxAbs >= .999f ? " - AT THE MUSCLE LIMIT" : "")})";
            return null;
        }

        static readonly string[] Fingers = { "Thumb", "Index", "Middle", "Ring", "Little" };
        static bool IsFinger(string muscle) => Fingers.Any(f => muscle.Contains(" " + f + " "));
    }
}

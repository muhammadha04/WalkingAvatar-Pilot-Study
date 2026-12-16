using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using PerceptionPilot;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;

namespace WalkingEyeExperiment.Editor
{
    /// <summary>
    /// Bakes walking clips made in iClone / Character Creator into the experiment's clip format, so the realistic
    /// character, the point-light figure and the stick figure all show the same take:
    ///  * the character plays its own AnimationClip (no retargeting);
    ///  * the point-light / stick joints are the same character's skeleton joints, sampled from that clip with the same
    ///    evaluation the runtime uses (PlayableGraph, applyRootMotion off).
    /// Output: Assets/ExperimentIntegration/Resources/GuideMotion/ (manifest.json, one .bytes per clip, clips.asset) and
    /// Resources/MotionSource.txt = "GuideMotion" (delete that file, or write "Mocap" in it, to go back to the CMU clips).
    ///
    /// Maneuver labels come from the clip name when it contains one (Straight, TurnLeft30 ... TurnRight90, StairsUp,
    /// StairsDown); otherwise from the measured heading change / height change. T0 (maneuver onset) is detected from the
    /// hips path: the heading of the last stride (window = one measured stride period, which averages out the side-to-side
    /// sway) departing from the approach heading; for stairs, the stride-averaged hips height departing from the approach
    /// level; straight clips get a pseudo T0 with at least 3 s of walking before it.
    /// </summary>
    [InitializeOnLoad]
    public static class GuideMotionBaker
    {
        // Diagnostics: write Temp/guide_dump.request to dump every take's full hips / ankle path to IntegrationEvidence/guide_takes.
        static GuideMotionBaker() { EditorApplication.update += PollDump; }
        static void PollDump()
        {
            const string req = "Temp/guide_dump.request";
            if (!File.Exists(req) || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            try { File.Delete(req); } catch { return; }
            string rep;
            try { rep = DumpTakes("Assets/GuideCharacter"); } catch (Exception e) { rep = "DUMP ERROR " + e; }
            Directory.CreateDirectory("IntegrationEvidence");
            File.WriteAllText("IntegrationEvidence/guide_dump_report.txt", DateTime.Now.ToString("o") + "\n" + rep);
        }

        /// <summary>Samples each take's full clip (&lt;file&gt;__full) and writes t, hips, left/right ankle positions as CSV.</summary>
        public static string DumpTakes(string folder)
        {
            var report = new StringBuilder();
            var models = AssetDatabase.FindAssets("t:Model", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath).Distinct().OrderBy(p => p).ToList();
            string charPath = models.FirstOrDefault(p => AssetDatabase.LoadAllAssetsAtPath(p).OfType<Mesh>().Any());
            if (charPath == null) return "no character";
            var character = AssetDatabase.LoadAssetAtPath<GameObject>(charPath);
            var avatar = AssetDatabase.LoadAllAssetsAtPath(charPath).OfType<Avatar>().FirstOrDefault(a => a && a.isHuman);
            string outDir = "IntegrationEvidence/guide_takes";
            Directory.CreateDirectory(outDir);
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var go = Spawn(character, avatar, scene, out var animator);
                var bones = BoneSet.From(animator);
                int J = MocapClipLibrary.JointNames.Length;
                foreach (var path in models)
                    foreach (var clip in AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>())
                    {
                        if (clip.name.StartsWith("__preview__")) continue;
                        var data = SampleClip(go, animator, bones, clip, out int frames);
                        var sb = new StringBuilder("t,hx,hy,hz,lax,lay,laz,rax,ray,raz\n");
                        for (int f = 0; f < frames; f++)
                        {
                            Vector3 h = data[f * J + MocapClipLibrary.Hips], l = data[f * J + MocapClipLibrary.LAnkle], r = data[f * J + MocapClipLibrary.RAnkle];
                            sb.Append((f / SampleFps).ToString("0.0000", C)).Append(',')
                              .Append(h.x.ToString("0.0000", C)).Append(',').Append(h.y.ToString("0.0000", C)).Append(',').Append(h.z.ToString("0.0000", C)).Append(',')
                              .Append(l.x.ToString("0.0000", C)).Append(',').Append(l.y.ToString("0.0000", C)).Append(',').Append(l.z.ToString("0.0000", C)).Append(',')
                              .Append(r.x.ToString("0.0000", C)).Append(',').Append(r.y.ToString("0.0000", C)).Append(',').Append(r.z.ToString("0.0000", C)).Append('\n');
                        }
                        File.WriteAllText(Path.Combine(outDir, Sanitize(clip.name) + ".csv"), sb.ToString());
                        report.AppendLine($"{clip.name}: {frames} frames");
                    }
                UnityEngine.Object.DestroyImmediate(go);
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
            return report.ToString();
        }

        public const string OutFolder = "Assets/ExperimentIntegration/Resources/GuideMotion";
        const string SourceFile = "Assets/ExperimentIntegration/Resources/MotionSource.txt";
        const float SampleFps = 60f;
        static readonly CultureInfo C = CultureInfo.InvariantCulture;

        [MenuItem("Experiment Integration/Bake Guide Motion (iClone clips in Assets/GuideCharacter)")]
        static void Menu() => Debug.Log(Bake("Assets/GuideCharacter"));

        [Serializable] class OutClip
        {
            public string id, maneuver, file, source, trial, notes, skeleton = "", animClip;
            public int frames, subject;
            public float fps, t0, startLevel, measuredTurnDeg, measuredRiseM, t0InSourceS, recordedTargetStartsRelT0;
            public bool t0IsPseudo;
            public float canonYawDeg, canonX, canonZ;
            public string sourceTake, t0Method;
            public bool mirrored;
        }
        [Serializable] class OutManifest
        {
            public string units = "metres", axes, format, attribution, conversion;
            public string[] joints;
            public OutClip[] clips;
        }

        /// <summary>Bakes every animation clip found in the model files under <paramref name="folder"/>. Returns a report.</summary>
        public static string Bake(string folder) => Bake(folder, OutFolder, null, true);

        /// <summary>
        /// Bakes the iClone takes under <paramref name="folder"/> into Resources/&lt;outFolder&gt;.
        /// <paramref name="selectName"/> names the selection file inside the folder (default GuideClips.txt), so a second
        /// library - the demonstration set - can be built from the same takes without touching the scientific selection.
        /// </summary>
        public static string Bake(string folder, string outFolder, string selectName, bool activate)
        {
            outFolder = string.IsNullOrEmpty(outFolder) ? OutFolder : outFolder;
            selectName = string.IsNullOrEmpty(selectName) ? "GuideClips.txt" : selectName;
            var report = new StringBuilder();
            var models = AssetDatabase.FindAssets("t:Model", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath).Distinct().ToList();
            if (models.Count == 0) return "BAKE FAILED: no FBX in " + folder;

            // Humanoid import for every file; clips not looping; the body motion stays in the clip (not baked into the root).
            foreach (var path in models) PrepareImport(path, report);

            // Character = the model file with a skinned mesh (CC exports the character; motions may come in *_Motion.fbx).
            // Several iClone exports all carry the mesh: prefer a file whose name says "character", else the first one.
            var withMesh = models.Where(p => AssetDatabase.LoadAllAssetsAtPath(p).OfType<Mesh>().Any()).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
            string charPath = withMesh.FirstOrDefault(p => Path.GetFileName(p).IndexOf("character", StringComparison.OrdinalIgnoreCase) >= 0) ?? withMesh.FirstOrDefault();
            if (charPath == null) return "BAKE FAILED: no character mesh in " + folder;
            var character = AssetDatabase.LoadAssetAtPath<GameObject>(charPath);
            var avatar = AssetDatabase.LoadAllAssetsAtPath(charPath).OfType<Avatar>().FirstOrDefault(a => a && a.isHuman);
            if (!avatar) return report + "BAKE FAILED: no humanoid Avatar in " + charPath + " (check the Rig tab of its import settings)";
            // GuideClips.txt may name the display character ("character: <prefab or model path>"), e.g. the CC/iC Unity Tools
            // build. The joint data is then sampled on that character, so all three representations share one skeleton.
            string selFile = folder.TrimEnd('/') + "/" + selectName;
            if (File.Exists(selFile))
                foreach (var line in File.ReadAllLines(selFile))
                {
                    string l = line.Trim();
                    if (!l.StartsWith("character:", StringComparison.OrdinalIgnoreCase)) continue;
                    string path = l.Substring(10).Trim();
                    var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    var anim = go ? go.GetComponentInChildren<Animator>() : null;
                    var av = anim && anim.avatar && anim.avatar.isHuman ? anim.avatar : AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().FirstOrDefault(a => a && a.isHuman);
                    if (go && av) { character = go; avatar = av; charPath = path; }
                    else report.AppendLine($"WARNING: character override {path} has no humanoid Avatar - using {charPath}");
                }
            report.AppendLine($"character {charPath} avatar {avatar.name}");
            // GuideOnsets.txt: validated trajectory-change onsets per take ("<take> <T0 s in the take> <method>", '#' comments),
            // from the frame-by-frame onset analysis. A listed take's turn clips (and their mirror images) use this T0.
            var onsets = new Dictionary<string, (float t0, string method)>(StringComparer.OrdinalIgnoreCase);
            string onsetFile = folder.TrimEnd('/') + "/GuideOnsets.txt";
            if (File.Exists(onsetFile))
                foreach (var line in File.ReadAllLines(onsetFile))
                {
                    string l = line; int h = l.IndexOf('#'); if (h >= 0) l = l.Substring(0, h);
                    var parts = l.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2 && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float tt))
                        onsets[parts[0]] = (tt, parts.Length >= 3 ? string.Join(" ", parts.Skip(2)) : "onset file");
                }

            // Each take (one iClone export = one take) is split once into steady-walking clips: the take itself trimmed to
            // the steady part, its mirror image (left turn -> right turn), and the straight approach before the maneuver.
            string splitError = SplitTakes(models, character, avatar, report);
            if (splitError != null) return report + splitError;

            // Optional clip selection: <folder>/GuideClips.txt names the clips that go into the experiment (one per line,
            // '#' starts a comment). Takes keep all their split clips in the import settings; unlisted ones are left out.
            HashSet<string> selection = null;
            string selPath = folder.TrimEnd('/') + "/" + selectName;
            if (File.Exists(selPath))
            {
                selection = new HashSet<string>(File.ReadAllLines(selPath)
                    .Select(l => { int h = l.IndexOf('#'); return (h >= 0 ? l.Substring(0, h) : l).Trim(); })
                    .Where(l => l.Length > 0 && !l.StartsWith("character:", StringComparison.OrdinalIgnoreCase)), StringComparer.OrdinalIgnoreCase);
                report.AppendLine($"clip selection {selPath}: {selection.Count} clip(s) listed");
            }
            var animClips = new List<(AnimationClip clip, string path)>();
            foreach (var path in models)
                foreach (var c in AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>())
                {
                    if (c.name.StartsWith("__preview__") || c.name.EndsWith(FullSuffix)) continue;
                    string n = c.name.ToLowerInvariant();
                    if (n.Contains("t-pose") || n.Contains("tpose") || n.Contains("t_pose") || c.length < 2f) { report.AppendLine("skipped " + c.name + $" ({c.length:0.0} s)"); continue; }
                    if (selection != null && !selection.Contains(c.name)) { report.AppendLine("not selected " + c.name); continue; }
                    animClips.Add((c, path));
                }
            if (selection != null)
                foreach (var want in selection)
                    if (!animClips.Any(a => string.Equals(a.clip.name, want, StringComparison.OrdinalIgnoreCase)))
                        report.AppendLine($"WARNING: {selPath} lists {want}, but no such clip was found");
            if (animClips.Count == 0) return report + "BAKE FAILED: no walking clips found";

            Directory.CreateDirectory(outFolder);
            var scene = EditorSceneManager.NewPreviewScene();
            var outClips = new List<OutClip>();
            var keep = new List<AnimationClip>();
            try
            {
                var go = Spawn(character, avatar, scene, out var animator);
                var bones = BoneSet.From(animator);
                if (bones == null) return report + "BAKE FAILED: the character is missing humanoid bones";

                var used = new HashSet<string>();
                foreach (var (clip, path) in animClips)
                {
                    var data = SampleClip(go, animator, bones, clip, out int frames);
                    // Provenance: the take (one iClone export = one independent recording) and whether this clip is its mirror image.
                    string takeName = clip.name.Contains("__") ? clip.name.Substring(0, clip.name.IndexOf("__", StringComparison.Ordinal)) : Path.GetFileNameWithoutExtension(path);
                    var importer = (ModelImporter)AssetImporter.GetAtPath(path);
                    var ica = importer.clipAnimations.FirstOrDefault(c => c.name == clip.name);
                    bool mirrored = ica != null && ica.mirror;
                    float clipStartInTake = ica != null ? ica.firstFrame / Mathf.Max(1f, clip.frameRate) : 0f;
                    float t0Override = -1f; string t0Method = "heading-rate onset (GuideMotionBaker.Analyse)";
                    if (onsets.TryGetValue(takeName, out var on) && !clip.name.EndsWith("__Straight") && !clip.name.EndsWith("__StraightMirror"))
                    { t0Override = on.t0 - clipStartInTake; t0Method = on.method; }
                    var oc = Analyse(clip.name, clip.length, data, frames, report, t0Override);
                    if (oc != null) { oc.sourceTake = takeName; oc.mirrored = mirrored; oc.t0Method = oc.t0IsPseudo ? "pseudo (straight walk)" : t0Method; }
                    if (oc == null) continue;
                    string id = Sanitize(clip.name);
                    while (!used.Add(id)) id += "_b";
                    oc.id = id; oc.file = id; oc.animClip = clip.name; oc.frames = frames; oc.fps = SampleFps;
                    oc.source = "iClone / Character Creator character animation: " + Path.GetFileName(path) + " :: " + clip.name;
                    oc.trial = clip.name;

                    // Joint data in the canonical frame: approach heading along +Z, hips over the origin at T0.
                    var q = Quaternion.Euler(0f, oc.canonYawDeg, 0f);
                    var p = new Vector3(oc.canonX, 0f, oc.canonZ);
                    var bytes = new byte[data.Length * 12];
                    for (int k = 0; k < data.Length; k++)
                    {
                        var d = q * (data[k] - p);
                        Buffer.BlockCopy(BitConverter.GetBytes(d.x), 0, bytes, k * 12, 4);
                        Buffer.BlockCopy(BitConverter.GetBytes(d.y), 0, bytes, k * 12 + 4, 4);
                        Buffer.BlockCopy(BitConverter.GetBytes(d.z), 0, bytes, k * 12 + 8, 4);
                    }
                    File.WriteAllBytes(Path.Combine(outFolder, id + ".bytes"), bytes);
                    outClips.Add(oc); keep.Add(clip);
                    report.AppendLine($"{id,-34} {oc.maneuver,-12} {clip.length,5:0.00}s  T0 {oc.t0,5:0.00}{(oc.t0IsPseudo ? "*" : " ")}  turn {oc.measuredTurnDeg,6:+0.0;-0.0}°  rise {oc.measuredRiseM,5:+0.00;-0.00} m  {oc.notes}");
                }
                UnityEngine.Object.DestroyImmediate(go);
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }

            var manifest = new OutManifest
            {
                axes = "Unity (left-handed, Y up); +Z = walking direction before T0; hips at T0 over the origin; y = 0 = the ground the clip was made on",
                format = "float32 little-endian, frames x joints x 3",
                attribution = "Character animation made in iClone / Character Creator (Reallusion).",
                conversion = "Joint centres = the character's own humanoid skeleton joints, sampled at 60 Hz from the same AnimationClip the realistic character plays (PlayableGraph, root motion off). HeadTop = head joint + 0.10 m along the head's up axis.",
                joints = MocapClipLibrary.JointNames,
                clips = outClips.ToArray()
            };
            File.WriteAllText(Path.Combine(outFolder, "manifest.json"), JsonUtility.ToJson(manifest, true));

            string setPath = outFolder + "/clips.asset";
            var set = AssetDatabase.LoadAssetAtPath<GuideClipSet>(setPath);
            if (!set) { set = ScriptableObject.CreateInstance<GuideClipSet>(); AssetDatabase.CreateAsset(set, setPath); }
            set.character = MakeCharacterPrefab(character, report) ?? character; set.avatar = avatar; set.clips = keep.ToArray();
            EditorUtility.SetDirty(set);
            string resName = outFolder.Substring(outFolder.IndexOf("/Resources/", StringComparison.Ordinal) + 11);
            if (activate) File.WriteAllText(SourceFile, resName);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            MocapClipLibrary.ClearCache();
            report.AppendLine($"BAKE OK: {outClips.Count} clips -> {outFolder}" + (activate ? $"; MotionSource = {resName}" : " (MotionSource unchanged)"));
            Directory.CreateDirectory("IntegrationEvidence");
            File.WriteAllText("IntegrationEvidence/guide-motion-bake.txt", DateTime.Now.ToString("o") + "\n" + report);
            return report.ToString();
        }

        [Serializable] class SourceInfo { public string id, sourceTake, source, license; public bool mirrored; }

        /// <summary>
        /// Bakes humanoid .anim clips under <paramref name="folder"/> (recorded motion capture retargeted onto the display
        /// character by SourceMotionRetarget) into Resources/&lt;outFolder&gt; - the same joint data, manifest and clip set as
        /// <see cref="Bake"/>, without take splitting or mirroring (each clip is one recorded event, or its mirror image made by the exporter).
        /// &lt;folder&gt;/GuideClips.txt must name the character ("character: &lt;prefab&gt;"); GuideOnsets.txt gives each clip's
        /// validated T0 (seconds in the clip); SourceIndex.txt (id | take | source | licence | mirrored) gives the provenance.
        /// </summary>
        public static string BakeAnimFolder(string folder, string outFolder, bool activate)
        {
            var report = new StringBuilder();
            folder = folder.TrimEnd('/');
            GameObject character = null; Avatar avatar = null; string charPath = null;
            HashSet<string> selection = null;
            string selFile = folder + "/GuideClips.txt";
            if (File.Exists(selFile))
                foreach (var raw in File.ReadAllLines(selFile))
                {
                    string l = raw; int h = l.IndexOf('#'); if (h >= 0) l = l.Substring(0, h); l = l.Trim();
                    if (l.Length == 0) continue;
                    if (l.StartsWith("character:", StringComparison.OrdinalIgnoreCase))
                    {
                        string path = l.Substring(10).Trim();
                        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                        var anim = go ? go.GetComponentInChildren<Animator>() : null;
                        var av = anim && anim.avatar && anim.avatar.isHuman ? anim.avatar : AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().FirstOrDefault(a => a && a.isHuman);
                        if (go && av) { character = go; avatar = av; charPath = path; }
                        continue;
                    }
                    (selection ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Add(l);
                }
            if (!character) return "BAKE FAILED: " + selFile + " must name a humanoid display character (character: <prefab>)";
            report.AppendLine($"character {charPath} avatar {avatar.name}");
            var onsets = new Dictionary<string, (float t0, string method)>(StringComparer.OrdinalIgnoreCase);
            string onsetFile = folder + "/GuideOnsets.txt";
            if (File.Exists(onsetFile))
                foreach (var line in File.ReadAllLines(onsetFile))
                {
                    string l = line; int h = l.IndexOf('#'); if (h >= 0) l = l.Substring(0, h);
                    var parts = l.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2 && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float tt))
                        onsets[parts[0]] = (tt, parts.Length >= 3 ? string.Join(" ", parts.Skip(2)) : "onset file");
                }
            var info = new Dictionary<string, SourceInfo>(StringComparer.OrdinalIgnoreCase);
            string infoFile = folder + "/SourceIndex.txt";
            if (File.Exists(infoFile))
                foreach (var line in File.ReadAllLines(infoFile))
                {
                    var p = line.Split('|');
                    if (p.Length >= 4 && !line.StartsWith("#")) info[p[0].Trim()] = new SourceInfo { id = p[0].Trim(), sourceTake = p[1].Trim(), source = p[2].Trim(), license = p[3].Trim(), mirrored = p.Length >= 5 && p[4].Trim() == "1" };
                }
            var clips = AssetDatabase.FindAssets("t:AnimationClip", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath).Distinct()
                .Where(p => p.EndsWith(".anim", StringComparison.OrdinalIgnoreCase)).OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .Select(p => AssetDatabase.LoadAssetAtPath<AnimationClip>(p)).Where(c => c).ToList();
            if (selection != null)
            {
                foreach (var c in clips.Where(c => !selection.Contains(c.name))) report.AppendLine("not selected " + c.name);
                clips = clips.Where(c => selection.Contains(c.name)).ToList();
            }
            if (clips.Count == 0) return report + "BAKE FAILED: no .anim clips in " + folder;

            Directory.CreateDirectory(outFolder);
            foreach (var old in Directory.GetFiles(outFolder, "*.bytes")) { File.Delete(old); if (File.Exists(old + ".meta")) File.Delete(old + ".meta"); }
            var scene = EditorSceneManager.NewPreviewScene();
            var outClips = new List<OutClip>(); var keep = new List<AnimationClip>(); var licences = new SortedSet<string>();
            try
            {
                var go = Spawn(character, avatar, scene, out var animator);
                var bones = BoneSet.From(animator);
                if (bones == null) return report + "BAKE FAILED: the character is missing humanoid bones";
                // The character's own ankle height standing in its bind pose (foot flat on the ground).
                float restAnkle = (animator.GetBoneTransform(HumanBodyBones.LeftFoot).position.y + animator.GetBoneTransform(HumanBodyBones.RightFoot).position.y) / 2f;
                report.AppendLine($"rest ankle height {restAnkle * 100f:0.0} cm (bind pose)");
                var used = new HashSet<string>();
                foreach (var clip in clips)
                {
                    var data = SampleClip(go, animator, bones, clip, out int frames);
                    // Ground contact: the recordings' floor calibration differs by take (LAFAN1 toe joints reach -1.4..+2.2 cm),
                    // so each clip is lifted or lowered as a whole (RootT.y; nothing else changes) until the median lowest
                    // ankle height of its stance phases equals the character's own standing ankle height.
                    float stanceAnkle = StanceAnkleHeight(data, frames);
                    float lift = float.IsNaN(stanceAnkle) ? 0f : restAnkle - stanceAnkle;
                    if (Mathf.Abs(lift) > .002f)
                    {
                        var bind = EditorCurveBinding.FloatCurve("", typeof(Animator), "RootT.y");
                        var curve = AnimationUtility.GetEditorCurve(clip, bind);
                        if (curve != null)
                        {
                            var keys = curve.keys;
                            for (int k = 0; k < keys.Length; k++) keys[k].value += lift / Mathf.Max(.01f, animator.humanScale);
                            curve.keys = keys; AnimationUtility.SetEditorCurve(clip, bind, curve); EditorUtility.SetDirty(clip);
                            data = SampleClip(go, animator, bones, clip, out frames);
                            float after = StanceAnkleHeight(data, frames);
                            report.AppendLine($"ground {clip.name}: stance ankle {stanceAnkle * 100f:0.0} cm -> lifted {lift * 100f:+0.0;-0.0} cm -> {after * 100f:0.0} cm");
                        }
                    }
                    bool straight = clip.name.EndsWith("__Straight", StringComparison.OrdinalIgnoreCase);
                    float t0Override = -1f; string t0Method = "heading-rate onset (GuideMotionBaker.Analyse)";
                    if (!straight && onsets.TryGetValue(clip.name, out var on)) { t0Override = on.t0; t0Method = on.method; }
                    else if (!straight) report.AppendLine($"WARNING {clip.name}: no validated T0 in {onsetFile} - heading-rate rule used");
                    var oc = Analyse(clip.name, clip.length, data, frames, report, t0Override);
                    if (oc == null) continue;
                    info.TryGetValue(clip.name, out var si);
                    oc.sourceTake = si != null ? si.sourceTake : clip.name; oc.mirrored = si != null && si.mirrored;
                    oc.t0Method = oc.t0IsPseudo ? "pseudo (straight walk)" : t0Method;
                    string id = Sanitize(clip.name);
                    while (!used.Add(id)) id += "_b";
                    oc.id = id; oc.file = id; oc.animClip = clip.name; oc.frames = frames; oc.fps = SampleFps; oc.trial = clip.name;
                    oc.source = si != null ? si.source : "retargeted motion capture: " + clip.name;
                    if (si != null && si.license.Length > 0) licences.Add(si.license);
                    var q = Quaternion.Euler(0f, oc.canonYawDeg, 0f);
                    var pc = new Vector3(oc.canonX, 0f, oc.canonZ);
                    var bytes = new byte[data.Length * 12];
                    for (int k = 0; k < data.Length; k++)
                    {
                        var d = q * (data[k] - pc);
                        Buffer.BlockCopy(BitConverter.GetBytes(d.x), 0, bytes, k * 12, 4);
                        Buffer.BlockCopy(BitConverter.GetBytes(d.y), 0, bytes, k * 12 + 4, 4);
                        Buffer.BlockCopy(BitConverter.GetBytes(d.z), 0, bytes, k * 12 + 8, 4);
                    }
                    File.WriteAllBytes(Path.Combine(outFolder, id + ".bytes"), bytes);
                    outClips.Add(oc); keep.Add(clip);
                    report.AppendLine($"{id,-40} {oc.maneuver,-12} {clip.length,5:0.00}s  T0 {oc.t0,5:0.00}{(oc.t0IsPseudo ? "*" : " ")}  turn {oc.measuredTurnDeg,6:+0.0;-0.0}°  {oc.notes}");
                }
                UnityEngine.Object.DestroyImmediate(go);
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }

            var manifest = new OutManifest
            {
                axes = "Unity (left-handed, Y up); +Z = walking direction before T0; hips at T0 over the origin; y = 0 = the ground the clip was made on",
                format = "float32 little-endian, frames x joints x 3",
                attribution = "Recorded motion capture retargeted onto the display character with Unity humanoid retargeting. " + string.Join(" ", licences),
                conversion = (outClips.Any(c => c.mirrored)
                    ? "Each clip = one continuous excerpt of one recording (no splicing). Clips with mirrored = true are the left-right mirror image of that recording (reflected before retargeting, left and right joints swapped), not independent recordings; all others are as recorded. Each was converted"
                    : "Each clip = one continuous excerpt of one recording (no splicing, no mirroring), converted")
                    + " to a humanoid clip with HumanPoseHandler and played on the display character. Joint centres = the character's own humanoid skeleton joints, sampled at 60 Hz from the same AnimationClip the realistic character plays (PlayableGraph, root motion off).",
                joints = MocapClipLibrary.JointNames,
                clips = outClips.ToArray()
            };
            File.WriteAllText(Path.Combine(outFolder, "manifest.json"), JsonUtility.ToJson(manifest, true));
            string setPath = outFolder + "/clips.asset";
            var set = AssetDatabase.LoadAssetAtPath<GuideClipSet>(setPath);
            if (!set) { set = ScriptableObject.CreateInstance<GuideClipSet>(); AssetDatabase.CreateAsset(set, setPath); }
            set.character = MakeCharacterPrefab(character, report) ?? character; set.avatar = avatar; set.clips = keep.ToArray();
            EditorUtility.SetDirty(set);
            string resName = outFolder.Substring(outFolder.IndexOf("/Resources/", StringComparison.Ordinal) + 11);
            if (activate) File.WriteAllText(SourceFile, resName);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            MocapClipLibrary.ClearCache();
            report.AppendLine($"BAKE OK: {outClips.Count} clips -> {outFolder}" + (activate ? $"; MotionSource = {resName}" : " (MotionSource unchanged)"));
            Directory.CreateDirectory("IntegrationEvidence");
            File.WriteAllText("IntegrationEvidence/source-motion-bake.txt", DateTime.Now.ToString("o") + "\n" + report);
            return report.ToString();
        }

        /// <summary>Median over stance phases (ankle slower than 0.25 m/s and within 3 cm of its low level, at least 0.15 s) of the lowest ankle height.</summary>
        static float StanceAnkleHeight(Vector3[] data, int frames)
        {
            int J = MocapClipLibrary.JointNames.Length; var mins = new List<float>();
            foreach (int a in new[] { MocapClipLibrary.LAnkle, MocapClipLibrary.RAnkle })
            {
                var y = new float[frames]; var v = new float[frames];
                for (int f = 0; f < frames; f++)
                {
                    y[f] = data[f * J + a].y;
                    if (f > 0) { Vector3 d = data[f * J + a] - data[(f - 1) * J + a]; d.y = 0f; v[f] = d.magnitude * SampleFps; }
                }
                var sorted = y.OrderBy(x => x).ToArray(); float low = sorted[Mathf.FloorToInt(.2f * (frames - 1))];
                int w = Mathf.Max(1, Mathf.RoundToInt(SampleFps / 12f));
                bool St(int f) { float s = 0; int c = 0; for (int k = f - w / 2; k <= f + w / 2; k++) if (k >= 0 && k < frames) { s += v[k]; c++; } return s / c < .25f && y[f] < low + .03f; }
                int i = 0, minLen = Mathf.RoundToInt(.15f * SampleFps);
                while (i < frames)
                {
                    if (!St(i)) { i++; continue; }
                    int j = i; float m = float.MaxValue;
                    while (j < frames && St(j)) { m = Mathf.Min(m, y[j]); j++; }
                    if (j - i >= minLen) mins.Add(m);
                    i = j;
                }
            }
            if (mins.Count == 0) return float.NaN;
            mins.Sort(); return mins.Count % 2 == 1 ? mins[mins.Count / 2] : (mins[mins.Count / 2 - 1] + mins[mins.Count / 2]) / 2f;
        }

        const string FullSuffix = "__full";
        const string SplitMark = "guide-split-v1";

        [MenuItem("Experiment Integration/Re-split Guide Takes and Bake")]
        static void MenuResplit()
        {
            foreach (var p in AssetDatabase.FindAssets("t:Model", new[] { "Assets/GuideCharacter" }).Select(AssetDatabase.GUIDToAssetPath))
            {
                var imp = (ModelImporter)AssetImporter.GetAtPath(p);
                if (imp.userData == SplitMark) { imp.userData = ""; imp.clipAnimations = new ModelImporterClipAnimation[0]; imp.SaveAndReimport(); }
            }
            Debug.Log(Bake("Assets/GuideCharacter"));
        }

        /// <summary>Humanoid rig; a take that was not split yet gets one full-length clip named &lt;file&gt;__full.</summary>
        static void PrepareImport(string path, StringBuilder report)
        {
            var imp = (ModelImporter)AssetImporter.GetAtPath(path);
            bool changed = false;
            if (imp.animationType != ModelImporterAnimationType.Human) { imp.animationType = ModelImporterAnimationType.Human; imp.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel; changed = true; }
            if (!imp.importAnimation) { imp.importAnimation = true; changed = true; }
            // Facial morphs are not used by the walking clips and cost import time and GPU time on the headset.
            if (imp.importBlendShapes) { imp.importBlendShapes = false; changed = true; }
            if (imp.importCameras || imp.importLights) { imp.importCameras = false; imp.importLights = false; changed = true; }
            var clips = imp.clipAnimations.Length > 0 ? imp.clipAnimations : imp.defaultClipAnimations;
            if (imp.userData != SplitMark || imp.clipAnimations.Length <= 1)
            {
                // iClone's Unity preset adds a "0_T-Pose" reference take next to the motion take: use the motion take.
                var defaults = imp.defaultClipAnimations;
                var motion = defaults.Where(c => !IsPoseTake(c.takeName) && !IsPoseTake(c.name)).ToArray();
                if (motion.Length > 0) defaults = motion;
                if (defaults.Length > 0)
                {
                    var full = defaults.OrderByDescending(c => c.lastFrame - c.firstFrame).First();
                    full.name = Sanitize(Path.GetFileNameWithoutExtension(path)) + FullSuffix;
                    clips = new[] { full };
                    if (imp.clipAnimations.Length != 1 || imp.clipAnimations[0].name != full.name) changed = true;
                }
            }
            foreach (var c in clips) changed |= SetupClip(c);
            if (clips.Length > 0) imp.clipAnimations = clips;
            if (changed) { imp.SaveAndReimport(); report.AppendLine("reimported as humanoid: " + path); }
        }

        /// <summary>
        /// No looping; root motion baked into the pose ("Bake Into Pose", based upon Original), so the body walks the recorded
        /// path while the character's own transform stays put - the experiment places the clip with that transform and
        /// plays it with root motion off. (Not baked, the walk would be extracted as root motion and dropped: walking in place.)
        /// </summary>
        static bool SetupClip(ModelImporterClipAnimation c)
        {
            bool differs = c.loopTime || !c.lockRootRotation || !c.lockRootHeightY || !c.lockRootPositionXZ || c.heightFromFeet
                           || !c.keepOriginalOrientation || !c.keepOriginalPositionY || !c.keepOriginalPositionXZ;
            c.loopTime = false; c.lockRootRotation = true; c.lockRootHeightY = true; c.lockRootPositionXZ = true; c.heightFromFeet = false;
            c.keepOriginalOrientation = true; c.keepOriginalPositionY = true; c.keepOriginalPositionXZ = true;
            return differs;
        }

        static bool IsPoseTake(string n)
        {
            n = (n ?? "").ToLowerInvariant().Replace("-", "").Replace("_", "").Replace(" ", "");
            return n.Contains("tpose") || n.Contains("apose") || n.Contains("bindpose") || n.Contains("referencepose");
        }

        struct Segment { public string name; public float from, to; public bool mirror; }

        static string SplitTakes(List<string> models, GameObject character, Avatar avatar, StringBuilder report)
        {
            // Not split yet, or split earlier without result (only the full take): (re)split.
            var todo = models.Where(p => { var i = (ModelImporter)AssetImporter.GetAtPath(p); return i.userData != SplitMark || i.clipAnimations.Length <= 1; }).ToList();
            if (todo.Count == 0) return null;
            var plans = new List<(string path, ModelImporterClipAnimation[] clips)>();
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var go = Spawn(character, avatar, scene, out var animator);
                var bones = BoneSet.From(animator);
                if (bones == null) return "BAKE FAILED: the character is missing humanoid bones";
                foreach (var path in todo)
                {
                    var imp = (ModelImporter)AssetImporter.GetAtPath(path);
                    var full = imp.clipAnimations.FirstOrDefault(c => c.name.EndsWith(FullSuffix));
                    var clip = full == null ? null : AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().FirstOrDefault(c => c.name == full.name);
                    if (!clip) { report.AppendLine("no take to split in " + path); continue; }
                    var data = SampleClip(go, animator, bones, clip, out int frames);
                    string take = full.name.Substring(0, full.name.Length - FullSuffix.Length);
                    {
                        int Jn = MocapClipLibrary.JointNames.Length;
                        Vector3 P(int f, int j) => data[Mathf.Clamp(f, 0, frames - 1) * Jn + j];
                        float footTravel = 0f;
                        for (int f = 1; f < frames; f++) footTravel += Vector3.Distance(P(f, MocapClipLibrary.LAnkle), P(f - 1, MocapClipLibrary.LAnkle));
                        report.AppendLine($"  sample {clip.name}: {clip.length:0.00} s human={clip.humanMotion} rootCurves={clip.hasRootCurves} animatorHuman={animator.isHuman} init={animator.isInitialized} " +
                                          $"hips {P(0, 0)} -> {P(frames / 2, 0)} -> {P(frames - 1, 0)}; left ankle path {footTravel:0.00} m");
                    }
                    var segments = PlanSplit(take, clip.length, data, frames, report);
                    if (segments.Count == 0) continue;   // nothing usable: leave the take unsplit (it is not baked)
                    float fps = clip.length > 0f ? (full.lastFrame - full.firstFrame) / clip.length : SampleFps;
                    var list = new List<ModelImporterClipAnimation> { full };
                    foreach (var s in segments)
                    {
                        var c = imp.defaultClipAnimations.FirstOrDefault(d => d.takeName == full.takeName) ?? imp.defaultClipAnimations[0];
                        c.name = s.name; c.mirror = s.mirror;
                        c.firstFrame = full.firstFrame + s.from * fps;
                        c.lastFrame = full.firstFrame + s.to * fps;
                        SetupClip(c);
                        list.Add(c);
                        report.AppendLine($"  split {s.name,-36} {s.from,6:0.00}-{s.to,6:0.00} s of the take{(s.mirror ? "  (mirrored)" : "")}");
                    }
                    plans.Add((path, list.ToArray()));
                }
                UnityEngine.Object.DestroyImmediate(go);
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
            foreach (var (path, clips) in plans)
            {
                var imp = (ModelImporter)AssetImporter.GetAtPath(path);
                imp.clipAnimations = clips; imp.userData = SplitMark;
                imp.SaveAndReimport();
            }
            return null;
        }

        /// <summary>Steady-walking window of a take (gait start and stop cut off), its maneuver, and the straight approach.</summary>
        static List<Segment> PlanSplit(string take, float length, Vector3[] data, int frames, StringBuilder report)
        {
            var result = new List<Segment>();
            int J = MocapClipLibrary.JointNames.Length;
            Vector3 H(int f) => data[Mathf.Clamp(f, 0, frames - 1) * J + MocapClipLibrary.Hips];
            float dt = 1f / SampleFps;
            int half = Mathf.RoundToInt(.55f * SampleFps);   // speed averaged over about one stride
            var speed = new float[frames];
            for (int f = 0; f < frames; f++)
            {
                int a = Mathf.Max(0, f - half), b = Mathf.Min(frames - 1, f + half);
                Vector3 v = H(b) - H(a); v.y = 0f;
                speed[f] = b > a ? v.magnitude / ((b - a) * dt) : 0f;
            }
            var sorted = speed.OrderBy(x => x).ToArray();
            float p90 = sorted[Mathf.FloorToInt(.9f * (frames - 1))];
            if (p90 < .4f) { report.AppendLine($"take {take}: the hips hardly move (peak {p90:0.00} m/s) - not split"); return result; }
            var moving = speed.Where(s => s > .5f * p90).OrderBy(x => x).ToArray();
            float steady = moving[moving.Length / 2];
            int ws = Array.FindIndex(speed, s => s >= .92f * steady) + Mathf.RoundToInt(.25f * SampleFps);
            int we = Array.FindLastIndex(speed, s => s >= .92f * steady) - Mathf.RoundToInt(.25f * SampleFps);
            float from = ws * dt, to = we * dt;
            if (to - from < 4f) { report.AppendLine($"take {take}: only {to - from:0.0} s of steady walking - not split"); return result; }
            report.AppendLine($"take {take}: {length:0.0} s, steady walking {from:0.00}-{to:0.00} s at {steady:0.00} m/s");

            var slice = new Vector3[(we - ws + 1) * J];
            Array.Copy(data, ws * J, slice, 0, slice.Length);
            var probe = Analyse(take + "__full", to - from, slice, we - ws + 1, report);
            if (probe == null) return result;
            if (!Enum.TryParse(probe.maneuver, out ManeuverType m)) return result;
            string Mirror(ManeuverType x)
            {
                string s = x.ToString();
                if (s.StartsWith("TurnLeft")) return "TurnRight" + s.Substring(8);
                if (s.StartsWith("TurnRight")) return "TurnLeft" + s.Substring(9);
                return s + "Mirror";
            }
            // Turn clips keep 4 s of walking before T0 (trials need >= 2.6 s); a longer approach is cut from the front, which
            // also drops the first ~6 m of Motion Director's path following (it settles onto the path with a sideways drift).
            // The straight clip is the 4.4 s before T0 - 0.4 s (straight clips need 3.2 s + 1.2 s).
            float t0Abs = from + probe.t0;
            float clipFrom = m == ManeuverType.Straight ? from : Mathf.Max(from, t0Abs - 4f);
            result.Add(new Segment { name = take + "__" + m, from = clipFrom, to = to });
            result.Add(new Segment { name = take + "__" + Mirror(m), from = clipFrom, to = to, mirror = true });
            if (m != ManeuverType.Straight)
            {
                float straightEnd = t0Abs - .4f, straightFrom = straightEnd - 4.4f;
                if (straightFrom >= from)
                {
                    result.Add(new Segment { name = take + "__Straight", from = straightFrom, to = straightEnd });
                    result.Add(new Segment { name = take + "__StraightMirror", from = straightFrom, to = straightEnd, mirror = true });
                }
                else report.AppendLine($"take {take}: approach only {straightEnd - from:0.0} s - no straight clip taken from it");
            }
            return result;
        }

        static GameObject Spawn(GameObject character, Avatar avatar, Scene scene, out Animator animator)
        {
            var go = (GameObject)UnityEngine.Object.Instantiate(character);
            SceneManager.MoveGameObjectToScene(go, scene);
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            animator = go.GetComponentInChildren<Animator>() ?? go.AddComponent<Animator>();
            animator.avatar = avatar; animator.runtimeAnimatorController = null; animator.applyRootMotion = false; animator.enabled = true;
            // Nothing renders in a preview scene: with the importer's culling mode the bones would never be updated.
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.Rebind();
            return go;
        }

        /// <summary>The 23 joints at 60 Hz, evaluated exactly as the runtime plays the clip.</summary>
        static Vector3[] SampleClip(GameObject go, Animator animator, BoneSet bones, AnimationClip clip, out int frames)
        {
            var graph = PlayableGraph.Create("bake");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var output = AnimationPlayableOutput.Create(graph, "a", animator);
            var playable = AnimationClipPlayable.Create(graph, clip);
            playable.SetApplyFootIK(false);
            output.SetSourcePlayable(playable);
            graph.Play();
            frames = Mathf.Max(2, Mathf.FloorToInt(clip.length * SampleFps) + 1);
            var data = new Vector3[frames * MocapClipLibrary.JointNames.Length];
            for (int f = 0; f < frames; f++)
            {
                go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                MocapAvatarDriver.EvaluateClip(graph, playable, Mathf.Min(f / SampleFps, clip.length));
                bones.Read(data, f * MocapClipLibrary.JointNames.Length);
            }
            graph.Destroy();
            return data;
        }

        /// <summary>
        /// Prefab variant of the exported character for the experiment, with props that came with the Character Creator
        /// outfit (cigarette, lighter) switched off. The model file itself is left as exported.
        /// </summary>
        static GameObject MakeCharacterPrefab(GameObject model, StringBuilder report)
        {
            string prefabPath = Path.GetDirectoryName(AssetDatabase.GetAssetPath(model)).Replace('\\', '/') + "/GuideCharacter.prefab";
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(model);
            if (!inst) return null;
            int hidden = 0;
            foreach (var t in inst.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant();
                if (n.Contains("cigarette") || n.Contains("lighter")) { t.gameObject.SetActive(false); hidden++; }
            }
            var prefab = PrefabUtility.SaveAsPrefabAsset(inst, prefabPath);
            UnityEngine.Object.DestroyImmediate(inst);
            report.AppendLine($"character prefab {prefabPath} ({hidden} prop object(s) switched off)");
            return prefab;
        }

        static string Sanitize(string s)
        {
            var sb = new StringBuilder();
            foreach (char ch in s) sb.Append(char.IsLetterOrDigit(ch) ? ch : '_');
            return sb.ToString().Trim('_');
        }

        /// <summary>Heading / height analysis of the hips path: maneuver, T0, turn, rise and the canonical frame.</summary>
        static OutClip Analyse(string clipName, float clipLength, Vector3[] data, int frames, StringBuilder report, float t0Override = -1f)
        {
            int J = MocapClipLibrary.JointNames.Length;
            Vector3 H(int f) => data[Mathf.Clamp(f, 0, frames - 1) * J + MocapClipLibrary.Hips];
            float dt = 1f / SampleFps;

            int approach = Mathf.Min(frames - 1, Mathf.RoundToInt(3f * SampleFps));
            Vector3 dir0 = H(approach) - H(0); dir0.y = 0f;
            if (dir0.sqrMagnitude < .04f) { report.AppendLine($"skipped {clipName}: the hips hardly move in the first 3 s (not a walking clip?)"); return null; }
            // Stride period: autocorrelation (0.8-1.6 s) of the left ankle's horizontal speed over the whole clip - one
            // peak per stride, and unaffected by sideways drift (the hips' sway was, with Motion Director's settling wobble).
            int bestLag = Mathf.RoundToInt(1.1f * SampleFps); float best = float.MinValue;
            var footSpeed = new float[frames]; float fsMean = 0f;
            for (int f = 1; f < frames; f++)
            {
                Vector3 d = data[f * J + MocapClipLibrary.LAnkle] - data[(f - 1) * J + MocapClipLibrary.LAnkle]; d.y = 0f;
                footSpeed[f] = d.magnitude / dt; fsMean += footSpeed[f] / frames;
            }
            for (int lag = Mathf.RoundToInt(.8f * SampleFps); lag <= Mathf.RoundToInt(1.6f * SampleFps) && lag < frames / 2; lag++)
            {
                double s = 0; int n = 0;
                for (int f = 1; f + lag < frames; f++) { s += (footSpeed[f] - fsMean) * (footSpeed[f + lag] - fsMean); n++; }
                if (n > 0 && s / n > best) { best = (float)(s / n); bestLag = lag; }
            }
            int W = bestLag;   // one stride

            // Causal stride-window heading (direction of the last stride) and stride-averaged hips height.
            var heading = new float[frames]; var level = new float[frames];
            for (int f = 0; f < frames; f++)
            {
                Vector3 v = H(f) - H(f - W); v.y = 0f;
                heading[f] = f >= W && v.sqrMagnitude > 1e-6f ? Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg : float.NaN;
                float y = 0f; int c = 0;
                for (int k = f - W + 1; k <= f; k++) { y += H(k).y; c++; }
                level[f] = y / c;
            }
            float Mean(float[] a, int from, int to)
            {
                double s = 0, cs = 0; double sx = 0, sy = 0;
                for (int i = Mathf.Max(0, from); i <= Mathf.Min(frames - 1, to); i++)
                    if (!float.IsNaN(a[i])) { sx += Math.Sin(a[i] * Mathf.Deg2Rad); sy += Math.Cos(a[i] * Mathf.Deg2Rad); cs++; }
                return cs == 0 ? 0f : (float)(Math.Atan2(sx, sy) * Mathf.Rad2Deg);
            }
            float LevelMean(int from, int to) { float s = 0; int c = 0; for (int i = Mathf.Max(0, from); i <= Mathf.Min(frames - 1, to); i++) { s += level[i]; c++; } return c == 0 ? 0 : s / c; }
            // Most common heading (7.5 deg either side) over a range, refined by the circular mean of the samples near it.
            float Mode(float[] a, int from, int to)
            {
                int bestC = 0; float bestT = 0f;
                for (int th = -180; th < 180; th++)
                {
                    int c = 0;
                    for (int i = Mathf.Max(0, from); i <= Mathf.Min(frames - 1, to); i++)
                        if (!float.IsNaN(a[i]) && Mathf.Abs(Mathf.DeltaAngle(a[i], th)) < 7.5f) c++;
                    if (c > bestC) { bestC = c; bestT = th; }
                }
                if (bestC == 0) return Mean(a, from, to);
                double sx = 0, sy = 0;
                for (int i = Mathf.Max(0, from); i <= Mathf.Min(frames - 1, to); i++)
                    if (!float.IsNaN(a[i]) && Mathf.Abs(Mathf.DeltaAngle(a[i], bestT)) < 7.5f) { sx += Math.Sin(a[i] * Mathf.Deg2Rad); sy += Math.Cos(a[i] * Mathf.Deg2Rad); }
                return (float)(Math.Atan2(sx, sy) * Mathf.Rad2Deg);
            }

            int aFrom = W, aTo = Mathf.Min(frames - 1, W + Mathf.RoundToInt(1.0f * SampleFps));
            // Approach reference: the most common heading over the first half. The approach is the longest straight part,
            // and the first second can still hold Motion Director's settling wobble after the start.
            float approachHeading = Mode(heading, aFrom, Mathf.Max(aTo, frames / 2));
            float finalHeading = Mean(heading, frames - 1 - Mathf.RoundToInt(.6f * SampleFps), frames - 1);
            // Main turn: the last time the heading is still more than halfway from its final value; its onset is found by
            // going back while the heading keeps turning that way, and the pre-turn heading is taken just before the onset.
            // (A wobble earlier on the approach - Motion Director's path following - then sets neither T0 nor the reference.)
            float turn0 = Mathf.DeltaAngle(approachHeading, finalHeading);
            int mainOnset = -1;
            if (Mathf.Abs(turn0) >= 15f)
            {
                // Last frame still less than halfway from the approach heading to the final one (frames swung past the
                // final heading - an overshoot - count as more than halfway).
                int f50 = -1;
                for (int f = frames - 1; f >= aTo; f--)
                    if (!float.IsNaN(heading[f]) && Mathf.Sign(turn0) * Mathf.DeltaAngle(approachHeading, heading[f]) < .5f * Mathf.Abs(turn0)) { f50 = f + 1; break; }
                if (f50 > aTo)
                {
                    int k = Mathf.RoundToInt(.25f * SampleFps);
                    float Rate(int f)
                    {
                        int a = Mathf.Max(0, f - k), b = Mathf.Min(frames - 1, f + k);
                        return float.IsNaN(heading[a]) || float.IsNaN(heading[b]) || b <= a ? 0f : Mathf.DeltaAngle(heading[a], heading[b]) / ((b - a) * dt);
                    }
                    float sgn = Mathf.Sign(turn0), peak = 0f;
                    for (int f = Mathf.Max(aTo, f50 - 2 * k); f <= Mathf.Min(frames - 1, f50 + 2 * k); f++) peak = Mathf.Max(peak, Rate(f) * sgn);
                    float thr = Mathf.Max(6f, .12f * peak);   // deg/s
                    mainOnset = f50;
                    while (mainOnset > aTo && Rate(mainOnset) * sgn >= thr) mainOnset--;
                    approachHeading = Mean(heading, mainOnset - Mathf.RoundToInt(.7f * SampleFps), mainOnset);
                }
            }
            // A validated T0 from the onsets file: the approach heading is the last half second of walking before it (the
            // excerpt may hold only ~2 s of approach, so the default window could reach past T0).
            if (t0Override >= 0f)
            {
                int tf = Mathf.Clamp(Mathf.RoundToInt(t0Override * SampleFps), 0, frames - 1);
                approachHeading = Mean(heading, tf - Mathf.RoundToInt(.5f * SampleFps), tf);
            }
            float turn = Mathf.DeltaAngle(approachHeading, finalHeading);
            // Overshoot: how far past its final heading the turn swings before settling (Motion Director's path following).
            float overshoot = 0f;
            if (mainOnset > 0)
                for (int f = mainOnset; f < frames; f++)
                    if (!float.IsNaN(heading[f])) overshoot = Mathf.Max(overshoot, Mathf.Sign(turn) * Mathf.DeltaAngle(approachHeading, heading[f]) - Mathf.Abs(turn));
            float approachLevel = LevelMean(aFrom, aTo);
            float rise = LevelMean(frames - 1 - Mathf.RoundToInt(.5f * SampleFps), frames - 1) - approachLevel;

            // Maneuver: from the clip name when it says so, otherwise from the measurements.
            // (Split clips are named <take>__<Maneuver>; only the part after "__" is read, so a take name cannot mislead.)
            string labelText = clipName.Contains("__") ? clipName.Substring(clipName.LastIndexOf("__", StringComparison.Ordinal) + 2) : clipName;
            ManeuverType m = ManeuverType.Unknown;
            foreach (ManeuverType cand in Enum.GetValues(typeof(ManeuverType)))
                if (cand != ManeuverType.Unknown && labelText.IndexOf(cand.ToString(), StringComparison.OrdinalIgnoreCase) >= 0
                    && (m == ManeuverType.Unknown || cand.ToString().Length > m.ToString().Length)) m = cand;
            string notes = "";
            // A named turn must turn the named way (catches a mirrored clip or an axis flip in the export).
            bool namedLeft = m.ToString().StartsWith("TurnLeft"), namedRight = m.ToString().StartsWith("TurnRight");
            if ((namedLeft && turn > 15f) || (namedRight && turn < -15f) || ((namedLeft || namedRight) && Mathf.Abs(turn) < 15f))
            {
                report.AppendLine($"note {clipName}: named {m} but measured {turn:+0;-0}° -> labelled from the measurement");
                m = ManeuverType.Unknown;
            }
            else if (namedLeft || namedRight)
            {
                int named = int.Parse(m.ToString().Substring(namedLeft ? 8 : 9), CultureInfo.InvariantCulture);
                if (Mathf.Abs(Mathf.Abs(turn) - named) > 20f) notes = $"measured {Mathf.Abs(turn):0}° vs named {named}°";
            }
            if (m == ManeuverType.Unknown)
            {
                if (rise > .3f) m = ManeuverType.StairsUp;
                else if (rise < -.3f) m = ManeuverType.StairsDown;
                else if (Mathf.Abs(turn) < 15f) m = ManeuverType.Straight;
                else
                {
                    float a = Mathf.Abs(turn);
                    int nearest = a < 45f ? 30 : a < 75f ? 60 : 90;
                    if (a > 120f) { report.AppendLine($"skipped {clipName}: turn {turn:0}° is outside the 30/60/90 set"); return null; }
                    m = (ManeuverType)Enum.Parse(typeof(ManeuverType), (turn < 0 ? "TurnLeft" : "TurnRight") + nearest);
                }
                notes = (notes.Length > 0 ? notes + "; " : "") + "label from measurement";
            }

            // T0.
            int t0f; bool pseudo = false;
            bool stairs = m == ManeuverType.StairsUp || m == ManeuverType.StairsDown;
            if (m == ManeuverType.Straight)
            {
                pseudo = true;
                t0f = Mathf.Clamp(Mathf.RoundToInt(Mathf.Max(3.2f, .55f * clipLength) * SampleFps), 0, frames - 1 - Mathf.RoundToInt(1.2f * SampleFps));
                if (t0f < 0) t0f = frames / 2;
            }
            else
            {
                float threshold = stairs ? .03f : Mathf.Max(3f, .08f * Mathf.Abs(turn));
                int cross = !stairs && mainOnset > 0 ? mainOnset : -1;
                for (int f = aTo; f < frames && cross < 0; f++)
                {
                    float dev = stairs ? Mathf.Abs(level[f] - approachLevel) : Mathf.Abs(Mathf.DeltaAngle(approachHeading, float.IsNaN(heading[f]) ? approachHeading : heading[f]));
                    if (dev > threshold) { cross = f; break; }
                }
                if (cross < 0) { report.AppendLine($"skipped {clipName}: no {m} onset found"); return null; }
                // Back to the last frame still within a third of the threshold (the onset, not the threshold crossing).
                t0f = cross;
                while (t0f > aTo && !(mainOnset > 0 && !stairs))
                {
                    float dev = stairs ? Mathf.Abs(level[t0f] - approachLevel) : Mathf.Abs(Mathf.DeltaAngle(approachHeading, heading[t0f]));
                    if (dev <= threshold / 3f) break;
                    t0f--;
                }
                if (t0f * dt < 2.6f) notes = (notes.Length > 0 ? notes + "; " : "") + $"only {t0f * dt:0.0} s of walking before T0 (trials want >= 2.6 s)";
            }
            if (t0Override >= 0f && !pseudo)
            {
                int was = t0f;
                t0f = Mathf.Clamp(Mathf.RoundToInt(t0Override * SampleFps), 0, frames - 1);
                notes = (notes.Length > 0 ? notes + "; " : "") + $"T0 from GuideOnsets.txt ({(t0f - was) * 1000f / SampleFps:+0;-0} ms vs heading-rate rule)";
                if (t0f * dt < 2.6f) notes += $"; only {t0f * dt:0.0} s of walking before T0";
            }
            Vector3 h0 = H(t0f);
            // Straightness of the walk before T0: sideways deviation of the stride-averaged hips from the pre-T0 line.
            {
                var fwd = new Vector3(Mathf.Sin(approachHeading * Mathf.Deg2Rad), 0f, Mathf.Cos(approachHeading * Mathf.Deg2Rad));
                var sideDir = new Vector3(fwd.z, 0f, -fwd.x);
                Vector3 Avg(int f) { Vector3 a = Vector3.zero; int c = 0; for (int i = f - W / 2; i <= f + W / 2; i++) { a += H(i); c++; } return a / c; }
                Vector3 c0 = Avg(t0f); float worst = 0f;
                for (int f = Mathf.Max(W / 2, t0f - Mathf.RoundToInt(3f * SampleFps)); f <= t0f; f++) worst = Mathf.Max(worst, Mathf.Abs(Vector3.Dot(Avg(f) - c0, sideDir)));
                if (worst > .15f) notes = (notes.Length > 0 ? notes + "; " : "") + $"approach drifts {worst:0.00} m sideways in the 3 s before T0";
            }
            if (overshoot > 12f) notes = (notes.Length > 0 ? notes + "; " : "") + $"turn overshoots by {overshoot:0}° before settling";
            return new OutClip
            {
                maneuver = m.ToString(), t0 = t0f * dt, t0IsPseudo = pseudo, measuredTurnDeg = (float)Math.Round(turn, 1),
                measuredRiseM = (float)Math.Round(rise, 3), startLevel = 0f, t0InSourceS = t0f * dt, recordedTargetStartsRelT0 = -t0f * dt,
                canonYawDeg = -approachHeading, canonX = h0.x, canonZ = h0.z, notes = notes, subject = 0, skeleton = ""
            };
        }

        /// <summary>The character's humanoid bones in the experiment's 23-joint order.</summary>
        sealed class BoneSet
        {
            Transform[] t;
            Transform head, lFoot, rFoot;
            Vector3 headUpLocal, headFwdLocal, lFootFwdLocal, rFootFwdLocal;

            public static BoneSet From(Animator a)
            {
                Transform G(HumanBodyBones b) => a.GetBoneTransform(b);
                Transform Or(params HumanBodyBones[] bs) { foreach (var b in bs) { var x = G(b); if (x) return x; } return null; }
                var chest = Or(HumanBodyBones.Chest, HumanBodyBones.Spine);
                var upper = Or(HumanBodyBones.UpperChest, HumanBodyBones.Chest, HumanBodyBones.Spine);
                var s = new BoneSet();
                s.head = G(HumanBodyBones.Head); s.lFoot = G(HumanBodyBones.LeftFoot); s.rFoot = G(HumanBodyBones.RightFoot);
                s.t = new[]
                {
                    G(HumanBodyBones.Hips), G(HumanBodyBones.Spine), chest, upper, Or(HumanBodyBones.Neck, HumanBodyBones.Head), s.head, null,
                    G(HumanBodyBones.LeftUpperArm), G(HumanBodyBones.LeftLowerArm), G(HumanBodyBones.LeftHand),
                    G(HumanBodyBones.RightUpperArm), G(HumanBodyBones.RightLowerArm), G(HumanBodyBones.RightHand),
                    G(HumanBodyBones.LeftUpperLeg), G(HumanBodyBones.LeftLowerLeg), s.lFoot, G(HumanBodyBones.LeftToes),
                    G(HumanBodyBones.RightUpperLeg), G(HumanBodyBones.RightLowerLeg), s.rFoot, G(HumanBodyBones.RightToes),
                    Or(HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftHand),
                    Or(HumanBodyBones.RightIndexProximal, HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightHand),
                };
                for (int i = 0; i < s.t.Length; i++)
                    if (!s.t[i] && i != MocapClipLibrary.HeadTop && i != MocapClipLibrary.LToe && i != MocapClipLibrary.RToe) { Debug.LogError("[GuideBake] Missing bone for " + MocapClipLibrary.JointNames[i]); return null; }
                // Rest pose directions (the instance is still in its bind pose here).
                Vector3 fwd = a.transform.forward;
                s.headUpLocal = s.head.InverseTransformDirection(Vector3.up);
                s.headFwdLocal = s.head.InverseTransformDirection(fwd);
                s.lFootFwdLocal = s.lFoot.InverseTransformDirection(fwd);
                s.rFootFwdLocal = s.rFoot.InverseTransformDirection(fwd);
                return s;
            }

            public void Read(Vector3[] dst, int offset)
            {
                for (int i = 0; i < t.Length; i++) dst[offset + i] = t[i] ? t[i].position : Vector3.zero;
                dst[offset + MocapClipLibrary.HeadTop] = head.position + head.TransformDirection(headUpLocal) * .10f;
                MocapClipLibrary.HeadMarkers(head.position, head.TransformDirection(headFwdLocal), head.TransformDirection(headUpLocal), 1f,
                    out dst[offset + MocapClipLibrary.HeadFront], out dst[offset + MocapClipLibrary.LEar], out dst[offset + MocapClipLibrary.REar]);
                if (!t[MocapClipLibrary.LToe]) dst[offset + MocapClipLibrary.LToe] = lFoot.position + lFoot.TransformDirection(lFootFwdLocal) * .13f;
                if (!t[MocapClipLibrary.RToe]) dst[offset + MocapClipLibrary.RToe] = rFoot.position + rFoot.TransformDirection(rFootFwdLocal) * .13f;
            }
        }
    }
}

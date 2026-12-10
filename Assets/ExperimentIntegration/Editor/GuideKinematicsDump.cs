using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using WalkingEyeExperiment;

namespace WalkingEyeExperiment.Editor
{
    /// <summary>
    /// Validation dump of the guide takes: plays every take's full clip (&lt;file&gt;__full) on the experiment's character exactly
    /// as the runtime does (humanoid, root motion baked into the pose, PlayableGraph) and writes, per 60 Hz frame, the hips
    /// position, segment yaw angles (pelvis, chest, shoulders, neck, head), head pitch/roll and the ankle / toe positions.
    /// Trigger: create Temp/guide_kin.request (empty = all takes in Assets/GuideCharacter, or one take name per line).
    /// Output: IntegrationEvidence/guide_kinematics/&lt;take&gt;.csv and _report.txt.
    /// Nothing is changed in the project.
    /// </summary>
    [InitializeOnLoad]
    public static class GuideKinematicsDump
    {
        const string Request = "Temp/guide_kin.request";
        const string Folder = "Assets/GuideCharacter";
        const string OutDir = "IntegrationEvidence/guide_kinematics";
        const float Fps = 60f;
        static readonly CultureInfo C = CultureInfo.InvariantCulture;

        static GuideKinematicsDump() { EditorApplication.update += Poll; }

        static void Poll()
        {
            if (!File.Exists(Request) || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            string[] wanted;
            try { wanted = File.ReadAllLines(Request).Select(l => l.Trim()).Where(l => l.Length > 0).ToArray(); File.Delete(Request); }
            catch { return; }
            string rep;
            try { rep = Dump(wanted); } catch (Exception e) { rep = "KINEMATICS DUMP ERROR " + e; }
            string dir = wanted.Any(w => w.StartsWith("folder=")) ? "IntegrationEvidence/source_kinematics" : OutDir;
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "_report.txt"), DateTime.Now.ToString("o") + "\n" + rep);
        }

        [MenuItem("Experiment Integration/Dump Guide Take Kinematics (validation)")]
        static void Menu() => Debug.Log(Dump(new string[0]));

        static string F(float v) => v.ToString("0.0000", C);

        public static string Dump(string[] wanted)
        {
            var report = new StringBuilder();
            // "folder=<path>": humanoid .anim clips under that folder (retargeted recordings, Assets/SourceMotion), played on
            // the character its GuideClips.txt names; output to IntegrationEvidence/source_kinematics. Otherwise the iClone takes.
            string animFolder = wanted.Where(w => w.StartsWith("folder=")).Select(w => w.Substring(7).Trim().TrimEnd('/')).FirstOrDefault();
            wanted = wanted.Where(w => !w.StartsWith("folder=")).ToArray();
            string outDir = animFolder == null ? OutDir : "IntegrationEvidence/source_kinematics";
            var models = AssetDatabase.FindAssets("t:Model", new[] { animFolder ?? Folder }).Select(AssetDatabase.GUIDToAssetPath).Distinct()
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
            var withMesh = models.Where(p => AssetDatabase.LoadAllAssetsAtPath(p).OfType<Mesh>().Any()).ToList();
            string charPath = withMesh.FirstOrDefault(p => Path.GetFileName(p).IndexOf("character", StringComparison.OrdinalIgnoreCase) >= 0) ?? withMesh.FirstOrDefault();
            var animClips = new System.Collections.Generic.List<(AnimationClip clip, string take, string path)>();
            if (animFolder != null)
            {
                string sel = animFolder + "/GuideClips.txt";
                if (File.Exists(sel)) charPath = File.ReadAllLines(sel).Select(l => l.Trim()).Where(l => l.StartsWith("character:")).Select(l => l.Substring(10).Trim()).FirstOrDefault() ?? charPath;
                foreach (var p in AssetDatabase.FindAssets("t:AnimationClip", new[] { animFolder }).Select(AssetDatabase.GUIDToAssetPath).Distinct().Where(p => p.EndsWith(".anim")).OrderBy(p => p))
                {
                    var c = AssetDatabase.LoadAssetAtPath<AnimationClip>(p);
                    if (c) animClips.Add((c, c.name, p));
                }
            }
            else
                foreach (var path in models)
                    foreach (var clip in AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>())
                        if (clip.name.EndsWith("__full")) animClips.Add((clip, clip.name.Substring(0, clip.name.Length - 6), path));
            if (charPath == null) return "no character model in " + (animFolder ?? Folder);
            var character = AssetDatabase.LoadAssetAtPath<GameObject>(charPath);
            var charAnimator = character ? character.GetComponentInChildren<Animator>() : null;
            var avatar = charAnimator && charAnimator.avatar && charAnimator.avatar.isHuman ? charAnimator.avatar : AssetDatabase.LoadAllAssetsAtPath(charPath).OfType<Avatar>().FirstOrDefault(a => a && a.isHuman);
            if (!avatar) return "no humanoid avatar in " + charPath;
            report.AppendLine($"character {charPath} avatar {avatar.name}");
            Directory.CreateDirectory(outDir);

            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var go = (GameObject)UnityEngine.Object.Instantiate(character);
                SceneManager.MoveGameObjectToScene(go, scene);
                go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                var animator = go.GetComponentInChildren<Animator>() ?? go.AddComponent<Animator>();
                animator.avatar = avatar; animator.runtimeAnimatorController = null; animator.applyRootMotion = false; animator.enabled = true;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.Rebind();

                Transform B(HumanBodyBones b) => animator.GetBoneTransform(b);
                var hips = B(HumanBodyBones.Hips);
                var chest = B(HumanBodyBones.UpperChest) ?? B(HumanBodyBones.Chest) ?? B(HumanBodyBones.Spine);
                var neck = B(HumanBodyBones.Neck);
                var head = B(HumanBodyBones.Head);
                Transform lUL = B(HumanBodyBones.LeftUpperLeg), rUL = B(HumanBodyBones.RightUpperLeg);
                Transform lUA = B(HumanBodyBones.LeftUpperArm), rUA = B(HumanBodyBones.RightUpperArm);
                Transform lF = B(HumanBodyBones.LeftFoot), rF = B(HumanBodyBones.RightFoot);
                Transform lT = B(HumanBodyBones.LeftToes), rT = B(HumanBodyBones.RightToes);
                Transform lK = B(HumanBodyBones.LeftLowerLeg), rK = B(HumanBodyBones.RightLowerLeg);
                if (!hips || !chest || !head || !lUL || !rUL || !lUA || !rUA || !lF || !rF) return report + "missing humanoid bones";

                // Rest (bind) pose: the character faces +Z. Each bone's forward / up axis in its own local frame.
                Vector3 Local(Transform t, Vector3 world) => Quaternion.Inverse(t.rotation) * world;
                Vector3 hipsFwd = Local(hips, Vector3.forward), chestFwd = Local(chest, Vector3.forward), headFwd = Local(head, Vector3.forward), headUp = Local(head, Vector3.up);
                Vector3 neckFwd = neck ? Local(neck, Vector3.forward) : Vector3.forward;
                Vector3 chestUp = Local(chest, Vector3.up), hipsUp = Local(hips, Vector3.up);
                Vector3 lFootFwd = Local(lF, Vector3.forward), rFootFwd = Local(rF, Vector3.forward);
                float restAnkleY = (lF.position.y + rF.position.y) / 2f, restToeY = lT && rT ? (lT.position.y + rT.position.y) / 2f : float.NaN;
                report.AppendLine($"rest pose: ankle height {restAnkleY:0.000} m, toe height {restToeY:0.000} m, head height {head.position.y:0.000} m");

                float Yaw(Vector3 v) => Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;
                float LineYaw(Transform l, Transform r) { Vector3 d = r.position - l.position; return Mathf.Atan2(-d.z, d.x) * Mathf.Rad2Deg; }
                // Pitch (+ = forward lean) and roll (+ = lean to the segment's right) of a segment's up axis in its own heading frame.
                void Lean(Vector3 up, Vector3 fwd, out float pitch, out float roll)
                {
                    Vector3 f = new Vector3(fwd.x, 0f, fwd.z).normalized, r = new Vector3(f.z, 0f, -f.x);
                    pitch = Mathf.Asin(Mathf.Clamp(Vector3.Dot(up, f), -1f, 1f)) * Mathf.Rad2Deg;
                    roll = Mathf.Asin(Mathf.Clamp(Vector3.Dot(up, r), -1f, 1f)) * Mathf.Rad2Deg;
                }

                foreach (var (clip, take, path) in animClips)
                    {
                        if (wanted.Length > 0 && !wanted.Any(w => string.Equals(w, take, StringComparison.OrdinalIgnoreCase))) continue;

                        var graph = PlayableGraph.Create("kin");
                        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                        var output = AnimationPlayableOutput.Create(graph, "a", animator);
                        var playable = AnimationClipPlayable.Create(graph, clip);
                        playable.SetApplyFootIK(false);
                        output.SetSourcePlayable(playable);
                        graph.Play();
                        int frames = Mathf.Max(2, Mathf.FloorToInt(clip.length * Fps) + 1);
                        var sb = new StringBuilder("t,hips_x,hips_y,hips_z,pelvis_yaw,pelvis_line_yaw,chest_yaw,shoulder_line_yaw,neck_yaw,head_yaw,head_pitch,head_roll,head_x,head_y,head_z,lank_x,lank_y,lank_z,rank_x,rank_y,rank_z,ltoe_x,ltoe_y,ltoe_z,rtoe_x,rtoe_y,rtoe_z," +
                            "lsho_x,lsho_y,lsho_z,rsho_x,rsho_y,rsho_z,lknee_x,lknee_y,lknee_z,rknee_x,rknee_y,rknee_z,chest_pitch,chest_roll,pelvis_pitch,pelvis_roll,lfoot_yaw,rfoot_yaw\n");
                        for (int f = 0; f < frames; f++)
                        {
                            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                            MocapAvatarDriver.EvaluateClip(graph, playable, Mathf.Min(f / Fps, clip.length));
                            Vector3 hf = head.rotation * headFwd, hu = head.rotation * headUp;
                            float pitch = Mathf.Asin(Mathf.Clamp(hf.y, -1f, 1f)) * Mathf.Rad2Deg;
                            // Roll: angle of the head's up axis about its forward axis, relative to vertical.
                            Vector3 side = Vector3.Cross(Vector3.up, hf).normalized;
                            float roll = side.sqrMagnitude > 0 ? Mathf.Asin(Mathf.Clamp(Vector3.Dot(hu, side), -1f, 1f)) * Mathf.Rad2Deg : 0f;
                            Vector3 h = hips.position, hd = head.position, la = lF.position, ra = rF.position;
                            Vector3 lt = lT ? lT.position : la, rt = rT ? rT.position : ra;
                            sb.Append(F(f / Fps)).Append(',').Append(F(h.x)).Append(',').Append(F(h.y)).Append(',').Append(F(h.z)).Append(',')
                              .Append(F(Yaw(hips.rotation * hipsFwd))).Append(',').Append(F(LineYaw(lUL, rUL))).Append(',')
                              .Append(F(Yaw(chest.rotation * chestFwd))).Append(',').Append(F(LineYaw(lUA, rUA))).Append(',')
                              .Append(F(neck ? Yaw(neck.rotation * neckFwd) : float.NaN)).Append(',')
                              .Append(F(Yaw(hf))).Append(',').Append(F(pitch)).Append(',').Append(F(roll)).Append(',')
                              .Append(F(hd.x)).Append(',').Append(F(hd.y)).Append(',').Append(F(hd.z)).Append(',')
                              .Append(F(la.x)).Append(',').Append(F(la.y)).Append(',').Append(F(la.z)).Append(',')
                              .Append(F(ra.x)).Append(',').Append(F(ra.y)).Append(',').Append(F(ra.z)).Append(',')
                              .Append(F(lt.x)).Append(',').Append(F(lt.y)).Append(',').Append(F(lt.z)).Append(',')
                              .Append(F(rt.x)).Append(',').Append(F(rt.y)).Append(',').Append(F(rt.z)).Append(',');
                            Vector3 ls = lUA.position, rs = rUA.position, lk = lK ? lK.position : Vector3.zero, rk = rK ? rK.position : Vector3.zero;
                            Lean(chest.rotation * chestUp, chest.rotation * chestFwd, out float cp, out float cr);
                            Lean(hips.rotation * hipsUp, hips.rotation * hipsFwd, out float pp, out float pr);
                            sb.Append(F(ls.x)).Append(',').Append(F(ls.y)).Append(',').Append(F(ls.z)).Append(',')
                              .Append(F(rs.x)).Append(',').Append(F(rs.y)).Append(',').Append(F(rs.z)).Append(',')
                              .Append(F(lk.x)).Append(',').Append(F(lk.y)).Append(',').Append(F(lk.z)).Append(',')
                              .Append(F(rk.x)).Append(',').Append(F(rk.y)).Append(',').Append(F(rk.z)).Append(',')
                              .Append(F(cp)).Append(',').Append(F(cr)).Append(',').Append(F(pp)).Append(',').Append(F(pr)).Append(',')
                              .Append(F(Yaw(lF.rotation * lFootFwd))).Append(',').Append(F(Yaw(rF.rotation * rFootFwd))).Append('\n');
                        }
                        graph.Destroy();
                        File.WriteAllText(Path.Combine(outDir, take + ".csv"), sb.ToString());
                        report.AppendLine($"{take}: {frames} frames ({clip.length:0.00} s) from {Path.GetFileName(path)}");
                    }
                UnityEngine.Object.DestroyImmediate(go);
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
            return report.ToString();
        }
    }
}

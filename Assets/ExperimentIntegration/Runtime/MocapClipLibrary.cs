using System;
using System.Collections.Generic;
using PerceptionPilot;
using UnityEngine;

namespace WalkingEyeExperiment
{
    /// <summary>
    /// Recorded human walking (CMU Graphics Lab Motion Capture Database) for the perception pilot.
    /// Clips live in Resources/Mocap: manifest.json + one .bytes file per clip (float32, frames x joints x 3).
    /// Positions are the recorded skeleton's joint centres (forward kinematics of the CMU ASF/AMC data), in metres,
    /// Unity axes, with the walking direction before T0 along +Z and the root at T0 on the origin.
    /// They are skeleton joints, not raw optical-marker trajectories.
    /// </summary>
    public sealed class MocapClipLibrary
    {
        [Serializable] public class LeadIn { public string donor, donorDescription; public float seamRelT0, seamPoseRmsM; }
        [Serializable] public class ClipInfo
        {
            public string id, maneuver, file, source, trial, notes, skeleton;
            public int frames, subject;
            public float fps, t0, startLevel, measuredTurnDeg, measuredRiseM, t0InSourceS, recordedTargetStartsRelT0;
            public bool t0IsPseudo;
            /// <summary>Joints in this clip's .bytes, when it differs from the manifest's list. Lets one library
            /// hold recordings from different pipelines — 26-joint iClone turns beside 23-joint CMU stairs — so a
            /// stimulus set is one library rather than one per source. 0 means "use the manifest's".</summary>
            public int jointCount;
            /// <summary>Whether this clip has passed stimulus validation. Absent from a manifest means false, so a
            /// newly baked or placeholder clip is never mistaken for a validated research stimulus.</summary>
            public bool validated;
            public LeadIn[] leadIn;
            // Clips baked from character animation (iClone / Character Creator): the AnimationClip that the realistic
            // character plays directly, and the canonical frame used for the joint data (yaw about Y, then the hips
            // ground position at T0 moved to the origin): data = Rot(canonYawDeg) * (characterLocal - (canonX, 0, canonZ)).
            public string animClip;
            public float canonYawDeg, canonX, canonZ;
            // Provenance (logged per trial): the independent recording this clip was cut from, whether it is a mirror image
            // of that recording, and how T0 was determined.
            public string sourceTake, t0Method;
            public bool mirrored;

            /// <summary>Where the motion comes from (the "walker" log column): HOLD, Zenodo, LAFAN1, CMU or iClone.
            /// Retargeted recordings name their dataset before the colon in sourceTake ("HOLD:S0_normal_walk_0"); iClone
            /// takes have no prefix but do have an animation clip; the original CMU joint data has neither.</summary>
            public string SourceLabel
            {
                get
                {
                    int colon = string.IsNullOrEmpty(sourceTake) ? -1 : sourceTake.IndexOf(':');
                    if (colon > 0)
                    {
                        string dataset = sourceTake.Substring(0, colon);
                        return dataset.StartsWith("Zenodo", StringComparison.Ordinal) ? "Zenodo" : dataset; // "Zenodo12818935"
                    }
                    return string.IsNullOrEmpty(animClip) ? "CMU" : "iClone";
                }
            }
        }
        /// <summary>Recorded CMU skeleton of one subject: joint names, parent indices, rest offsets (m, Unity axes).</summary>
        [Serializable] public class Skeleton { public string id; public string[] names; public int[] parents; public float[] offsets; }
        [Serializable] class Manifest { public string[] joints; public string attribution, conversion; public ClipInfo[] clips; public Skeleton[] skeletons; }

        public sealed class Clip
        {
            public ClipInfo info;
            public ManeuverType maneuver;
            public Vector3[] data;    // frames * joints
            public int jointCount;
            public Skeleton skeleton;     // recorded skeleton (for the realistic avatar)
            public Quaternion[] rotations; // frames * skeleton joints, local rotations
            public int rotationCount;
            public bool HasRotations => rotations != null && skeleton != null;
            public AnimationClip animation;   // set for baked character clips: the avatar plays this clip itself

            /// <summary>Local joint rotations of the recorded skeleton at clip time t, slerped.</summary>
            public void SampleRotations(float t, Quaternion[] local)
            {
                float f = Mathf.Clamp(t * info.fps, 0f, info.frames - 1);
                int i0 = Mathf.FloorToInt(f), i1 = Mathf.Min(i0 + 1, info.frames - 1);
                float u = f - i0;
                int a = i0 * rotationCount, b = i1 * rotationCount;
                for (int j = 0; j < rotationCount; j++) local[j] = Quaternion.Slerp(rotations[a + j], rotations[b + j], u);
            }
            public float Duration => (info.frames - 1) / info.fps;
            float legLength = -1f;
            /// <summary>Recorded hip-knee-ankle length (m), averaged over both legs at T0.</summary>
            public float LegLength
            {
                get
                {
                    if (legLength > 0f) return legLength;
                    int f = Mathf.Clamp(Mathf.RoundToInt(T0 * info.fps), 0, info.frames - 1) * jointCount;
                    Vector3 P(int j) => data[f + j];
                    legLength = (Vector3.Distance(P(LHip), P(LKnee)) + Vector3.Distance(P(LKnee), P(LAnkle))
                               + Vector3.Distance(P(RHip), P(RKnee)) + Vector3.Distance(P(RKnee), P(RAnkle))) * .5f;
                    return legLength;
                }
            }
            /// <summary>Clip time (s) of the maneuver onset.</summary>
            public float T0 => info.t0;
            public string Spliced => info.leadIn == null || info.leadIn.Length == 0 ? "" : string.Join("+", Array.ConvertAll(info.leadIn, l => l.donor));

            /// <summary>Joint positions at clip time t (seconds), clamped to the clip, linearly interpolated.</summary>
            public void Sample(float t, Vector3[] joints)
            {
                float f = Mathf.Clamp(t * info.fps, 0f, info.frames - 1);
                int i0 = Mathf.FloorToInt(f), i1 = Mathf.Min(i0 + 1, info.frames - 1);
                float u = f - i0;
                int a = i0 * jointCount, b = i1 * jointCount;
                for (int j = 0; j < jointCount; j++) joints[j] = Vector3.LerpUnclamped(data[a + j], data[b + j], u);
            }
        }

        public static readonly string[] JointNames =
        {
            "Hips", "Spine", "Spine1", "Neck", "Neck1", "Head", "HeadTop",
            "LeftArm", "LeftForeArm", "LeftHand", "RightArm", "RightForeArm", "RightHand",
            "LeftUpLeg", "LeftLeg", "LeftFoot", "LeftToeBase", "RightUpLeg", "RightLeg", "RightFoot", "RightToeBase",
            "LeftHandIndex1", "RightHandIndex1",
            "HeadFront", "LeftEar", "RightEar"
        };
        public const int Hips = 0, Spine = 1, Spine1 = 2, Neck = 3, Neck1 = 4, Head = 5, HeadTop = 6,
            LShoulder = 7, LElbow = 8, LWrist = 9, RShoulder = 10, RElbow = 11, RWrist = 12,
            LHip = 13, LKnee = 14, LAnkle = 15, LToe = 16, RHip = 17, RKnee = 18, RAnkle = 19, RToe = 20,
            LFinger = 21, RFinger = 22, HeadFront = 23, LEar = 24, REar = 25;
        /// <summary>Joint count of data recorded before the head-orientation markers were added (CMU library).</summary>
        public const int LegacyJointCount = 23;

        /// <summary>
        /// Head-orientation landmarks from the head joint (skull base) and the head's forward / up axes: forehead (glabella
        /// region, 6 cm up and 10 cm forward) and both ears (tragion, 3 cm up and 7.5 cm to each side), scaled by headScale
        /// (1 = adult head with the top of the head 10 cm above the head joint).
        /// </summary>
        public static void HeadMarkers(Vector3 head, Vector3 forward, Vector3 up, float headScale, out Vector3 front, out Vector3 leftEar, out Vector3 rightEar)
        {
            forward = Vector3.ProjectOnPlane(forward, up).normalized;
            Vector3 right = Vector3.Cross(up, forward).normalized;
            front = head + (up * .06f + forward * .10f) * headScale;
            leftEar = head + (up * .03f - right * .075f) * headScale;
            rightEar = head + (up * .03f + right * .075f) * headScale;
        }

        public string Attribution { get; private set; }
        public string Error { get; private set; }
        public readonly List<Clip> Clips = new List<Clip>();
        readonly Dictionary<ManeuverType, List<Clip>> byManeuver = new Dictionary<ManeuverType, List<Clip>>();

        static MocapClipLibrary cached;
        public static void ClearCache() => cached = null;
        /// <summary>Resources folder the clips come from: Resources/MotionSource.txt names it (e.g. GuideMotion); default Mocap (CMU).</summary>
        public static string Folder { get; private set; } = "Mocap";
        /// <summary>Character and AnimationClips for baked character motion (null for the CMU library).</summary>
        public static GuideClipSet ClipSet { get; private set; }
        public static MocapClipLibrary Load()
        {
            if (cached != null) return cached;
            var lib = new MocapClipLibrary();
            var source = Resources.Load<TextAsset>("MotionSource");
            Folder = source && !string.IsNullOrWhiteSpace(source.text) ? source.text.Trim() : "Mocap";
            var manifestAsset = Resources.Load<TextAsset>(Folder + "/manifest");
            if (!manifestAsset && Folder != "Mocap") { Debug.LogError($"[Mocap] Resources/{Folder}/manifest.json missing; using the CMU library"); Folder = "Mocap"; manifestAsset = Resources.Load<TextAsset>("Mocap/manifest"); }
            ClipSet = Resources.Load<GuideClipSet>(Folder + "/clips");
            if (!manifestAsset) { lib.Error = "Resources/Mocap/manifest.json is missing"; return cached = lib; }
            var manifest = JsonUtility.FromJson<Manifest>(manifestAsset.text);
            int manifestJoints = manifest?.joints?.Length ?? 0;
            if (manifestJoints != JointNames.Length && manifestJoints != LegacyJointCount) { lib.Error = "Mocap manifest joint list does not match"; return cached = lib; }
            lib.Attribution = manifest.attribution;
            foreach (var info in manifest.clips)
            {
                if (!Enum.TryParse(info.maneuver, out ManeuverType type)) { Debug.LogWarning("[Mocap] Unknown maneuver " + info.maneuver); continue; }
                var bytes = Resources.Load<TextAsset>(Folder + "/" + info.file);
                // A clip may declare its own joint count; otherwise it uses the manifest's.
                int fileJoints = info.jointCount > 0 ? info.jointCount : manifestJoints;
                if (fileJoints != JointNames.Length && fileJoints != LegacyJointCount)
                { Debug.LogError($"[Mocap] {info.id}: unsupported joint count {fileJoints}"); continue; }
                int nFile = info.frames * fileJoints, n = info.frames * JointNames.Length;
                if (!bytes || bytes.bytes.Length != nFile * 12) { Debug.LogError("[Mocap] Missing or wrong-size data for " + info.id); continue; }
                var raw = bytes.bytes;
                var data = new Vector3[n];
                for (int f = 0; f < info.frames; f++)
                    for (int j = 0; j < fileJoints; j++)
                    {
                        int k = f * fileJoints + j;
                        data[f * JointNames.Length + j] = new Vector3(BitConverter.ToSingle(raw, k * 12), BitConverter.ToSingle(raw, k * 12 + 4), BitConverter.ToSingle(raw, k * 12 + 8));
                    }
                var clip = new Clip { info = info, maneuver = type, data = data, jointCount = JointNames.Length };
                if (manifest.skeletons != null)
                    foreach (var sk in manifest.skeletons) if (sk.id == info.skeleton) clip.skeleton = sk;
                if (!string.IsNullOrEmpty(info.animClip))
                {
                    clip.animation = ClipSet ? ClipSet.Find(info.animClip) : null;
                    if (!clip.animation) Debug.LogError($"[Mocap] Animation clip '{info.animClip}' for {info.id} not found in Resources/{Folder}/clips");
                }
                var rotAsset = clip.animation ? null : Resources.Load<TextAsset>(Folder + "/" + info.file + "_rot");
                if (clip.animation) { }
                else if (clip.skeleton != null && rotAsset)
                {
                    int k = clip.skeleton.names.Length, m = info.frames * k;
                    var rb = rotAsset.bytes;
                    if (rb.Length == m * 16)
                    {
                        clip.rotations = new Quaternion[m]; clip.rotationCount = k;
                        for (int q = 0; q < m; q++)
                            clip.rotations[q] = new Quaternion(BitConverter.ToSingle(rb, q * 16), BitConverter.ToSingle(rb, q * 16 + 4),
                                                               BitConverter.ToSingle(rb, q * 16 + 8), BitConverter.ToSingle(rb, q * 16 + 12));
                    }
                    else Debug.LogError("[Mocap] Wrong-size rotation data for " + info.id);
                    Resources.UnloadAsset(rotAsset);
                }
                else Debug.LogWarning("[Mocap] No joint rotations for " + info.id + " (realistic avatar cannot play it)");
                if (fileJoints == LegacyJointCount) AddHeadMarkers(clip);
                lib.Clips.Add(clip);
                if (!lib.byManeuver.TryGetValue(type, out var list)) lib.byManeuver[type] = list = new List<Clip>();
                list.Add(clip);
                Resources.UnloadAsset(bytes);
            }
            if (lib.Clips.Count == 0) lib.Error = "No mocap clips could be loaded";
            Debug.Log($"[Mocap] Loaded {lib.Clips.Count} clips from Resources/{Folder}");
            return cached = lib;
        }

        /// <summary>
        /// Head-orientation markers for recordings made before they were part of the data (CMU library): the head's
        /// orientation comes from forward kinematics of the recorded joint rotations, checked against the recorded head
        /// position. Without rotations (or if the check fails) the markers stay at the head centre and a warning is logged.
        /// </summary>
        static void AddHeadMarkers(Clip clip)
        {
            int J = JointNames.Length, F = clip.info.frames;
            var sk = clip.skeleton;
            int headIdx = -1, hipsIdx = -1;
            if (clip.HasRotations)
                for (int i = 0; i < sk.names.Length; i++) { if (sk.names[i] == "Head") headIdx = i; if (sk.names[i] == "Hips") hipsIdx = i; }
            bool ok = headIdx >= 0 && hipsIdx >= 0;
            int k = ok ? sk.names.Length : 0;
            var rot = new Quaternion[k]; var pos = new Vector3[k];
            float worst = 0f;
            for (int f = 0; f < F; f++)
            {
                int b = f * J;
                Vector3 head = clip.data[b + Head], top = clip.data[b + HeadTop];
                float scale = Mathf.Clamp(Vector3.Distance(head, top) / .10f, .6f, 2.5f);
                if (!ok) { clip.data[b + HeadFront] = clip.data[b + LEar] = clip.data[b + REar] = (head + top) * .5f; continue; }
                for (int j = 0; j < k; j++)
                {
                    int p = sk.parents[j];
                    var local = clip.rotations[f * clip.rotationCount + j];
                    var off = new Vector3(sk.offsets[j * 3], sk.offsets[j * 3 + 1], sk.offsets[j * 3 + 2]);
                    rot[j] = p < 0 ? local : rot[p] * local;
                    pos[j] = p < 0 ? clip.data[b + Hips] : pos[p] + rot[p] * off;
                }
                worst = Mathf.Max(worst, Vector3.Distance(pos[headIdx], head));
                HeadMarkers(head, rot[headIdx] * Vector3.forward, rot[headIdx] * Vector3.up, scale,
                    out clip.data[b + HeadFront], out clip.data[b + LEar], out clip.data[b + REar]);
            }
            if (!ok) Debug.LogWarning($"[Mocap] {clip.info.id}: no head rotation available; head-orientation markers placed at the head centre");
            else if (worst > .03f) Debug.LogWarning($"[Mocap] {clip.info.id}: forward kinematics of the head is {worst * 100f:0.0} cm from the recorded head; check the head markers");
        }

        public bool Has(ManeuverType m) => byManeuver.TryGetValue(m, out var l) && l.Count > 0;
        public IReadOnlyList<Clip> For(ManeuverType m) => byManeuver.TryGetValue(m, out var l) ? l : (IReadOnlyList<Clip>)Array.Empty<Clip>();
    }
}

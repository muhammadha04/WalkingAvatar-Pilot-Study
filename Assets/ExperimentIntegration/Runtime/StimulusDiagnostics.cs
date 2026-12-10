using System;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using TMPro;

namespace WalkingEyeExperiment
{
    /// <summary>
    /// Stimulus inspector. Replays one recorded clip exactly as a trial presents it — same placement, same ground
    /// offset, same hide rule — at any cutoff, at any speed, one frame at a time, with every number that defines the
    /// trial on screen: which library is loaded, the clip and its source take, the detected T0 and how it was found,
    /// where the cutoff falls in clip time, and how far each body segment has turned relative to its own approach.
    ///
    /// It measures; it never alters. No pose is smoothed, no T0 is shifted, nothing is added to the motion. The
    /// segment readout is the same quantity the offline analysis reports, computed live from the joints on screen.
    /// </summary>
    public sealed class StimulusDiagnostics : MonoBehaviour
    {
        public event Action Closed;

        // ── what a trial does, reproduced ─────────────────────────────────────────
        const float LeadIn = 2f;              // PerceptionPilotDemoRunner.leadInSeconds (no jitter here)
        const float ViewDistance = 4f;        // PerceptionPilotDemoRunner.cutoffDistance
        static readonly int[] Cutoffs = { -600, -300, -100, 0, 400, 800 };   // ms relative to T0; plus "full clip"
        static readonly float[] Speeds = { 1f, .5f, .25f, .1f };

        MocapClipLibrary library;
        MocapFigure figure;
        Camera cam;
        Transform head;
        float floorY;
        Vector3 standPosition, standForward;

        int clipIndex, cutoffIndex = 1, speedIndex, modeIndex;
        bool fullClip, playing, everPlayed;
        float timeRelT0, windowStart, windowEnd;

        Vector3[] poseBuffer, worldBuffer;
        Vector3 origin; Quaternion baseRotation;

        // per-clip approach reference, measured from the clip itself
        float refPath, refPelvis, refChest, refHead;
        float sdPath, sdPelvis, sdChest, sdHead;

        Canvas canvas;
        TextMeshProUGUI libraryValue, clipValue, sourceValue, t0Value, windowValue, nowValue, speedValue, modeValue, cueValue, stateValue, hintText;
        StudyUi.Track track;
        RectTransform markT0, markCutoff, markPlayhead;
        Image warnBar;

        public static StimulusDiagnostics Open(GameObject avatarPrefab, Avatar rig, Camera camera, Transform headTransform, float floor)
        {
            var go = new GameObject("Stimulus Diagnostics");
            var diag = go.AddComponent<StimulusDiagnostics>();
            diag.cam = camera; diag.head = headTransform ? headTransform : (camera ? camera.transform : null); diag.floorY = floor;
            diag.Begin(avatarPrefab, rig);
            return diag;
        }

        void Begin(GameObject avatarPrefab, Avatar rig)
        {
            library = MocapClipLibrary.Load();
            poseBuffer = new Vector3[MocapClipLibrary.JointNames.Length];
            worldBuffer = new Vector3[poseBuffer.Length];

            Transform reference = head ? head : transform;
            standPosition = reference.position; standPosition.y = floorY;
            standForward = Vector3.ProjectOnPlane(reference.forward, Vector3.up).normalized;
            if (standForward.sqrMagnitude < 1e-4f) standForward = Vector3.forward;

            figure = MocapFigure.Create(MocapFigure.Mode.Realistic);
            figure.name = "Diagnostics Figure";
            if (avatarPrefab)
            {
                var driver = MocapAvatarDriver.Create(avatarPrefab, rig);
                if (driver) figure.AttachAvatar(driver);
            }
            BuildScreen();
            if (library.Clips.Count > 0) LoadClip(0); else SetState("No clips in the active library", StudyUi.Bad);
        }

        void OnDestroy()
        {
            if (figure) Destroy(figure.gameObject);
            if (canvas) Destroy(canvas.gameObject);
        }

        // ── clip handling ─────────────────────────────────────────────────────────
        MocapClipLibrary.Clip Current => library.Clips[Mathf.Clamp(clipIndex, 0, library.Clips.Count - 1)];

        void LoadClip(int index)
        {
            clipIndex = (index % library.Clips.Count + library.Clips.Count) % library.Clips.Count;
            var clip = Current;
            if (figure.HasAvatar && !figure.Avatar.Prepare(clip))
                Debug.LogWarning("[Diagnostics] the realistic avatar cannot play " + clip.info.id);

            // placement: identical to PerceptionPilotDemoRunner.RunTrial
            ResolveWindow();
            clip.Sample(clip.T0 + windowStart, poseBuffer);
            float groundOffset = clip.animation
                ? floorY + clip.info.startLevel
                : floorY + clip.info.startLevel - Mathf.Min(poseBuffer[MocapClipLibrary.LToe].y, poseBuffer[MocapClipLibrary.RToe].y);
            baseRotation = Quaternion.LookRotation(standForward, Vector3.up);
            clip.Sample(clip.T0, poseBuffer);
            Vector3 atTurn = poseBuffer[MocapClipLibrary.Hips];
            Vector3 target = standPosition + standForward * ViewDistance;
            origin = target - baseRotation * new Vector3(atTurn.x, 0f, atTurn.z) + Vector3.up * groundOffset;
            figure.GroundY = floorY + clip.info.startLevel;

            MeasureApproach(clip);
            playing = false; everPlayed = false;
            timeRelT0 = windowStart;
            Apply(timeRelT0);
            RefreshTrack();
            RefreshReadout();
            SetState("Ready — SPACE to play the trial window", StudyUi.Muted);
        }

        void ResolveWindow()
        {
            var clip = Current;
            float cutoff = fullClip ? clip.Duration - clip.T0 : Cutoffs[cutoffIndex] / 1000f;
            windowEnd = Mathf.Min(cutoff, clip.Duration - clip.T0);
            windowStart = fullClip ? -clip.T0 : Mathf.Max(windowEnd - LeadIn, -clip.T0);
            if (windowEnd <= windowStart) windowStart = -clip.T0;
        }

        /// <summary>
        /// Approach reference and gait sway for the live readout: mean and SD of each segment's yaw over the straight
        /// walking that precedes T0 (from the start of the recording, or 3 s before T0, up to 0.3 s before it).
        /// </summary>
        void MeasureApproach(MocapClipLibrary.Clip clip)
        {
            float to = -.3f, from = Mathf.Max(-clip.T0, to - 3f);
            int n = Mathf.Max(2, Mathf.RoundToInt((to - from) * clip.info.fps));
            float sp = 0, sq = 0, cp = 0, cq = 0, hp = 0, hq = 0, pp = 0, pq = 0;
            Vector3 previousHips = Vector3.zero; bool hasPrevious = false;
            for (int i = 0; i < n; i++)
            {
                float t = Mathf.Lerp(from, to, i / (float)(n - 1));
                clip.Sample(clip.T0 + t, poseBuffer);
                float pelvis = YawOf(Vector3.Cross(poseBuffer[MocapClipLibrary.RHip] - poseBuffer[MocapClipLibrary.LHip], Vector3.up));
                float chest = YawOf(Vector3.Cross(poseBuffer[MocapClipLibrary.RShoulder] - poseBuffer[MocapClipLibrary.LShoulder], Vector3.up));
                float headYaw = YawOf(HeadForward(poseBuffer));
                Accumulate(pelvis, ref pp, ref pq); Accumulate(chest, ref cp, ref cq); Accumulate(headYaw, ref hp, ref hq);
                if (hasPrevious)
                {
                    Vector3 step = poseBuffer[MocapClipLibrary.Hips] - previousHips; step.y = 0f;
                    if (step.sqrMagnitude > 1e-8f) Accumulate(YawOf(step), ref sp, ref sq);
                }
                previousHips = poseBuffer[MocapClipLibrary.Hips]; hasPrevious = true;
            }
            refPelvis = Mathf.Atan2(pp, pq) * Mathf.Rad2Deg; refChest = Mathf.Atan2(cp, cq) * Mathf.Rad2Deg;
            refHead = Mathf.Atan2(hp, hq) * Mathf.Rad2Deg; refPath = Mathf.Atan2(sp, sq) * Mathf.Rad2Deg;
            sdPelvis = CircularSd(pp, pq, n); sdChest = CircularSd(cp, cq, n); sdHead = CircularSd(hp, hq, n); sdPath = CircularSd(sp, sq, n - 1);
        }

        static void Accumulate(float degrees, ref float sin, ref float cos)
        { sin += Mathf.Sin(degrees * Mathf.Deg2Rad); cos += Mathf.Cos(degrees * Mathf.Deg2Rad); }

        static float CircularSd(float sin, float cos, int n)
        {
            float r = Mathf.Sqrt(sin * sin + cos * cos) / Mathf.Max(1, n);
            return r >= .9999f ? 0f : Mathf.Sqrt(-2f * Mathf.Log(Mathf.Max(1e-6f, r))) * Mathf.Rad2Deg;
        }

        static float YawOf(Vector3 v) { v.y = 0f; return v.sqrMagnitude < 1e-8f ? 0f : Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg; }

        static Vector3 HeadForward(Vector3[] pose)
        {
            Vector3 midEar = (pose[MocapClipLibrary.LEar] + pose[MocapClipLibrary.REar]) * .5f;
            Vector3 forward = pose[MocapClipLibrary.HeadFront] - midEar;
            if (forward.sqrMagnitude < 1e-8f) forward = pose[MocapClipLibrary.Head] - pose[MocapClipLibrary.Neck];
            return forward;
        }

        void Apply(float t)
        {
            var clip = Current;
            clip.Sample(clip.T0 + t, poseBuffer);
            for (int k = 0; k < poseBuffer.Length; k++) worldBuffer[k] = origin + baseRotation * poseBuffer[k];
            figure.SetPose(worldBuffer);
            if (figure.CurrentMode == MocapFigure.Mode.Realistic && figure.Avatar)
                figure.Avatar.SetPose(clip, clip.T0 + t, origin, baseRotation, worldBuffer);
        }

        // ── input ─────────────────────────────────────────────────────────────────
        void Update()
        {
            var keys = Keyboard.current;
            if (keys != null)
            {
                if (keys.escapeKey.wasPressedThisFrame) { Close(); return; }
                if (keys.leftBracketKey.wasPressedThisFrame) LoadClip(clipIndex - 1);
                if (keys.rightBracketKey.wasPressedThisFrame) LoadClip(clipIndex + 1);
                if (keys.minusKey.wasPressedThisFrame) CycleCutoff(-1);
                if (keys.equalsKey.wasPressedThisFrame) CycleCutoff(1);
                if (keys.fKey.wasPressedThisFrame) { fullClip = !fullClip; ResolveWindow(); Restart(); }
                if (keys.spaceKey.wasPressedThisFrame) { if (playing) playing = false; else Restart(); }
                if (keys.rKey.wasPressedThisFrame) Restart();
                if (keys.tKey.wasPressedThisFrame) { playing = false; timeRelT0 = 0f; Apply(0f); SetState("At T0", StudyUi.Accent); }
                if (keys.mKey.wasPressedThisFrame) CycleMode();
                if (keys.digit1Key.wasPressedThisFrame) SetSpeed(0);
                if (keys.digit2Key.wasPressedThisFrame) SetSpeed(1);
                if (keys.digit3Key.wasPressedThisFrame) SetSpeed(2);
                if (keys.digit4Key.wasPressedThisFrame) SetSpeed(3);
                if (keys.commaKey.wasPressedThisFrame) Step(-1);
                if (keys.periodKey.wasPressedThisFrame) Step(1);
            }
            // Controller bindings for the inspector, on the Diagnostics map so they cannot reach the menu or a trial.
            var xr = XrInput.I;
            if (xr.ActiveMap != InputMap.Diagnostics) xr.SetMap(InputMap.Diagnostics);
            if (xr.DiagSelect) { if (playing) playing = false; else Restart(); }
            if (xr.DiagA) CycleCutoff(1);
            if (xr.DiagB) CycleMode();
            if (xr.DiagX) LoadClip(clipIndex + 1);
            if (xr.DiagY) { fullClip = !fullClip; ResolveWindow(); Restart(); }
            if (playing)
            {
                timeRelT0 += Time.unscaledDeltaTime * Speeds[speedIndex];
                if (timeRelT0 >= windowEnd)
                {
                    timeRelT0 = windowEnd; playing = false; everPlayed = true;
                    Apply(timeRelT0);
                    SetState(fullClip ? "End of clip" : $"Hidden here — cutoff {Cutoffs[cutoffIndex]:+0;-0} ms", StudyUi.Warn);
                }
                else Apply(timeRelT0);
            }
            RefreshReadout();
            if (canvas && head) canvas.transform.localRotation = Quaternion.identity;
        }

        void Restart() { ResolveWindow(); timeRelT0 = windowStart; playing = true; Apply(timeRelT0); RefreshTrack(); SetState("Playing", StudyUi.Good); }

        void Step(int frames)
        {
            playing = false;
            float dt = frames / Mathf.Max(1f, Current.info.fps);
            timeRelT0 = Mathf.Clamp(timeRelT0 + dt, -Current.T0, Current.Duration - Current.T0);
            Apply(timeRelT0);
            SetState($"Frame step  ({(timeRelT0 >= windowEnd ? "past the cutoff" : "inside the window")})",
                timeRelT0 > windowEnd ? StudyUi.Warn : StudyUi.Accent);
        }

        void CycleCutoff(int by)
        {
            if (fullClip) { fullClip = false; }
            else cutoffIndex = (cutoffIndex + by % Cutoffs.Length + Cutoffs.Length) % Cutoffs.Length;
            ResolveWindow(); Restart();
        }

        void SetSpeed(int index) { speedIndex = Mathf.Clamp(index, 0, Speeds.Length - 1); }

        void CycleMode()
        {
            modeIndex = (modeIndex + 1) % 3;
            figure.SetMode(modeIndex == 0 ? MocapFigure.Mode.Realistic
                : modeIndex == 1 ? MocapFigure.Mode.StickFigure : MocapFigure.Mode.PointLight);
            Apply(timeRelT0);
        }

        public void Close() { Closed?.Invoke(); Destroy(gameObject); }

        // ── screen ────────────────────────────────────────────────────────────────
        void BuildScreen()
        {
            const float W = 780f, Inner = 700f;
            canvas = StudyUi.Screen("Stimulus Diagnostics Screen", head, cam, 1.05f, -.26f, 620);
            var root = canvas.transform;
            StudyUi.Box(root, "Backdrop", Vector2.zero, new Vector2(W, 560), StudyUi.Backdrop, 14);

            StudyUi.Label(root, "Title", new Vector2(-Inner * .5f + 170, 243), new Vector2(340, 34), "Stimulus inspector",
                StudyUi.Title, StudyUi.Text, TextAlignmentOptions.Left, FontWeight.Medium);
            warnBar = StudyUi.Box(root, "Warning", new Vector2(0, 208), new Vector2(Inner, 2), StudyUi.Hairline);

            StudyUi.Section(root, 182, Inner, "Source");
            libraryValue = StudyUi.Row(root, 150, Inner, "Motion library");
            clipValue = StudyUi.Row(root, 100, Inner, "Clip", "[ ]", StudyUi.Accent);
            sourceValue = StudyUi.Row(root, 52, Inner, "Recorded take");

            StudyUi.Divider(root, 24, Inner);
            StudyUi.Section(root, 4, Inner, "Timing");
            t0Value = StudyUi.Row(root, -28, Inner, "Detected T0");
            windowValue = StudyUi.Row(root, -76, Inner, "Shown window", "- =", StudyUi.Accent);
            nowValue = StudyUi.Row(root, -124, Inner, "Playhead", ", .", StudyUi.Accent);

            StudyUi.Divider(root, -152, Inner);
            StudyUi.Section(root, -172, Inner, "Live measurement");
            cueValue = StudyUi.Label(root, "Cue", new Vector2(0, -210), new Vector2(Inner, 40), "",
                StudyUi.Small, StudyUi.Text, TextAlignmentOptions.Left);

            // timeline
            track = StudyUi.MakeTrack(root, new Vector2(0, -246), Inner, 6, StudyUi.Accent);
            markT0 = track.Marker("T0 marker", .5f, StudyUi.Good, 2f, 20f);
            markCutoff = track.Marker("Cutoff marker", .5f, StudyUi.Warn, 2f, 20f);
            markPlayhead = track.Marker("Playhead", 0f, StudyUi.Text, 3f, 26f);

            speedValue = StudyUi.Label(root, "Speed", new Vector2(-Inner * .5f + 90, -278), new Vector2(180, 24), "",
                StudyUi.Micro, StudyUi.Muted, TextAlignmentOptions.Left);
            modeValue = StudyUi.Label(root, "Mode", new Vector2(0, -278), new Vector2(240, 24), "",
                StudyUi.Micro, StudyUi.Muted, TextAlignmentOptions.Center);
            stateValue = StudyUi.Label(root, "State", new Vector2(Inner * .5f - 120, -278), new Vector2(240, 24), "",
                StudyUi.Micro, StudyUi.Muted, TextAlignmentOptions.Right);

            hintText = StudyUi.Label(root, "Hints", new Vector2(0, -312), new Vector2(Inner, 22),
                "space play   f full clip   r replay   t jump to T0   1-4 speed   , . frame   m representation   esc close",
                StudyUi.Micro, StudyUi.Faint, TextAlignmentOptions.Center);
        }

        void RefreshTrack()
        {
            var clip = Current;
            float a = -clip.T0, b = clip.Duration - clip.T0, span = Mathf.Max(.001f, b - a);
            track.MoveMarker(markT0, (0f - a) / span);
            track.MoveMarker(markCutoff, (windowEnd - a) / span);
        }

        void SetState(string message, Color color) { if (stateValue) { stateValue.text = message; stateValue.color = color; } }

        void RefreshReadout()
        {
            if (!libraryValue || library == null || library.Clips.Count == 0) return;
            var clip = Current;
            // Amber for any library that must not be read as validated stimuli: the superseded iClone bakes, and the
            // demonstration library, which is Motion Director motion kept for showing the concept, not for collecting data.
            bool demo = MocapClipLibrary.Folder == DemoProfile.Library;
            bool stale = demo || MocapClipLibrary.Folder == "GuideMotion" || MocapClipLibrary.Folder == "Mocap";
            libraryValue.text = demo
                ? $"{MocapClipLibrary.Folder}  ·  {library.Clips.Count} clips  ·  DEMONSTRATION, not validated stimuli"
                : $"{MocapClipLibrary.Folder}  ·  {library.Clips.Count} clips";
            libraryValue.color = stale ? StudyUi.Warn : StudyUi.Good;
            if (warnBar) warnBar.color = stale ? StudyUi.Warn : StudyUi.Hairline;

            clipValue.text = $"{clipIndex + 1}/{library.Clips.Count}  {clip.info.id}";
            sourceValue.text = string.IsNullOrEmpty(clip.info.sourceTake) ? clip.info.trial : clip.info.sourceTake;
            if (clip.info.mirrored) { sourceValue.text += "  (mirrored)"; sourceValue.color = StudyUi.Warn; }
            else sourceValue.color = StudyUi.Text;

            t0Value.text = $"{clip.T0:0.000} s" + (clip.info.t0IsPseudo ? "  pseudo" : "") +
                           $"   turn {clip.info.measuredTurnDeg:+0.0;-0.0}°";
            string cutoffLabel = fullClip ? "full clip" : $"{Cutoffs[cutoffIndex]:+0;-0} ms";
            windowValue.text = $"{cutoffLabel}   {clip.T0 + windowStart:0.00}→{clip.T0 + windowEnd:0.00} s   ({windowEnd - windowStart:0.00} s shown)";
            windowValue.color = (!fullClip && windowEnd - windowStart < LeadIn - .01f) ? StudyUi.Warn : StudyUi.Text;

            int frame = Mathf.RoundToInt((clip.T0 + timeRelT0) * clip.info.fps);
            nowValue.text = $"{clip.T0 + timeRelT0:0.000} s   T0{timeRelT0:+0.000;-0.000}   frame {frame}/{clip.info.frames - 1}";

            speedValue.text = "speed " + (Speeds[speedIndex] >= 1f ? "1.0x" : Speeds[speedIndex].ToString("0.00") + "x");
            modeValue.text = figure.CurrentMode == MocapFigure.Mode.Realistic ? "realistic"
                : figure.CurrentMode == MocapFigure.Mode.StickFigure ? "stick figure" : "point-light";

            cueValue.text = CueLine(clip);
        }

        /// <summary>Each segment's yaw now, minus its own approach mean, in degrees and in gait-sway SD.</summary>
        string CueLine(MocapClipLibrary.Clip clip)
        {
            clip.Sample(clip.T0 + timeRelT0, poseBuffer);
            float pelvis = Mathf.DeltaAngle(refPelvis, YawOf(Vector3.Cross(poseBuffer[MocapClipLibrary.RHip] - poseBuffer[MocapClipLibrary.LHip], Vector3.up)));
            float chest = Mathf.DeltaAngle(refChest, YawOf(Vector3.Cross(poseBuffer[MocapClipLibrary.RShoulder] - poseBuffer[MocapClipLibrary.LShoulder], Vector3.up)));
            float headYaw = Mathf.DeltaAngle(refHead, YawOf(HeadForward(poseBuffer)));
            float sign = clip.info.measuredTurnDeg >= 0f ? 1f : -1f;      // positive = toward the turn
            var text = new StringBuilder("relative to this clip's own approach, + = toward the turn:   ");
            text.Append(Seg("pelvis", sign * pelvis, sdPelvis)).Append("   ");
            text.Append(Seg("chest", sign * chest, sdChest)).Append("   ");
            text.Append(Seg("head", sign * headYaw, sdHead));
            return text.ToString();
        }

        static string Seg(string name, float degrees, float sd)
        {
            string z = sd > .05f ? $" ({degrees / sd:+0.0;-0.0} SD)" : "";
            return $"{name} {degrees:+0.0;-0.0}°{z}";
        }
    }
}

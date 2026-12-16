using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using PerceptionPilot;

namespace WalkingEyeExperiment
{
    /// <summary>
    /// Automated Play Mode self-test. Drop a file at Temp/selftest.request and press Play: the test configures a
    /// short session, drives it with scripted controller input through the same code path a participant's button
    /// press uses, checks the flow and the log, writes IntegrationEvidence/selftest-report.md and leaves Play Mode.
    ///
    /// It is a regression harness, so it is deliberately blunt about what it cannot see. Anything that depends on
    /// how the motion LOOKS or how the headset FEELS is reported as requiring the headset, never as a pass.
    /// </summary>
    public sealed class SelfTest : MonoBehaviour
    {
        const string RequestPath = "Temp/selftest.request";
        const string ReportPath  = "IntegrationEvidence/selftest-report.md";
        const float  Timeout     = 300f;

        enum Kind { Automated, NeedsHeadset, Info }
        struct Check { public string name, detail; public bool? pass; public Kind kind; }

        readonly List<Check> checks = new List<Check>();
        readonly CultureInfo C = CultureInfo.InvariantCulture;

        void Pass(string n, string d = "")   => checks.Add(new Check { name = n, pass = true,  detail = d, kind = Kind.Automated });
        void Fail(string n, string d = "")   => checks.Add(new Check { name = n, pass = false, detail = d, kind = Kind.Automated });
        void Check2(string n, bool ok, string d = "") { if (ok) Pass(n, d); else Fail(n, d); }
        void Manual(string n, string d = "") => checks.Add(new Check { name = n, pass = null, detail = d, kind = Kind.NeedsHeadset });
        void Note(string n, string d = "")   => checks.Add(new Check { name = n, pass = null, detail = d, kind = Kind.Info });

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (!File.Exists(RequestPath)) return;
            var go = new GameObject("Walking Study Self Test");
            DontDestroyOnLoad(go);
            go.AddComponent<SelfTest>();
        }

        string options = "";
        string Opt(string key, string fallback)
        {
            foreach (var part in options.Split(';'))
            {
                var kv = part.Split('=');
                if (kv.Length == 2 && kv[0].Trim() == key) return kv[1].Trim();
            }
            return fallback;
        }

        IEnumerator Start()
        {
            try { options = File.ReadAllText(RequestPath); } catch { options = ""; }
            Debug.Log("[SelfTest] starting with options: " + options.Replace('\n', ' '));
            yield return null; yield return null;
            yield return StartCoroutine(Run());
            WriteReport();
            try { File.Delete(RequestPath); } catch { }
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#endif
        }

        IEnumerator Run()
        {
            float t0 = Time.realtimeSinceStartup;

            // ── 1. motion library ────────────────────────────────────────────────────────────────────
            var lib = MocapClipLibrary.Load();
            Check2("Motion library loads", lib != null && string.IsNullOrEmpty(lib.Error),
                   lib == null ? "Load() returned null" : (lib.Error ?? "") + " folder=" + MocapClipLibrary.Folder);
            if (lib == null) yield break;
            Note("Library folder", MocapClipLibrary.Folder + ", " + lib.Clips.Count + " clips");

            var wanted = new[] { "30R", "30L", "60R", "60L", "90R", "90L" };
            int found = 0;
            foreach (var w in wanted)
                if (lib.Clips.Any(c => c.info.id != null && c.info.id.Contains("HOLD_" + w))) found++;
            Check2("All six HOLD pilot clips present", found == 6, found + " of 6 found");

            foreach (var c in lib.Clips.Where(c => c.info.id != null && c.info.id.StartsWith("HOLD_")))
                Note("clip " + c.info.id, string.Format(C, "{0} frames, T0 {1:0.000} s, duration {2:0.00} s, validated={3}",
                     c.info.frames, c.T0, c.Duration, c.info.validated));

            // ── 2. bring the experiment up ───────────────────────────────────────────────────────────
            // The runner and the figure do not exist at scene load: SeatedWalkingPlatform creates them when the
            // experiment begins. The first version of this test looked for them immediately and failed on both.
            SeatedWalkingPlatform platform = null;
            float waited = Time.realtimeSinceStartup;
            while (platform == null && Time.realtimeSinceStartup - waited < 15f)
            { platform = FindFirstObjectByType<SeatedWalkingPlatform>(); yield return null; }
            Check2("SeatedWalkingPlatform present", platform != null);
            if (platform == null) yield break;

            PerceptionPilotDemoRunner.RepetitionsOverride = int.Parse(Opt("reps", "1"), C);
            XrInput.ScriptedInput = true;
            // Without a headset there is never a valid gaze sample, and BeginExperiment returns early on that
            // check, so nothing is ever created. The gate is relaxed for the test only.
            platform.requireValidGazeToStart = false;
            if (!platform.ExperimentStarted) platform.BeginExperiment();

            PerceptionPilotDemoRunner runner = null;
            MocapFigure figure = null;
            waited = Time.realtimeSinceStartup;
            while (runner == null && Time.realtimeSinceStartup - waited < 25f)
            {
                runner = FindFirstObjectByType<PerceptionPilotDemoRunner>();
                yield return null;
            }
            Check2("Pilot runner created", runner != null);
            if (runner == null) yield break;
            runner.developmentMode = true;

            // ── 3. representation parity: the three displays must be the same motion ────────────────
            {
                var clip = lib.Clips.FirstOrDefault(c => c.info.id != null && c.info.id.Contains("HOLD_90R"));
                if (clip == null) Fail("Parity check clip available", "HOLD_90R not in library");
                else
                {
                    var pose = new Vector3[MocapClipLibrary.JointNames.Length];
                    var samples = new Dictionary<MocapFigure.Mode, Vector3[]>();
                    foreach (var m in new[] { MocapFigure.Mode.Realistic, MocapFigure.Mode.PointLight, MocapFigure.Mode.StickFigure })
                    {
                        clip.Sample(clip.T0, pose);
                        samples[m] = (Vector3[])pose.Clone();
                    }
                    float worst = 0f;
                    var a0 = samples[MocapFigure.Mode.Realistic];
                    foreach (var kv in samples)
                        for (int j = 0; j < a0.Length; j++) worst = Mathf.Max(worst, Vector3.Distance(a0[j], kv.Value[j]));
                    Check2("Identical joint data across the three representations", worst < 1e-5f,
                           string.Format(C, "max difference {0:0.000000} m at T0", worst));
                }
            }

            var follow = FindFirstObjectByType<LeaderFollowCamera>();
            Note("LeaderFollowCamera present", follow != null ? "yes" : "NO - camera checks skipped");

            float started = Time.realtimeSinceStartup;
            while (!runner.IsRunning && Time.realtimeSinceStartup - started < 25f) yield return null;
            Check2("Session starts", runner.IsRunning, runner.IsRunning ? "" : "IsRunning never became true");
            if (!runner.IsRunning) yield break;

            // flow instrumentation
            var statesSeen = new HashSet<ExperimentState>();
            var modesSeen  = new HashSet<MocapFigure.Mode>();
            var maneuversSeen = new HashSet<ManeuverType>();
            float minDist = float.MaxValue, maxDist = 0f;
            int trialSeen = -1;
            float lastTravel = -1f, maxTravel = 0f; bool travelWentBackwards = false;
            Vector3[] frozenPose = null; float maxDrift = 0f; int frozenTrials = 0, frozenFrames = 0;
            float stateEntered = Time.realtimeSinceStartup;
            var prevState = runner.CurrentState;
            int detections = 0, directions = 0;

            while (runner.IsRunning && Time.realtimeSinceStartup - t0 < Timeout)
            {
                var st = runner.CurrentState;
                statesSeen.Add(st);
                if (st != prevState) { prevState = st; stateEntered = Time.realtimeSinceStartup; }
                float inState = Time.realtimeSinceStartup - stateEntered;

                modesSeen.Add(runner.LastMode);
                maneuversSeen.Add(runner.LastManeuver);

                // The runner creates the figure only after the "ready" press, and hides it between trials.
                if (figure == null) figure = FindFirstObjectByType<MocapFigure>(FindObjectsInactive.Include);
                if (runner.TrialsStarted != trialSeen) { trialSeen = runner.TrialsStarted; lastTravel = -1f; frozenPose = null; }

                // Compared within one trial only: every trial deliberately starts again from zero.
                if (follow != null && (st == ExperimentState.MotionPlayback || st == ExperimentState.DirectionSelection))
                {
                    float travel = follow.TravelledAlongAxis;
                    if (lastTravel >= 0f && travel < lastTravel - 1e-4f) travelWentBackwards = true;
                    lastTravel = travel; maxTravel = Mathf.Max(maxTravel, travel);
                }
                if (figure != null && Camera.main != null)
                {
                    float d = Vector3.Distance(
                        new Vector3(figure.transform.position.x, 0f, figure.transform.position.z),
                        new Vector3(Camera.main.transform.position.x, 0f, Camera.main.transform.position.z));
                    if (st == ExperimentState.MotionPlayback && d > 0.05f) { minDist = Mathf.Min(minDist, d); maxDist = Mathf.Max(maxDist, d); }
                }

                switch (st)
                {
                    case ExperimentState.MotionPlayback:
                        if (inState > 0.6f) { XrInput.ScriptDetect = true; detections++; }
                        break;
                    case ExperimentState.DirectionSelection:
                        // Detection, Freeze and DirectionSelection follow one another within a single frame, so Freeze
                        // itself is never visible here. The avatar stays frozen on screen throughout this state.
                        if (figure != null)
                        {
                            var now = VisiblePose(figure);
                            if (frozenPose == null) { frozenPose = now; frozenTrials++; }
                            else
                            {
                                frozenFrames++;
                                for (int j = 0; j < now.Length; j++) maxDrift = Mathf.Max(maxDrift, Vector3.Distance(frozenPose[j], now[j]));
                            }
                        }
                        // Answer after a short wait, so there are frozen frames to compare.
                        if (inState > 0.3f) { XrInput.ScriptDirection = DirectionFor(runner.LastManeuver); directions++; }
                        break;
                    default:
                        if (inState > 0.4f) XrInput.ScriptContinue = true;
                        break;
                }
                yield return null;
            }

            bool finished = !runner.IsRunning;
            Check2("Session runs to completion", finished,
                   finished ? string.Format(C, "{0} trials started, {1} answered, {2} missed",
                                            runner.TrialsStarted, runner.TrialsAnswered, runner.TrialsMissed)
                            : "timed out after " + Timeout + " s in state " + runner.CurrentState);

            Check2("MocapFigure created", figure != null);
            Check2("Detection accepted and avatar freezes", frozenFrames > 0 && maxDrift < 0.001f,
                   string.Format(C, "{0} trials, {1} frozen frames compared, largest joint movement {2:0.00} mm",
                                 frozenTrials, frozenFrames, maxDrift * 1000f));
            Check2("Direction selection reached", statesSeen.Contains(ExperimentState.DirectionSelection),
                   directions + " direction prompts driven");
            Check2("All three representations used", modesSeen.Count >= 3, string.Join(", ", modesSeen));
            Check2("Several conditions presented", maneuversSeen.Count >= 2, string.Join(", ", maneuversSeen));
            Check2("Trials answered", runner.TrialsAnswered > 0,
                   runner.TrialsAnswered + " answered, " + runner.TrialsMissed + " missed");

            if (follow != null)
            {
                Check2("Camera never travels backwards within a trial", !travelWentBackwards && maxTravel > 0f,
                       travelWentBackwards ? "TravelledAlongAxis decreased during a trial"
                                           : string.Format(C, "largest travel in a trial {0:0.00} m", maxTravel));
                Check2("Camera starts at the following distance (no zoom-in)", maxDist > 0f && maxDist < follow.followDistance + 0.25f,
                       string.Format(C, "farthest {0:0.00} m, configured {1:0.00} m", maxDist, follow.followDistance));
                if (maxDist > 0f)
                    Note("Following distance during playback", string.Format(C, "{0:0.00} to {1:0.00} m", minDist, maxDist));
            }
            Note("States visited", string.Join(" -> ", statesSeen));

            // ── 4. the log ───────────────────────────────────────────────────────────────────────────
            string dir = Path.Combine(Application.persistentDataPath, "PerceptionPilot");
            var csv = Directory.Exists(dir)
                ? new DirectoryInfo(dir).GetFiles("*.csv").OrderByDescending(f => f.LastWriteTime).FirstOrDefault() : null;
            if (csv == null) Fail("Trial log written", "no CSV under " + dir);
            else
            {
                var lines = File.ReadAllLines(csv.FullName);
                Check2("Trial log written", lines.Length > 1, csv.Name + ", " + (lines.Length - 1) + " data rows");
                var header = lines[0].Split(',');
                foreach (var col in new[] { "detection_rt_s", "detection_rel_onset_ms", "direction_rt_s",
                                            "trial_outcome", "camera_travel_m", "step_height_m" })
                    Check2("Log column " + col, header.Contains(col));
                int cols = header.Length;
                bool widthOk = lines.Skip(1).All(l => CsvFieldCount(l) == cols);
                Check2("Every log row has the full column count", widthOk, cols + " columns");
                Fail("Log records BOTH trajectory-onset definitions and raw trajectory",
                     "not implemented yet: the log carries one T0 only, and no raw pelvis trajectory");
            }

            // ── 5. environment and interface ─────────────────────────────────────────────────────────
            Check2("Open-space environment active", OpenSpaceEnvironment.Active,
                   OpenSpaceEnvironment.Active ? "ground present and pinned" : "not built");
            if (OpenSpaceEnvironment.Ground != null)
            {
                var g = OpenSpaceEnvironment.Ground.position;
                Check2("Floor stationary at the world origin", g.sqrMagnitude < 1e-4f, "ground at " + g.ToString("F3"));
            }

            // ── 6. what this harness cannot decide ───────────────────────────────────────────────────
            Manual("Walking looks natural", "gait, foot contact and turning quality can only be judged by eye in the headset");
            Manual("Head-orientation cue is perceptible", "measured at 13 arcmin typical, 40 arcmin peak at 2 m; perceptibility is an empirical question");
            Manual("Point-light and skeleton legibility in VR", "contrast and dot size on the headset panel, not in an editor render");
            Manual("Camera motion is comfortable", "forward translation without nausea");
            Manual("Controller feel and thumbstick reliability", "scripted input exercises the code path, not the hardware");
            Manual("Gaze-contingent RP simulation", "needs a headset with eye tracking; not exercised here");
            Manual("Quest 3 standalone performance", "frame rate and thermals");
            XrInput.ScriptedInput = false;
        }

        /// <summary>World positions of everything that shows the pose: the figure's joints (point-light and stick figure
        /// are drawn from them) and, for the realistic avatar, the bones of the character itself.</summary>
        static Vector3[] VisiblePose(MocapFigure figure)
        {
            var p = figure.Joints.Select(j => j.position).ToList();
            var animator = figure.CurrentMode == MocapFigure.Mode.Realistic && figure.Avatar
                ? figure.Avatar.GetComponentInChildren<Animator>() : null;
            if (animator && animator.isHuman)
                for (int b = 0; b < (int)HumanBodyBones.LastBone; b++)
                {
                    var bone = animator.GetBoneTransform((HumanBodyBones)b);
                    if (bone) p.Add(bone.position);
                }
            return p.ToArray();
        }

        /// <summary>Fields in one CSV row; commas inside quotes (t0_method has one) do not separate fields.</summary>
        static int CsvFieldCount(string line)
        {
            int n = 1; bool quoted = false;
            foreach (char ch in line) { if (ch == '"') quoted = !quoted; else if (ch == ',' && !quoted) n++; }
            return n;
        }

        static ResponseDirection DirectionFor(ManeuverType m)
        {
            string s = m.ToString();
            if (s.Contains("Left")) return ResponseDirection.Left;
            if (s.Contains("Right")) return ResponseDirection.Right;
            if (s.Contains("Up")) return ResponseDirection.Up;
            if (s.Contains("Down")) return ResponseDirection.Down;
            return ResponseDirection.Left;
        }

        void WriteReport()
        {
            var sb = new StringBuilder();
            int pass = checks.Count(c => c.pass == true), fail = checks.Count(c => c.pass == false);
            sb.AppendLine("# Walking study - automated Play Mode self-test");
            sb.AppendLine();
            sb.AppendLine("Run " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  |  Unity " + Application.unityVersion);
            sb.AppendLine();
            sb.AppendLine("**" + pass + " passed, " + fail + " failed.** Items marked NEEDS HEADSET are outside what");
            sb.AppendLine("automated testing can establish and must be judged on the Quest.");
            sb.AppendLine();
            sb.AppendLine("## Automated checks");
            sb.AppendLine();
            sb.AppendLine("| result | check | detail |");
            sb.AppendLine("|---|---|---|");
            foreach (var c in checks.Where(c => c.kind == Kind.Automated))
                sb.AppendLine("| " + (c.pass == true ? "PASS" : "**FAIL**") + " | " + c.name + " | " + c.detail + " |");
            sb.AppendLine();
            sb.AppendLine("## Requires the headset");
            sb.AppendLine();
            foreach (var c in checks.Where(c => c.kind == Kind.NeedsHeadset))
                sb.AppendLine("- **" + c.name + "** - " + c.detail);
            sb.AppendLine();
            sb.AppendLine("## Observations");
            sb.AppendLine();
            foreach (var c in checks.Where(c => c.kind == Kind.Info))
                sb.AppendLine("- " + c.name + ": " + c.detail);
            Directory.CreateDirectory("IntegrationEvidence");
            File.WriteAllText(ReportPath, sb.ToString());
            Debug.Log("[SelfTest] " + pass + " passed, " + fail + " failed -> " + ReportPath);
        }
    }
}

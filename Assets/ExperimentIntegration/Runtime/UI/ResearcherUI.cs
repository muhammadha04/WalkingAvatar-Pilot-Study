using System;
using System.Collections.Generic;
using PerceptionPilot;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace WalkingEyeExperiment.UI
{
    /// <summary>The researcher interface: a fixed sidebar and one screen at a time.
    ///
    /// Built entirely in code against <see cref="DesignSystem"/> so the same builder serves the desktop canvas and
    /// the headset canvas, and so a screen can be rendered and inspected outside Play Mode. Layout uses a top-left
    /// origin with y growing downward, so the code reads in the same order as the screen.</summary>
    public sealed class ResearcherUI : MonoBehaviour
    {
        public enum Screen { Overview, Experiment, Environment, MotionInspector, EyeTracking, Results }

        public const float DesignWidth = 1280f, DesignHeight = 900f, SidebarWidth = 230f;
        const float Pad = 28f;
        static float ContentX => SidebarWidth + Pad;
        static float ContentW => DesignWidth - SidebarWidth - Pad * 2f;

        public StudyConfig Config = new StudyConfig();
        public Screen Current { get; private set; } = Screen.Overview;

        /// <summary>Hooks the host fills in. Null means "not available here", and the control shows as disabled.</summary>
        public Func<MotionValidation.Report> GetMotionReport;
        public Func<bool> HeadsetConnected, ControllersConnected, GazeConnected;
        public Func<string> LastSessionSummary;
        public Action StartPractice, StartSession, OpenMotionInspector;

        RectTransform root, content;
        readonly List<UiControl> navItems = new List<UiControl>();
        readonly List<UiControl> focusables = new List<UiControl>();
        int focusIndex;

        public static ResearcherUI Create(Transform canvasRoot, StudyConfig config = null)
        {
            var go = new GameObject("Researcher UI", typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(canvasRoot, false);
            rt.anchorMin = rt.anchorMax = new Vector2(.5f, .5f);
            rt.pivot = new Vector2(.5f, .5f);
            rt.sizeDelta = new Vector2(DesignWidth, DesignHeight);
            rt.anchoredPosition = Vector2.zero;
            var ui = go.AddComponent<ResearcherUI>();
            if (config != null) ui.Config = config;
            ui.root = rt;
            ui.Build();
            return ui;
        }

        void Build()
        {
            var bg = DesignSystem.Box(root, "App background", DesignSystem.AppBackground, 0);
            DesignSystem.Stretch(bg.rectTransform);
            BuildSidebar();
            content = DesignSystem.Rect(root, "Content");
            DesignSystem.Place(content, 0f, 0f, DesignWidth, DesignHeight);
            Show(Current);
        }

        // ── sidebar ───────────────────────────────────────────────────────────────
        void BuildSidebar()
        {
            var bar = DesignSystem.Box(root, "Sidebar", DesignSystem.Panel, 0);
            DesignSystem.Place(bar.rectTransform, 0f, 0f, SidebarWidth, DesignHeight);
            var edge = DesignSystem.Box(bar.transform, "Edge", DesignSystem.Border, 0);
            DesignSystem.Place(edge.rectTransform, SidebarWidth - 1f, 0f, 1f, DesignHeight);

            var mark = DesignSystem.Box(bar.transform, "Mark", DesignSystem.Accent, 8);
            DesignSystem.Place(mark.rectTransform, 20f, 22f, 32f, 32f);
            var name = DesignSystem.Label(bar.transform, "Product", "Motion Perception Lab", DesignSystem.Micro + 1f,
                DesignSystem.TextPrimary, TextAlignmentOptions.Left, FontWeight.SemiBold);
            name.enableWordWrapping = false;
            DesignSystem.Place(name.rectTransform, 62f, 24f, SidebarWidth - 72f, 18f);
            var sub = DesignSystem.Label(bar.transform, "Subtitle", "VR experimental platform", DesignSystem.Micro, DesignSystem.TextSecondary);
            sub.enableWordWrapping = false;
            DesignSystem.Place(sub.rectTransform, 62f, 41f, SidebarWidth - 72f, 16f);

            var rule = DesignSystem.Box(bar.transform, "Rule", DesignSystem.Border, 0);
            DesignSystem.Place(rule.rectTransform, 20f, 74f, SidebarWidth - 40f, 1f);

            var section = DesignSystem.Label(bar.transform, "Section", "WORKSPACE", DesignSystem.Micro, DesignSystem.TextSecondary);
            section.characterSpacing = 6f;
            DesignSystem.Place(section.rectTransform, 22f, 92f, 160f, 16f);

            float y = 118f;
            foreach (Screen s in Enum.GetValues(typeof(Screen)))
            {
                var screen = s;
                var item = DesignSystem.Box(bar.transform, "Nav " + s, Color.clear, 8);
                DesignSystem.Place(item.rectTransform, 12f, y, SidebarWidth - 24f, 38f);
                var text = DesignSystem.Label(item.transform, "Text", NameOf(s), DesignSystem.Small, DesignSystem.TextSecondary);
                DesignSystem.Place(text.rectTransform, 14f, 10f, SidebarWidth - 50f, 20f);
                var ctl = UiControl.Attach(item, text, UiControl.Kind.NavItem, () => Show(screen));
                ctl.Selected = s == Current;
                navItems.Add(ctl);
                y += 42f;
            }
        }

        static string NameOf(Screen s)
        {
            switch (s)
            {
                case Screen.Environment: return "Environment";
                case Screen.MotionInspector: return "Motion inspector";
                case Screen.EyeTracking: return "Eye tracking";
                default: return s.ToString();
            }
        }

        // ── screens ───────────────────────────────────────────────────────────────
        public void Show(Screen screen)
        {
            Current = screen;
            for (int i = 0; i < navItems.Count; i++) navItems[i].Selected = (Screen)i == screen;
            if (content == null) return;
            for (int i = content.childCount - 1; i >= 0; i--) DestroyNow(content.GetChild(i).gameObject);
            focusables.Clear(); focusIndex = 0;

            switch (screen)
            {
                case Screen.Overview: BuildOverview(); break;
                case Screen.Experiment: BuildExperiment(); break;
                case Screen.Environment: BuildEnvironment(); break;
                case Screen.MotionInspector: BuildMotionInspector(); break;
                case Screen.EyeTracking: BuildEyeTracking(); break;
                case Screen.Results: BuildResults(); break;
            }
            if (focusables.Count > 0) focusables[0].Focused = true;
        }

        static void DestroyNow(GameObject go)
        { if (Application.isPlaying) Destroy(go); else DestroyImmediate(go); }

        void Heading(string title, string subtitle)
        {
            var t = DesignSystem.Label(content, "Title", title, DesignSystem.Display, DesignSystem.TextPrimary,
                TextAlignmentOptions.TopLeft, FontWeight.SemiBold);
            DesignSystem.Place(t.rectTransform, ContentX, 30f, ContentW, 42f);
            var s = DesignSystem.Label(content, "Subtitle", subtitle, DesignSystem.Small, DesignSystem.TextSecondary);
            DesignSystem.Place(s.rectTransform, ContentX, 74f, ContentW, 20f);
        }

        RectTransform CardAt(float y, float h, string name, string heading)
        {
            var card = DesignSystem.Card(content, name);
            DesignSystem.Place(card, ContentX, y, ContentW, h);
            if (!string.IsNullOrEmpty(heading))
            {
                var t = DesignSystem.Label(card, "Heading", heading, DesignSystem.Title, DesignSystem.TextPrimary,
                    TextAlignmentOptions.Left, FontWeight.SemiBold);
                DesignSystem.Place(t.rectTransform, DesignSystem.CardPadding, 16f, ContentW - 60f, 28f);
            }
            return card;
        }

        /// <summary>One "label — value" line with a coloured status dot.</summary>
        void StatusRow(RectTransform card, float y, string label, string value, Color tint)
        {
            var dot = DesignSystem.Box(card, "Dot " + label, tint, 5);
            DesignSystem.Place(dot.rectTransform, DesignSystem.CardPadding, y + 7f, 10f, 10f);
            var l = DesignSystem.Label(card, "L " + label, label, DesignSystem.Body, DesignSystem.TextSecondary);
            DesignSystem.Place(l.rectTransform, DesignSystem.CardPadding + 22f, y, 240f, 22f);
            var v = DesignSystem.Label(card, "V " + label, value, DesignSystem.Body, DesignSystem.TextPrimary,
                TextAlignmentOptions.Right, FontWeight.Medium);
            DesignSystem.Place(v.rectTransform, ContentW - 280f - DesignSystem.CardPadding, y, 280f, 22f);
        }

        void Field(RectTransform card, float x, float y, float w, string label, string value)
        {
            var l = DesignSystem.Label(card, "L " + label, label, DesignSystem.Small, DesignSystem.TextSecondary);
            DesignSystem.Place(l.rectTransform, x, y, w, 18f);
            var box = DesignSystem.Box(card, "F " + label, DesignSystem.Panel, 8);
            DesignSystem.Place(box.rectTransform, x, y + 22f, w, DesignSystem.FieldHeight);
            var outline = box.gameObject.AddComponent<Outline>();
            outline.effectColor = DesignSystem.Border; outline.effectDistance = new Vector2(1f, -1f);
            var v = DesignSystem.Label(box.transform, "V", value, DesignSystem.Body, DesignSystem.TextPrimary);
            DesignSystem.Place(v.rectTransform, 12f, 10f, w - 24f, 22f);
            focusables.Add(UiControl.Attach(box, v, UiControl.Kind.Secondary, null));
        }

        UiControl Chip(RectTransform parent, float x, float y, float w, float h, string text, bool selected, Action onClick)
        {
            var box = DesignSystem.Box(parent, "Chip " + text, DesignSystem.Panel, 8);
            DesignSystem.Place(box.rectTransform, x, y, w, h);
            var outline = box.gameObject.AddComponent<Outline>();
            outline.effectColor = DesignSystem.Border; outline.effectDistance = new Vector2(1f, -1f);
            var t = DesignSystem.Label(box.transform, "T", text, DesignSystem.Small, DesignSystem.TextPrimary, TextAlignmentOptions.Center);
            DesignSystem.Stretch(t.rectTransform, 6f);
            var c = UiControl.Attach(box, t, UiControl.Kind.Chip, onClick);
            c.Selected = selected;
            focusables.Add(c);
            return c;
        }

        UiControl Button(Transform parent, float x, float y, float w, float h, string text, bool primary, Action onClick, bool enabled = true)
        {
            var box = DesignSystem.Box(parent, "Btn " + text, primary ? DesignSystem.Accent : DesignSystem.Panel, 8);
            DesignSystem.Place(box.rectTransform, x, y, w, h);
            if (!primary)
            {
                var outline = box.gameObject.AddComponent<Outline>();
                outline.effectColor = DesignSystem.Border; outline.effectDistance = new Vector2(1f, -1f);
            }
            var t = DesignSystem.Label(box.transform, "T", text, DesignSystem.Body,
                primary ? DesignSystem.Panel : DesignSystem.TextPrimary, TextAlignmentOptions.Center, FontWeight.Medium);
            DesignSystem.Stretch(t.rectTransform, 6f);
            var c = UiControl.Attach(box, t, primary ? UiControl.Kind.Primary : UiControl.Kind.Secondary, onClick);
            c.Interactable = enabled;
            focusables.Add(c);
            return c;
        }

        // ── Overview ──────────────────────────────────────────────────────────────
        void BuildOverview()
        {
            Heading("Overview", "Readiness of the experimental application");
            var report = GetMotionReport != null ? GetMotionReport() : null;
            bool motionOk = report != null && report.FormalSessionAllowed;

            var card = CardAt(110f, 230f, "Readiness", "Application readiness");
            float y = 58f;
            bool headset = HeadsetConnected != null && HeadsetConnected();
            bool pads = ControllersConnected != null && ControllersConnected();
            bool gaze = GazeConnected != null && GazeConnected();
            StatusRow(card, y, "Headset", headset ? "Connected" : "Not detected — desktop mode",
                headset ? DesignSystem.Success : DesignSystem.Warning); y += 34f;
            StatusRow(card, y, "Controllers", pads ? "Tracked" : "Not tracked — keyboard input",
                pads ? DesignSystem.Success : DesignSystem.Warning); y += 34f;
            StatusRow(card, y, "Eye tracking", gaze ? "Pupil Labs connected" : "Not connected",
                gaze ? DesignSystem.Success : DesignSystem.Warning); y += 34f;
            StatusRow(card, y, "Motion library",
                report == null ? "Not loaded" : report.ShortSummary(),
                motionOk ? DesignSystem.Success : DesignSystem.Warning); y += 34f;
            StatusRow(card, y, "Recording", Config.GazeRecording ? "Gaze and trials" : "Trials only", DesignSystem.Success);

            var last = CardAt(360f, 110f, "Last session", "Most recent session");
            var text = DesignSystem.Label(last, "Body",
                LastSessionSummary != null ? LastSessionSummary() : "No session recorded yet.",
                DesignSystem.Body, DesignSystem.TextSecondary);
            DesignSystem.Place(text.rectTransform, DesignSystem.CardPadding, 56f, ContentW - DesignSystem.CardPadding * 2f, 40f);

            if (!motionOk)
            {
                var warn = CardAt(486f, 86f, "Placeholder notice", null);
                var strip = DesignSystem.Box(warn, "Strip", DesignSystem.Warning, 0);
                DesignSystem.Place(strip.rectTransform, 0f, 0f, 4f, 86f);
                var w = DesignSystem.Label(warn, "Text",
                    "This build is running on placeholder motion. Formal participant sessions are blocked; development mode records every row as unvalidated.",
                    DesignSystem.Small, DesignSystem.TextSecondary);
                DesignSystem.Place(w.rectTransform, 22f, 22f, ContentW - 60f, 48f);
            }
        }

        // ── Experiment setup ──────────────────────────────────────────────────────
        void BuildExperiment()
        {
            Heading("Experiment setup", "Walking motion anticipation");

            var who = CardAt(110f, 136f, "Participant", "Participant");
            float colW = (ContentW - DesignSystem.CardPadding * 2f - 16f) / 2f;
            Field(who, DesignSystem.CardPadding, 52f, colW, "Participant ID", Config.ParticipantId);
            Field(who, DesignSystem.CardPadding + colW + 16f, 52f, colW, "Session", Config.SessionId);

            var reps = CardAt(262f, 120f, "Representations", "Avatar representations");
            float cw = (ContentW - DesignSystem.CardPadding * 2f - 20f) / 3f;
            int i = 0;
            foreach (MocapFigure.Mode m in new[] { MocapFigure.Mode.Realistic, MocapFigure.Mode.StickFigure, MocapFigure.Mode.PointLight })
            {
                var mode = m;
                Chip(reps, DesignSystem.CardPadding + i * (cw + 10f), 54f, cw, 46f,
                    mode == MocapFigure.Mode.StickFigure ? "Skeleton" : mode == MocapFigure.Mode.PointLight ? "Point-light" : "Realistic",
                    Config.Representations.Contains(mode),
                    () => { if (!Config.Representations.Remove(mode)) Config.Representations.Add(mode); Show(Screen.Experiment); });
                i++;
            }

            var cond = CardAt(398f, 182f, "Conditions", "Movement conditions");
            string[] names = { "← 30°", "← 60°", "← 90°", "→ 30°", "→ 60°", "→ 90°", "↑ Step up", "↓ Step down" };
            var all = PerceptionPilotDemoRunner.DetectionConditions;
            float ccw = (ContentW - DesignSystem.CardPadding * 2f - 20f) / 3f;
            for (int k = 0; k < all.Length; k++)
            {
                var m = all[k];
                Chip(cond, DesignSystem.CardPadding + (k % 3) * (ccw + 10f), 54f + (k / 3) * 40f, ccw, 34f,
                    names[k], Config.Conditions.Contains(m),
                    () => { if (!Config.Conditions.Remove(m)) Config.Conditions.Add(m); Show(Screen.Experiment); });
            }

            var sum = CardAt(596f, 150f, "Summary", "Session summary");
            StatusRow(sum, 52f, "Repetitions", Config.Repetitions.ToString(), DesignSystem.Accent);
            StatusRow(sum, 82f, "Following distance", Config.FollowDistance.ToString("0.0") + " m", DesignSystem.Accent);
            StatusRow(sum, 112f, "Total trials", Config.TotalTrials.ToString(), DesignSystem.Accent);

            var report = GetMotionReport != null ? GetMotionReport() : null;
            bool canRunFormal = report != null && report.FormalSessionAllowed;
            float bw = (ContentW - 16f) / 2f;
            Button(content, ContentX, 762f, bw, 48f, "Practice", false, () => StartPractice?.Invoke());
            Button(content, ContentX + bw + 16f, 762f, bw, 48f,
                canRunFormal ? "Start session" : "Start session (development)", true,
                () => StartSession?.Invoke(), canRunFormal || Config.DevelopmentMode);
        }

        /// <summary>
        /// The participant's surroundings. Every setting here applies identically to all three representations:
        /// the environment is held constant so that what differs between conditions is only how the walker is drawn.
        /// </summary>
        void BuildEnvironment()
        {
            Heading("Environment", "What the participant sees around the walker");

            var pick = CardAt(110f, 120f, "Scene", "Scene");
            float pw = (ContentW - DesignSystem.CardPadding * 2f - 10f) / 2f;
            Chip(pick, DesignSystem.CardPadding, 54f, pw, 46f, "Open space",
                Config.Environment == SceneEnvironment.OpenSpace,
                () => { Config.Environment = SceneEnvironment.OpenSpace; Config.ApplyEnvironment(); Show(Screen.Environment); });
            Chip(pick, DesignSystem.CardPadding + pw + 10f, 54f, pw, 46f, "Corridor",
                Config.Environment == SceneEnvironment.Corridor,
                () => { Config.Environment = SceneEnvironment.Corridor; Config.ApplyEnvironment(); Show(Screen.Environment); });

            var floor = CardAt(246f, 190f, "Floor", "Floor");
            float cw = (ContentW - DesignSystem.CardPadding * 2f - 20f) / 3f;
            float[] sizes = { 0.5f, 1.0f, 2.0f };
            string[] sizeNames = { "0.5 m tiles", "1 m tiles", "2 m tiles" };
            for (int k = 0; k < 3; k++)
            {
                float v = sizes[k];
                Chip(floor, DesignSystem.CardPadding + k * (cw + 10f), 54f, cw, 40f, sizeNames[k],
                    Mathf.Approximately(Config.TileSizeMeters, v),
                    () => { Config.TileSizeMeters = v; Config.ApplyEnvironment(); Show(Screen.Environment); });
            }
            float[] contrasts = { 0.14f, 0.26f, 0.45f };
            string[] contrastNames = { "Faint lines", "Medium lines", "Strong lines" };
            for (int k = 0; k < 3; k++)
            {
                float v = contrasts[k];
                Chip(floor, DesignSystem.CardPadding + k * (cw + 10f), 102f, cw, 40f, contrastNames[k],
                    Mathf.Approximately(Config.TileContrast, v),
                    () => { Config.TileContrast = v; Config.ApplyEnvironment(); Show(Screen.Environment); });
            }
            float[] brights = { 0.52f, 0.655f, 0.78f };
            string[] brightNames = { "Darker floor", "Neutral floor", "Lighter floor" };
            for (int k = 0; k < 3; k++)
            {
                float v = brights[k];
                Chip(floor, DesignSystem.CardPadding + k * (cw + 10f), 150f, cw, 40f, brightNames[k],
                    Mathf.Approximately(Config.FloorBrightness, v),
                    () => { Config.FloorBrightness = v; Config.ApplyEnvironment(); Show(Screen.Environment); });
            }

            var light = CardAt(452f, 150f, "Lighting", "Lighting and sky");
            float[] lights = { 0.6f, 0.85f, 1.15f };
            string[] lightNames = { "Dim", "Normal", "Bright" };
            for (int k = 0; k < 3; k++)
            {
                float v = lights[k];
                Chip(light, DesignSystem.CardPadding + k * (cw + 10f), 54f, cw, 40f, lightNames[k],
                    Mathf.Approximately(Config.LightIntensity, v),
                    () => { Config.LightIntensity = v; Config.ApplyEnvironment(); Show(Screen.Environment); });
            }
            Chip(light, DesignSystem.CardPadding, 102f, cw, 40f, "Gradient sky",
                Config.SkyboxResource == "Environment/OpenSky",
                () => { Config.SkyboxResource = "Environment/OpenSky"; Config.ApplyEnvironment(); Show(Screen.Environment); });
            Chip(light, DesignSystem.CardPadding + cw + 10f, 102f, cw, 40f, "Flat sky",
                string.IsNullOrEmpty(Config.SkyboxResource),
                () => { Config.SkyboxResource = ""; Config.ApplyEnvironment(); Show(Screen.Environment); });

            var note = CardAt(618f, 150f, "Notes", "Constraints");
            StatusRow(note, 52f, "Floor position", "Fixed in world coordinates", DesignSystem.Success);
            StatusRow(note, 82f, "Body shadow", Config.CastBodyShadow ? "ON - leaks shape into point-light" : "Off",
                Config.CastBodyShadow ? DesignSystem.Error : DesignSystem.Success);
            StatusRow(note, 112f, "Applies to", "All three representations identically", DesignSystem.Success);
        }

        // ── the remaining screens ────────────────────────────────────────────────
        void BuildMotionInspector()
        {
            Heading("Motion inspector", "Inspect and validate individual clips");
            var card = CardAt(110f, 150f, "Selection", "Clip");
            StatusRow(card, 52f, "Library", MocapClipLibrary.Folder, DesignSystem.Accent);
            var report = GetMotionReport != null ? GetMotionReport() : null;
            StatusRow(card, 86f, "Validation", report == null ? "Not loaded" : report.ShortSummary(),
                report != null && report.FormalSessionAllowed ? DesignSystem.Success : DesignSystem.Warning);
            Button(content, ContentX, 280f, 220f, 46f, "Open inspector", true, () => OpenMotionInspector?.Invoke(),
                OpenMotionInspector != null);
        }

        void BuildEyeTracking()
        {
            Heading("Eye tracking", "Pupil Labs Neon");
            var card = CardAt(110f, 190f, "Gaze", "Connection");
            bool gaze = GazeConnected != null && GazeConnected();
            StatusRow(card, 52f, "Device", gaze ? "Connected" : "Not connected",
                gaze ? DesignSystem.Success : DesignSystem.Warning);
            StatusRow(card, 86f, "Gaze recording", Config.GazeRecording ? "On" : "Off",
                Config.GazeRecording ? DesignSystem.Success : DesignSystem.TextSecondary);
            StatusRow(card, 120f, "Simulated field loss", Config.SimulatedFieldLoss ? Config.FieldOfViewDeg + "°" : "Off",
                DesignSystem.Accent);
        }

        void BuildResults()
        {
            Heading("Results", "Completed sessions and exports");
            var card = CardAt(110f, 130f, "Sessions", "Recorded sessions");
            var text = DesignSystem.Label(card, "Body",
                LastSessionSummary != null ? LastSessionSummary() : "No sessions recorded yet.",
                DesignSystem.Body, DesignSystem.TextSecondary);
            DesignSystem.Place(text.rectTransform, DesignSystem.CardPadding, 56f, ContentW - DesignSystem.CardPadding * 2f, 48f);
        }

        // ── keyboard / laser focus ───────────────────────────────────────────────
        public void MoveFocus(int by)
        {
            if (focusables.Count == 0) return;
            focusables[focusIndex].Focused = false;
            focusIndex = (focusIndex + by % focusables.Count + focusables.Count) % focusables.Count;
            focusables[focusIndex].Focused = true;
        }

        public void ActivateFocused()
        { if (focusables.Count > 0) focusables[focusIndex].Activate(); }
    }
}

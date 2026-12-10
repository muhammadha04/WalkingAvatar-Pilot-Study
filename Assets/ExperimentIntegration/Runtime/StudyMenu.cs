using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace WalkingEyeExperiment
{
    /// <summary>
    /// The experiment's start flow. Four steps, one decision each, in the order the session actually needs them:
    ///
    ///   1  Environment   virtual room, or passthrough in the participant's own room
    ///   2  Floor         only for passthrough: detect the floor, check it, confirm it
    ///   3  Session       participant, representation, simulated field loss, field size, eye tracking
    ///   4  Ready         shows the motion library that will be used, then starts
    ///
    /// One focus ring and one activate button, rather than a legend of lettered shortcuts: move the focus with the
    /// thumbstick or the arrow keys, change a value with left/right, activate with the trigger or Return, go back
    /// with the left stick click or Escape.
    /// </summary>
    public sealed class StudyMenu : MonoBehaviour
    {
        public enum Step { Environment, Floor, Session, Ready }

        public Step CurrentStep { get; private set; } = Step.Environment;
        public bool Passthrough { get; private set; }

        public Func<int> GetParticipant; public Action<int> SetParticipant;
        public Func<bool> GetSimulation; public Action<bool> SetSimulation;
        public Func<int> GetFieldOfView; public Action<int> SetFieldOfView;
        public Func<string> GetGaze; public Action CycleGaze;
        public Func<string> GetAppearance; public Action CycleAppearance;
        public Action<bool> ApplyEnvironment;         // true = passthrough over the real room
        public Action OpenFloorSetup;                 // hands over to the room setup screen
        public Func<bool> FloorConfirmed;
        public Func<string> FloorSummary;
        public Action StartSession;
        public Action OpenInspector;

        sealed class Row
        {
            public string Label;
            public Func<string> Value;
            public Action<int> Adjust;                 // -1 / +1
            public Action Activate;
            public bool IsAction, Disabled;
            public RectTransform Rect; public Image Highlight, Stripe;
            public TextMeshProUGUI LabelText, ValueText;
        }

        /// <summary>Shown in the corner of the menu. If the headset does not show this exact stamp, it is running an
        /// older build and no amount of fixing here will change what you see.</summary>
        public const string BuildStamp = "build 16:31  ·  menu hides on start";

        const float W = 760f, Inner = 672f, RowHeight = 58f;

        Canvas canvas;
        Transform page;
        readonly List<Row> rows = new List<Row>();
        int focus;
        TextMeshProUGUI stepText, titleText, helpText, noteText, inputText;
        StudyUi.Card virtualCard, passthroughCard;
        int environmentChoice;                        // 0 = virtual, 1 = passthrough
        int lastPointedRow = -1, lastPointedCard = -1;

        public static StudyMenu Create(Transform head, Camera camera)
        {
            var go = new GameObject("Study Menu");
            var menu = go.AddComponent<StudyMenu>();
            menu.canvas = StudyUi.Screen("Study Menu Screen", head, camera, 1.15f, -.05f, 500);
            menu.Build();
            return menu;
        }

        public void SetVisible(bool visible) { if (canvas) canvas.gameObject.SetActive(visible); }

        void OnDestroy() { if (canvas) Destroy(canvas.gameObject); }

        // ── frame ─────────────────────────────────────────────────────────────────
        void Build()
        {
            var root = canvas.transform;
            StudyUi.Box(root, "Backdrop", Vector2.zero, new Vector2(W, 640), StudyUi.Backdrop, 16);
            stepText = StudyUi.Label(root, "Step", new Vector2(-Inner * .5f + 120, 272), new Vector2(240, 22), "",
                StudyUi.Micro, StudyUi.Faint, TextAlignmentOptions.Left, FontWeight.Medium);
            stepText.characterSpacing = 8f;
            titleText = StudyUi.Label(root, "Title", new Vector2(-Inner * .5f + 200, 236), new Vector2(400, 44), "",
                StudyUi.Display, StudyUi.Text, TextAlignmentOptions.Left, FontWeight.Medium);
            StudyUi.Divider(root, 204, Inner);
            noteText = StudyUi.Label(root, "Note", new Vector2(0, -238), new Vector2(Inner, 44), "",
                StudyUi.Small, StudyUi.Muted, TextAlignmentOptions.Center);
            helpText = StudyUi.Label(root, "Help", new Vector2(0, -288), new Vector2(Inner, 22),
                "point and press the trigger   ·   or  ↑ ↓ / stick  to move,  ← →  to change,  A / return  to select,  esc  back",
                StudyUi.Micro, StudyUi.Faint, TextAlignmentOptions.Center);
            StudyUi.Label(root, "Build stamp", new Vector2(Inner * .5f - 150, 272), new Vector2(300, 22), BuildStamp,
                StudyUi.Micro, StudyUi.Faint, TextAlignmentOptions.Right);
            inputText = StudyUi.Label(root, "Input readout", new Vector2(0, -312), new Vector2(Inner, 22), "",
                StudyUi.Micro, StudyUi.Faint, TextAlignmentOptions.Center);
            page = StudyUi.Rect(root, "Page", new Vector2(0, 0), new Vector2(Inner, 400));
            GoTo(Step.Environment);
        }

        void ClearPage()
        {
            rows.Clear(); focus = 0; virtualCard = passthroughCard = null;
            lastPointedRow = -1; lastPointedCard = -1;
            for (int i = page.childCount - 1; i >= 0; i--) Destroy(page.GetChild(i).gameObject);
        }

        Row AddRow(float y, string label, Func<string> value, Action<int> adjust = null, Action activate = null, bool isAction = false)
        {
            var row = new Row { Label = label, Value = value, Adjust = adjust, Activate = activate, IsAction = isAction };
            row.Rect = StudyUi.Rect(page, "Row " + label, new Vector2(0, y), new Vector2(Inner, RowHeight));
            row.Highlight = StudyUi.Box(row.Rect, "Highlight", Vector2.zero, new Vector2(Inner, RowHeight), Color.clear, 8);
            row.Stripe = StudyUi.Box(row.Rect, "Stripe", new Vector2(-Inner * .5f + 2, 0), new Vector2(3, RowHeight - 18), Color.clear, 2);
            row.LabelText = StudyUi.Label(row.Rect, "Label", new Vector2(-Inner * .5f + 190, 0), new Vector2(360, 36), label,
                StudyUi.Body, StudyUi.Muted, TextAlignmentOptions.Left);
            row.ValueText = StudyUi.Label(row.Rect, "Value", new Vector2(Inner * .5f - 180, 0), new Vector2(348, 36), "",
                StudyUi.Body, isAction ? StudyUi.Accent : StudyUi.Text,
                isAction ? TextAlignmentOptions.Right : TextAlignmentOptions.Right, FontWeight.Medium);
            rows.Add(row);
            return row;
        }

        // ── steps ─────────────────────────────────────────────────────────────────
        public void GoTo(Step step)
        {
            CurrentStep = step;
            ClearPage();
            switch (step)
            {
                case Step.Environment: BuildEnvironment(); break;
                case Step.Floor: BuildFloor(); break;
                case Step.Session: BuildSession(); break;
                case Step.Ready: BuildReady(); break;
            }
            Refresh();
        }

        void BuildEnvironment()
        {
            stepText.text = "STEP 1 OF 3"; titleText.text = "Environment";
            virtualCard = StudyUi.PickCard(page, new Vector2(-Inner * .25f - 6, 92), new Vector2(Inner * .5f - 12, 168),
                "Virtual room", "A rendered corridor. Lighting, background and contact shadows are identical for every participant — the controlled condition.");
            passthroughCard = StudyUi.PickCard(page, new Vector2(Inner * .25f + 6, 92), new Vector2(Inner * .5f - 12, 168),
                "Passthrough", "The walker stands in the participant's own room, on the floor the headset detects. For demonstration; lighting is not controlled.");
            AddRow(-30, "Continue", () => environmentChoice == 0 ? "virtual room" : "passthrough", null,
                ChooseEnvironment, true);
            noteText.text = "Choose where the walking figure is shown. This decides the rendering profile for the whole session.";
        }

        void BuildFloor()
        {
            stepText.text = "STEP 2 OF 3"; titleText.text = "Floor";
            AddRow(110, "Detected floor", () => FloorSummary != null ? FloorSummary() : "—");
            AddRow(48, "Check and confirm", () => "open room setup", null, () => OpenFloorSetup?.Invoke(), true);
            AddRow(-14, "Status", () => FloorConfirmed != null && FloorConfirmed() ? "confirmed" : "not confirmed yet");
            AddRow(-76, "Continue", () => FloorConfirmed != null && FloorConfirmed() ? "to session" : "confirm the floor first", null,
                () => { if (FloorConfirmed == null || FloorConfirmed()) GoTo(Step.Session); }, true);
            AddRow(-134, "Back", () => "environment", null, () => GoTo(Step.Environment), true);
            noteText.text = "Open the room setup, check that the grid lies on your real floor, and confirm it. The walker is placed on that height.";
        }

        void BuildSession()
        {
            stepText.text = "STEP 3 OF 3"; titleText.text = "Session";
            AddRow(150, "Participant", () => SeatedWalkingPlatform.FormatParticipantId(GetParticipant != null ? GetParticipant() : 1),
                d => SetParticipant?.Invoke(Mathf.Clamp((GetParticipant != null ? GetParticipant() : 1) + d, 1, 9999)));
            AddRow(92, "Representation", () => GetAppearance != null ? GetAppearance() : "—", d => CycleAppearance?.Invoke());
            AddRow(34, "Simulated field loss", () => GetSimulation != null && GetSimulation() ? "on" : "off",
                d => SetSimulation?.Invoke(!(GetSimulation != null && GetSimulation())));
            AddRow(-24, "Remaining field", () => (GetFieldOfView != null ? GetFieldOfView() : 15) + "°",
                d => SetFieldOfView?.Invoke((GetFieldOfView != null ? GetFieldOfView() : 15) == 15 ? 30 : 15));
            AddRow(-82, "Eye tracking", () => GetGaze != null ? GetGaze() : "—", d => CycleGaze?.Invoke());
            AddRow(-144, "Continue", () => "to start", null, () => GoTo(Step.Ready), true);
            noteText.text = "";
        }

        void BuildReady()
        {
            stepText.text = "READY"; titleText.text = "Start";
            var library = MocapClipLibrary.Load();
            bool stale = MocapClipLibrary.Folder == "GuideMotion" || MocapClipLibrary.Folder == "Mocap";
            var motion = AddRow(140, "Motion library", () => MocapClipLibrary.Folder + "  ·  " + library.Clips.Count + " clips");
            motion.ValueText.color = stale ? StudyUi.Warn : StudyUi.Good;
            AddRow(82, "Environment", () => Passthrough ? "passthrough" : "virtual room");
            AddRow(24, "Participant", () => SeatedWalkingPlatform.FormatParticipantId(GetParticipant != null ? GetParticipant() : 1));
            AddRow(-42, "Begin session", () => "start", null, () => StartSession?.Invoke(), true);
            AddRow(-100, "Stimulus inspector", () => "open", null, () => OpenInspector?.Invoke(), true);
            AddRow(-158, "Back", () => "session", null, () => GoTo(Step.Session), true);
            noteText.text = stale
                ? "This library is the procedural Motion Director take. Bake and activate the recorded library before collecting data."
                : "";
            noteText.color = stale ? StudyUi.Warn : StudyUi.Muted;
        }

        /// <summary>Apply the environment the participant picked and move on. Shared by the Continue row and by a
        /// click straight on one of the two cards, so pointing at "Passthrough" and pressing does the obvious thing.</summary>
        void ChooseEnvironment()
        {
            Passthrough = environmentChoice == 1;
            ApplyEnvironment?.Invoke(Passthrough);
            GoTo(Passthrough ? Step.Floor : Step.Session);
        }

        // ── pointer ───────────────────────────────────────────────────────────────
        static bool Inside(RectTransform rect, Vector3 worldPoint)
            => rect && rect.rect.Contains(rect.InverseTransformPoint(worldPoint));

        /// <summary>Hit-test a controller ray against this menu. Hovering moves the focus, so the laser and the
        /// thumbstick always agree; a press activates whatever is under the laser. Returns true when the ray meets
        /// the menu at all, so the caller can end the drawn laser there.</summary>
        public bool Pointer(Ray ray, bool pressed, out Vector3 hitPoint, out bool activated)
        {
            hitPoint = default; activated = false;
            if (!canvas || !canvas.gameObject.activeInHierarchy) return false;
            var t = canvas.transform;
            // The menu is a flat world-space canvas; accept a hit from whichever side the ray arrives.
            var plane = new Plane(t.forward, t.position);
            if (!plane.Raycast(ray, out float enter) || enter <= 0f)
            {
                plane = new Plane(-t.forward, t.position);
                if (!plane.Raycast(ray, out enter) || enter <= 0f) return false;
            }
            hitPoint = ray.GetPoint(enter);

            if (CurrentStep == Step.Environment)
            {
                int card = Inside(virtualCard?.Background.rectTransform, hitPoint) ? 0
                         : Inside(passthroughCard?.Background.rectTransform, hitPoint) ? 1 : -1;
                if (card >= 0)
                {
                    // Only on the frame the laser arrives on a card, so it cannot fight the thumbstick.
                    if (card != lastPointedCard) { lastPointedCard = card; environmentChoice = card; Refresh(); }
                    lastPointedRow = -1;
                    if (pressed) { activated = true; ChooseEnvironment(); }
                    return true;
                }
            }
            for (int i = 0; i < rows.Count; i++)
            {
                if (!Inside(rows[i].Rect, hitPoint)) continue;
                // Take the focus only when the laser moves onto a different row. Holding it over one row leaves the
                // thumbstick free to move the focus somewhere else, which is what a participant expects.
                if (i != lastPointedRow) { lastPointedRow = i; lastPointedCard = -1; if (focus != i) { focus = i; Refresh(); } }
                if (pressed) { activated = true; Activate(); }
                return true;
            }
            lastPointedRow = -1; lastPointedCard = -1;   // off every row: the next arrival counts as a move
            return true;
        }

        // ── input ─────────────────────────────────────────────────────────────────
        public void Move(int by)
        {
            if (rows.Count == 0) return;
            focus = (focus + by % rows.Count + rows.Count) % rows.Count;
            Refresh();
        }

        public void Adjust(int by)
        {
            if (CurrentStep == Step.Environment) { environmentChoice = Mathf.Clamp(environmentChoice + by, 0, 1); Refresh(); return; }
            if (rows.Count == 0) return;
            rows[focus].Adjust?.Invoke(by);
            Refresh();
        }

        public void Activate()
        {
            if (rows.Count == 0) return;
            var row = rows[focus];
            if (row.Disabled) return;
            if (row.Activate != null) row.Activate();
            else row.Adjust?.Invoke(1);
            Refresh();
        }

        public void Back()
        {
            switch (CurrentStep)
            {
                case Step.Floor: GoTo(Step.Environment); break;
                case Step.Session: GoTo(Passthrough ? Step.Floor : Step.Environment); break;
                case Step.Ready: GoTo(Step.Session); break;
            }
        }

        /// <summary>Live controller values, shown under the menu. If the focus will not move, this says whether the
        /// thumbstick is reporting anything at all, which is the difference between a dead input and a dead menu.</summary>
        public void SetInputReadout(string text) { if (inputText) inputText.text = text; }

        public int FocusIndex => focus;
        public int RowCount => rows.Count;

        public void Refresh()
        {
            if (virtualCard != null) virtualCard.SetSelected(environmentChoice == 0);
            if (passthroughCard != null) passthroughCard.SetSelected(environmentChoice == 1);
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                bool on = i == focus;
                row.Highlight.color = on ? StudyUi.Raised : Color.clear;
                row.Stripe.color = on ? StudyUi.Accent : Color.clear;
                row.LabelText.color = on ? StudyUi.Text : StudyUi.Muted;
                if (row.Value != null) row.ValueText.text = row.Value();
                if (!row.IsAction) row.ValueText.color = StudyUi.Text;
            }
        }
    }
}

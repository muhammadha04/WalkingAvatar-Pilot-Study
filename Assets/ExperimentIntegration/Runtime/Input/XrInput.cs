using UnityEngine;
using UnityEngine.XR;
using UnityEngine.InputSystem;
// Both namespaces define CommonUsages; this file needs the XR one for controller features.
using CommonUsages = UnityEngine.XR.CommonUsages;

namespace WalkingEyeExperiment
{
    /// <summary>Which inputs are live. Exactly one map is active at a time, so a menu press can never be read as a
    /// detection and a detection can never activate a menu row.</summary>
    public enum InputMap { None, Menu, Response, Diagnostics }

    /// <summary>The four answers the participant can give with the right thumbstick.</summary>
    public enum ResponseDirection { None, Left, Right, Up, Down }

    /// <summary>The one place controller input is read.
    ///
    /// This project runs on Unity's OpenXR loader with no Oculus XR plugin, so OVRInput returns false and zero
    /// silently and has never worked on the headset. InputDevices and the Input System both do work here, and are
    /// what the menu thumbstick already uses, so everything reads through them.
    ///
    /// Self-creating and ticked once per frame before anything reads it, so every consumer in a frame sees the same
    /// edges.</summary>
    [DefaultExecutionOrder(-200)]
    public sealed class XrInput : MonoBehaviour
    {
        // Response-map thresholds. A push must pass Engage, and the stick must fall back inside Release before
        // another answer is taken, so one deflection can never produce two responses.
        public const float Engage = .5f;
        public const float Release = .2f;
        /// <summary>A push is only an answer when one axis clearly dominates; this keeps a diagonal flick out.</summary>
        public const float DominanceRatio = 1.5f;

        // ── scripted input, for the automated Play Mode self-test ────────────────────────────────────────
        // When ScriptedInput is on, these replace the hardware reading for one frame each, so the test drives
        // exactly the same code path a participant's button press would. Off in every normal session.
        public static bool ScriptedInput;
        public static bool ScriptDetect, ScriptContinue;
        public static ResponseDirection ScriptDirection = ResponseDirection.None;

        static XrInput instance;
        public static XrInput I
        {
            get
            {
                if (instance) return instance;
                instance = FindFirstObjectByType<XrInput>();
                if (!instance)
                {
                    var go = new GameObject("XR Input");
                    DontDestroyOnLoad(go);
                    instance = go.AddComponent<XrInput>();
                }
                return instance;
            }
        }

        public InputMap ActiveMap { get; private set; } = InputMap.Menu;

        public void SetMap(InputMap map)
        {
            if (ActiveMap == map) return;
            ActiveMap = map;
            // Entering a map must never inherit a button that is already held: re-arm everything.
            detectArmed = false;
            directionArmed = false;
            selectArmed = false;
            Debug.Log($"[XrInput] action map -> {map}");
        }

        // ── per-frame state ───────────────────────────────────────────────────────
        public Vector2 RightStick { get; private set; }
        public Vector2 LeftStick { get; private set; }
        public bool RightTracked { get; private set; }
        public bool LeftTracked { get; private set; }

        /// <summary>A (or Space) went down this frame, in the Response map. The detection trigger.</summary>
        public bool DetectPressed { get; private set; }
        /// <summary>The direction given this frame, in the Response map. None on every other frame.</summary>
        public ResponseDirection Direction { get; private set; }
        /// <summary>Trigger, A or Return went down this frame, in the Menu map.</summary>
        public bool MenuSelect { get; private set; }
        /// <summary>B or Escape went down this frame, in the Menu map.</summary>
        public bool MenuBack { get; private set; }
        /// <summary>Any map: the raw rising edge of A, for the "press to continue" prompts.</summary>
        public bool AnyContinue { get; private set; }

        // Motion-inspector edges, live only in the Diagnostics map.
        public bool DiagSelect { get; private set; }   // trigger
        public bool DiagA { get; private set; }
        public bool DiagB { get; private set; }
        public bool DiagX { get; private set; }        // left hand primary
        public bool DiagY { get; private set; }        // left hand secondary

        bool detectArmed, directionArmed = true, selectArmed, backArmed, continueArmed;
        bool dSelArmed, dAArmed, dBArmed, dXArmed, dYArmed;
        bool aHeld, bHeld, triggerHeld;

        void Awake()
        {
            if (instance && instance != this) { Destroy(gameObject); return; }
            instance = this;
        }

        static bool Button(InputDeviceCharacteristics hand, InputFeatureUsage<bool> usage)
        {
            var d = InputDevices.GetDeviceAtXRNode(hand == InputDeviceCharacteristics.Left ? XRNode.LeftHand : XRNode.RightHand);
            return d.isValid && d.TryGetFeatureValue(usage, out bool v) && v;
        }

        static bool RightButton(InputFeatureUsage<bool> usage)
        {
            var d = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            return d.isValid && d.TryGetFeatureValue(usage, out bool v) && v;
        }

        static bool EitherTrigger()
        {
            foreach (var node in new[] { XRNode.RightHand, XRNode.LeftHand })
            {
                var d = InputDevices.GetDeviceAtXRNode(node);
                if (!d.isValid) continue;
                if (d.TryGetFeatureValue(CommonUsages.triggerButton, out bool b) && b) return true;
                if (d.TryGetFeatureValue(CommonUsages.trigger, out float a) && a > .55f) return true;
            }
            return false;
        }

        static Vector2 Stick(XRNode node)
        {
            var d = InputDevices.GetDeviceAtXRNode(node);
            return d.isValid && d.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 v) ? v : Vector2.zero;
        }

        static bool Tracked(XRNode node)
        {
            var d = InputDevices.GetDeviceAtXRNode(node);
            return d.isValid && d.TryGetFeatureValue(CommonUsages.isTracked, out bool t) && t;
        }

        void Update()
        {
            var kb = Keyboard.current;
            RightStick = Stick(XRNode.RightHand);
            LeftStick = Stick(XRNode.LeftHand);
            RightTracked = Tracked(XRNode.RightHand);
            LeftTracked = Tracked(XRNode.LeftHand);

            bool aNow = RightButton(CommonUsages.primaryButton) || (kb != null && kb.spaceKey.isPressed);
            bool bNow = RightButton(CommonUsages.secondaryButton) || (kb != null && kb.escapeKey.isPressed);
            bool trigNow = EitherTrigger() || (kb != null && kb.enterKey.isPressed);

            DetectPressed = false; Direction = ResponseDirection.None;
            MenuSelect = false; MenuBack = false; AnyContinue = false;
            DiagSelect = DiagA = DiagB = DiagX = DiagY = false;

            // A, in any map, is also the "press to continue" input for prompts.
            if (!aNow) continueArmed = true;
            else if (continueArmed) { continueArmed = false; AnyContinue = true; }

            switch (ActiveMap)
            {
                case InputMap.Response: UpdateResponse(aNow, kb); break;
                case InputMap.Menu: UpdateMenu(trigNow, bNow, aNow); break;
                case InputMap.Diagnostics: UpdateDiagnostics(trigNow, aNow, bNow); break;
            }

            aHeld = aNow; bHeld = bNow; triggerHeld = trigNow;

            if (ScriptedInput)
            {
                // One-shot, matching the edge-triggered hardware semantics: the test sets a flag, the next
                // frame consumes it. Applied after the hardware pass so a connected controller cannot fight it.
                if (ScriptDetect) { DetectPressed = true; ScriptDetect = false; }
                if (ScriptContinue) { AnyContinue = true; ScriptContinue = false; }
                if (ScriptDirection != ResponseDirection.None) { Direction = ScriptDirection; ScriptDirection = ResponseDirection.None; }
            }
        }

        /// <summary>A detects; the right thumbstick answers. No raycasting and no pointing, by design: a participant
        /// with a restricted visual field must not have to find anything on screen.</summary>
        void UpdateResponse(bool aNow, Keyboard kb)
        {
            // A must be released before it can detect again, so a held button cannot carry into the next trial.
            if (!aNow) detectArmed = true;
            else if (detectArmed) { detectArmed = false; DetectPressed = true; }

            Vector2 s = RightStick;
            float ax = Mathf.Abs(s.x), ay = Mathf.Abs(s.y);
            if (ax < Release && ay < Release) directionArmed = true;
            else if (directionArmed && (ax >= Engage || ay >= Engage))
            {
                // One axis must clearly dominate, otherwise the push was diagonal and means nothing.
                if (ax >= Engage && ax > ay * DominanceRatio)
                { directionArmed = false; Direction = s.x < 0 ? ResponseDirection.Left : ResponseDirection.Right; }
                else if (ay >= Engage && ay > ax * DominanceRatio)
                { directionArmed = false; Direction = s.y > 0 ? ResponseDirection.Up : ResponseDirection.Down; }
            }

            if (kb == null || Direction != ResponseDirection.None) return;
            if (kb.leftArrowKey.wasPressedThisFrame) Direction = ResponseDirection.Left;
            else if (kb.rightArrowKey.wasPressedThisFrame) Direction = ResponseDirection.Right;
            else if (kb.upArrowKey.wasPressedThisFrame) Direction = ResponseDirection.Up;
            else if (kb.downArrowKey.wasPressedThisFrame) Direction = ResponseDirection.Down;
        }

        static bool LeftButton(InputFeatureUsage<bool> usage)
        {
            var d = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            return d.isValid && d.TryGetFeatureValue(usage, out bool v) && v;
        }

        void UpdateDiagnostics(bool trigNow, bool aNow, bool bNow)
        {
            bool x = LeftButton(CommonUsages.primaryButton), y = LeftButton(CommonUsages.secondaryButton);
            if (!trigNow) dSelArmed = true; else if (dSelArmed) { dSelArmed = false; DiagSelect = true; }
            if (!aNow) dAArmed = true; else if (dAArmed) { dAArmed = false; DiagA = true; }
            if (!bNow) dBArmed = true; else if (dBArmed) { dBArmed = false; DiagB = true; }
            if (!x) dXArmed = true; else if (dXArmed) { dXArmed = false; DiagX = true; }
            if (!y) dYArmed = true; else if (dYArmed) { dYArmed = false; DiagY = true; }
        }

        void UpdateMenu(bool trigNow, bool bNow, bool aNow)
        {
            bool select = trigNow || aNow;
            if (!select) selectArmed = true;
            else if (selectArmed) { selectArmed = false; MenuSelect = true; }
            if (!bNow) backArmed = true;
            else if (backArmed) { backArmed = false; MenuBack = true; }
        }

        /// <summary>One line of live values for the on-screen readout, so a dead input is visible rather than guessed at.</summary>
        public string Readout()
            => $"map {ActiveMap}   R stick {RightStick.x:+0.00;-0.00} {RightStick.y:+0.00;-0.00}   " +
               $"tracked R{(RightTracked ? 1 : 0)} L{(LeftTracked ? 1 : 0)}   A{(aHeld ? 1 : 0)} B{(bHeld ? 1 : 0)} trig{(triggerHeld ? 1 : 0)}";
    }
}

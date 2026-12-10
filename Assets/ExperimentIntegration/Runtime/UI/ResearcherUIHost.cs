using System.Linq;
using PerceptionPilot;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using UnityEngine.XR;

namespace WalkingEyeExperiment.UI
{
    /// <summary>Puts the researcher interface on screen and feeds it input.
    ///
    /// One interface, two presentations. Without a headset it is a full-screen canvas driven by mouse and keyboard,
    /// which is what makes the application usable in Play Mode. With a headset it is a world-space panel at a
    /// comfortable distance, driven by the controller laser and the thumbstick. Both share one StudyConfig, so
    /// what a researcher sets at the desk is what runs in the headset.</summary>
    [DisallowMultipleComponent]
    public sealed class ResearcherUIHost : MonoBehaviour
    {
        public ResearcherUI UI { get; private set; }
        public StudyConfig Config { get; private set; }
        Canvas canvas;
        StudyPointer pointer;
        bool inVr;
        bool axisLatched;

        public static ResearcherUIHost Create(Transform head, Camera camera, StudyConfig config)
        {
            var go = new GameObject("Researcher UI Host");
            var host = go.AddComponent<ResearcherUIHost>();
            host.Config = config ?? new StudyConfig();
            host.inVr = XRSettings.isDeviceActive;
            host.BuildCanvas(head, camera);
            host.UI = ResearcherUI.Create(host.canvas.transform, host.Config);
            host.EnsureEventSystem();
            if (host.inVr) host.pointer = StudyPointer.Create(null, head ? head : camera ? camera.transform : null);
            XrInput.I.SetMap(InputMap.Menu);
            return host;
        }

        void BuildCanvas(Transform head, Camera camera)
        {
            var go = new GameObject("Researcher Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas = go.GetComponent<Canvas>();
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(ResearcherUI.DesignWidth, ResearcherUI.DesignHeight);
            scaler.matchWidthOrHeight = .5f;

            if (inVr)
            {
                // A comfortable, stable panel: parented to the head so it does not drift, 1.4 m away, scaled so the
                // 1280-unit design is about a metre wide — large targets, readable text.
                canvas.renderMode = RenderMode.WorldSpace;
                canvas.worldCamera = camera;
                var rt = (RectTransform)go.transform;
                rt.SetParent(head, false);
                rt.sizeDelta = new Vector2(ResearcherUI.DesignWidth, ResearcherUI.DesignHeight);
                rt.localPosition = new Vector3(0f, 0f, 1.4f);
                rt.localRotation = Quaternion.identity;
                rt.localScale = Vector3.one * .0011f;
                canvas.overrideSorting = true; canvas.sortingOrder = 500;
            }
            else
            {
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 500;
            }
        }

        /// <summary>One EventSystem, on the new Input System, so the desktop mouse works. §9 warns against
        /// conflicting EventSystems, so an existing one is reused rather than a second one added.</summary>
        void EnsureEventSystem()
        {
            var existing = FindFirstObjectByType<EventSystem>();
            if (existing)
            {
                if (!existing.GetComponent<InputSystemUIInputModule>())
                {
                    foreach (var m in existing.GetComponents<BaseInputModule>()) Destroy(m);
                    existing.gameObject.AddComponent<InputSystemUIInputModule>();
                }
                return;
            }
            var go = new GameObject("Event System", typeof(EventSystem), typeof(InputSystemUIInputModule));
            go.transform.SetParent(transform, false);
        }

        public void SetVisible(bool visible)
        {
            if (canvas) canvas.gameObject.SetActive(visible);
            if (pointer) pointer.Show(visible);
        }

        void Update()
        {
            if (UI == null || canvas == null || !canvas.gameObject.activeInHierarchy) return;
            var xr = XrInput.I;
            if (xr.ActiveMap != InputMap.Menu) return;

            // Keyboard and thumbstick move the focus; the mouse and the laser act directly on a control.
            int move = 0;
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.downArrowKey.wasPressedThisFrame || kb.tabKey.wasPressedThisFrame) move = 1;
                if (kb.upArrowKey.wasPressedThisFrame) move = -1;
            }
            Vector2 stick = xr.RightStick.sqrMagnitude >= xr.LeftStick.sqrMagnitude ? xr.RightStick : xr.LeftStick;
            if (stick.magnitude < .25f) axisLatched = false;
            else if (!axisLatched && Mathf.Abs(stick.y) > Mathf.Abs(stick.x))
            { axisLatched = true; move = stick.y > 0 ? -1 : 1; }

            if (move != 0) UI.MoveFocus(move);
            if (xr.MenuSelect) UI.ActivateFocused();

            if (pointer != null)
            {
                pointer.Tick();
                pointer.Draw(false, Vector3.zero);
            }
        }
    }
}

using UnityEngine;
using UnityEngine.XR;

namespace WalkingEyeExperiment
{
    /// <summary>A controller laser for the world-space menus: draws a ray from whichever hand is in use and reports
    /// where it meets the menu, so a card or a row can simply be pointed at and pressed.
    ///
    /// Deliberately independent of EventSystem, GraphicRaycaster and OVRInputModule. This project runs on the new
    /// Input System and those are built on the legacy one, so mixing them risks the menu going dead in the headset.
    /// The menu hit-tests its own rows against this ray instead, which needs nothing from the scene.</summary>
    [DisallowMultipleComponent]
    public sealed class StudyPointer : MonoBehaviour
    {
        public float maxDistance = 8f;
        public Color rayColor = new Color(.36f, .61f, 1f, .85f);

        [Tooltip("Downward tilt (deg) applied to the controller's grip pose to get the pointing direction.")]
        public float aimTiltDegrees = 35f;

        Transform fallbackAnchor;
        LineRenderer line;
        Transform cursor, rightStub, leftStub;
        Material rayMaterial, cursorMaterial;
        bool triggerWasDown;
        bool usingLeft;

        /// <summary>True on the frame the trigger (either hand) went down.</summary>
        public bool TriggerPressedThisFrame { get; private set; }
        /// <summary>The hand the laser is drawn from, or the head if no controller is tracked.</summary>
        public bool HasRay { get; private set; }
        /// <summary>True only when the ray comes from a tracked controller. Head-gaze must never steer the menu:
        /// it would drag the focus back to whatever the participant happens to be looking at, every frame.</summary>
        public bool FromController { get; private set; }
        public Ray Ray { get; private set; }

        public static StudyPointer Create(Transform parent, Transform head)
        {
            var go = new GameObject("Study Pointer");
            if (parent) go.transform.SetParent(parent, false);
            var p = go.AddComponent<StudyPointer>();
            p.fallbackAnchor = head;
            p.BuildVisuals();
            return p;
        }

        /// <summary>The space controller poses are reported in. This project builds on Unity's OpenXR loader, not the
        /// Oculus XR plugin, so OVRInput and OVRCameraRig's controller anchors carry no data and cannot be used here.
        /// InputDevices does work under OpenXR, and it is what the rest of this project already reads buttons from.
        /// Its poses are in tracking space, which is the parent of the head camera.</summary>
        Transform TrackingSpace => fallbackAnchor && fallbackAnchor.parent ? fallbackAnchor.parent : null;

        bool TryGetPose(XRNode node, out Vector3 position, out Quaternion rotation)
        {
            position = default; rotation = Quaternion.identity;
            var d = InputDevices.GetDeviceAtXRNode(node);
            if (!d.isValid) return false;
            if (!d.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) || !tracked) return false;
            if (!d.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 p)) return false;
            if (!d.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion r)) return false;
            var ts = TrackingSpace;
            position = ts ? ts.TransformPoint(p) : p;
            rotation = ts ? ts.rotation * r : r;
            return true;
        }

        void BuildVisuals()
        {
            // A material asset under Resources survives build-time shader stripping; Shader.Find is only the fallback.
            var preset = Resources.Load<Material>("StudyPointerRay");
            Shader shader = preset ? preset.shader : null;
            if (!shader)
                foreach (var n in new[] { "Universal Render Pipeline/Unlit", "Unlit/Color", "Sprites/Default", "UI/Default" })
                { shader = Shader.Find(n); if (shader) break; }
            if (!shader) { Debug.LogError("[StudyPointer] no usable shader for the laser; it will not be drawn."); return; }
            rayMaterial = new Material(shader) { name = "Study Pointer Ray" };
            SetColor(rayMaterial, rayColor);
            cursorMaterial = new Material(shader) { name = "Study Pointer Cursor" };
            SetColor(cursorMaterial, new Color(1f, 1f, 1f, .95f));

            var lineGo = new GameObject("Ray");
            lineGo.transform.SetParent(transform, false);
            line = lineGo.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.positionCount = 2;
            line.widthMultiplier = .004f;
            line.numCapVertices = 2;
            line.sharedMaterial = rayMaterial;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;

            var dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            dot.name = "Cursor";
            var col = dot.GetComponent<Collider>(); if (col) Destroy(col);
            var r = dot.GetComponent<MeshRenderer>();
            r.sharedMaterial = cursorMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            cursor = dot.transform;
            cursor.SetParent(transform, false);
            cursor.localScale = Vector3.one * .012f;

            rightStub = MakeStub("Right controller");
            leftStub = MakeStub("Left controller");
        }

        Transform MakeStub(string name)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            var col = go.GetComponent<Collider>(); if (col) Destroy(col);
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = rayMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            var t = go.transform;
            t.SetParent(transform, false);
            t.localScale = new Vector3(.03f, .03f, .09f);
            go.SetActive(false);
            return t;
        }

        void PlaceStub(Transform stub, bool tracked, Vector3 pos, Quaternion rot)
        {
            if (!stub) return;
            if (stub.gameObject.activeSelf != tracked) stub.gameObject.SetActive(tracked);
            if (!tracked) return;
            stub.SetPositionAndRotation(pos, rot);
        }

        static void SetColor(Material m, Color c)
        {
            m.color = c;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_SrcBlend")) m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_ZWrite")) m.SetInt("_ZWrite", 0);
            m.renderQueue = 3100;
        }

        static bool Pressed(XRNode node)
        {
            var d = InputDevices.GetDeviceAtXRNode(node);
            if (!d.isValid) return false;
            if (d.TryGetFeatureValue(CommonUsages.triggerButton, out bool held) && held) return true;
            // Some OpenXR runtimes only report the analogue axis.
            return d.TryGetFeatureValue(CommonUsages.trigger, out float a) && a > .55f;
        }

        /// <summary>Whether a controller at this node reports itself tracked. Shown in the menu's input readout.</summary>
        public static bool NodeTracked(XRNode node) => Tracked(node);

        static bool Tracked(XRNode node)
        {
            var d = InputDevices.GetDeviceAtXRNode(node);
            return d.isValid && d.TryGetFeatureValue(CommonUsages.isTracked, out bool t) && t;
        }

        /// <summary>Call once per frame before hit-testing. Picks the hand, updates the ray and the trigger edge.</summary>
        public void Tick()
        {
            bool rightDown = Pressed(XRNode.RightHand), leftDown = Pressed(XRNode.LeftHand);
            // The hand that presses takes the laser; otherwise keep the one in use.
            if (rightDown && !leftDown) usingLeft = false;
            else if (leftDown && !rightDown) usingLeft = true;
            else if (!Tracked(usingLeft ? XRNode.LeftHand : XRNode.RightHand)) usingLeft = !usingLeft;

            bool down = rightDown || leftDown;
            TriggerPressedThisFrame = down && !triggerWasDown;
            triggerWasDown = down;

            // Draw a stub at each tracked controller: the Meta controller models are OVRInput-driven and so are
            // invisible in this OpenXR setup, which leaves the participant with no sign of where their hands are.
            bool haveRight = TryGetPose(XRNode.RightHand, out var rPos, out var rRot);
            bool haveLeft = TryGetPose(XRNode.LeftHand, out var lPos, out var lRot);
            PlaceStub(rightStub, haveRight, rPos, rRot);
            PlaceStub(leftStub, haveLeft, lPos, lRot);

            if (usingLeft && !haveLeft) usingLeft = false;
            if (!usingLeft && !haveRight && haveLeft) usingLeft = true;

            bool have = usingLeft ? haveLeft : haveRight;
            FromController = have;
            Vector3 origin = usingLeft ? lPos : rPos;
            Quaternion rot = usingLeft ? lRot : rRot;
            if (!have)
            {
                // No controller tracked: point with the head so the menu is still usable.
                if (!fallbackAnchor) { HasRay = false; Show(false); return; }
                origin = fallbackAnchor.position + fallbackAnchor.forward * .12f;
                rot = fallbackAnchor.rotation;
            }
            HasRay = true;
            // An OpenXR grip pose points along the handle; tilt down so the laser goes where the controller aims.
            Ray = new Ray(origin, rot * Quaternion.Euler(aimTiltDegrees, 0f, 0f) * Vector3.forward);
        }

        /// <summary>Draw the laser out to a point the menu reported, or to its full length when nothing was hit.</summary>
        public void Draw(bool onMenu, Vector3 hitPoint)
        {
            if (!HasRay) { Show(false); return; }
            Show(true);
            Vector3 end = onMenu ? hitPoint : Ray.origin + Ray.direction * maxDistance;
            line.SetPosition(0, Ray.origin);
            line.SetPosition(1, end);
            if (cursor)
            {
                cursor.gameObject.SetActive(onMenu);
                cursor.position = end;
            }
        }

        public void Show(bool on)
        {
            if (line) line.enabled = on;
            if (cursor && !on) cursor.gameObject.SetActive(false);
            if (!on)
            {
                if (rightStub) rightStub.gameObject.SetActive(false);
                if (leftStub) leftStub.gameObject.SetActive(false);
            }
        }

        void OnDestroy()
        {
            if (rayMaterial) Destroy(rayMaterial);
            if (cursorMaterial) Destroy(cursorMaterial);
        }
    }
}

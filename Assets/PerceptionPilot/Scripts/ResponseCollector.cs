using System;
using UnityEngine;
using WalkingEyeExperiment;

namespace PerceptionPilot
{
    /// <summary>
    /// The participant's direction answer, given after they have pressed A to mark a detection.
    ///
    /// Right thumbstick only: left = left turn, right = right turn, up = step up, down = step down. The push
    /// submits; there is no confirmation step. Nothing is pointed at and nothing has to be found on screen, which
    /// matters for participants with a restricted visual field.
    ///
    /// Keyboard equivalent for Play Mode: arrow keys.
    ///
    /// The previous version read OVRInput and asked the participant to point a ray at the floor. OVRInput carries no
    /// data under this project's OpenXR setup, so neither the ray nor the buttons ever worked on the headset; all
    /// input now goes through XrInput.
    /// </summary>
    public class ResponseCollector : MonoBehaviour
    {
        [Tooltip("Unused by the thumbstick scheme; kept so existing scene references do not break.")]
        public Transform rayOrigin;
        public LineRenderer line;
        [Tooltip("Kept for the session guard in PerceptionPilotDemoRunner; arrow keys always work in Play Mode.")]
        public bool allowKeyboard = true;

        public struct Result
        {
            public ResponseCategory category;
            public bool hasAngle;
            public float angleDeg;      // not measured by the four-way scheme
            public Vector3 hitPoint;
            public double rtSeconds;    // from Begin to the directional answer
        }

        bool _active;
        Vector3 _origin;
        double _tStart;
        Action<Result> _callback;

        public bool IsActive => _active;

        void Awake()
        {
            // The pointing ray belongs to the old scheme and must never appear during a trial.
            if (line) line.enabled = false;
        }

        /// <param name="avatarLastPosition">Where the avatar was when it froze; recorded with the answer.</param>
        /// <param name="participantForward">Unused by the four-way scheme; kept for the call signature.</param>
        public void Begin(Vector3 avatarLastPosition, Vector3 participantForward, float floorY, Action<Result> callback)
        {
            _active = true;
            _origin = avatarLastPosition;
            _callback = callback;
            _tStart = Time.realtimeSinceStartupAsDouble;
            if (line) line.enabled = false;
            XrInput.I.SetMap(InputMap.Response);
        }

        public void Cancel()
        {
            _active = false;
            _callback = null;
            if (line) line.enabled = false;
        }

        void Update()
        {
            if (!_active) return;
            var dir = XrInput.I.Direction;
            if (dir == ResponseDirection.None) return;
            Finish(CategoryOf(dir));
        }

        public static ResponseCategory CategoryOf(ResponseDirection d)
        {
            switch (d)
            {
                case ResponseDirection.Left: return ResponseCategory.Left;
                case ResponseDirection.Right: return ResponseCategory.Right;
                case ResponseDirection.Up: return ResponseCategory.StairsUp;
                case ResponseDirection.Down: return ResponseCategory.StairsDown;
                default: return ResponseCategory.None;
            }
        }

        void Finish(ResponseCategory category)
        {
            _active = false;
            if (line) line.enabled = false;
            var result = new Result
            {
                category = category,
                hasAngle = false,
                angleDeg = float.NaN,
                hitPoint = _origin,
                rtSeconds = Time.realtimeSinceStartupAsDouble - _tStart
            };
            var cb = _callback; _callback = null;
            cb?.Invoke(result);
        }
    }
}

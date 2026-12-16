using UnityEngine;

namespace WalkingEyeExperiment
{
    /// <summary>Moves the participant forward behind the walking leader, and does nothing else.
    ///
    /// The whole point is what it refuses to do. It writes one scalar: distance along the axis the leader was
    /// walking when the trial began. Yaw, pitch, roll, lateral offset and height are never touched, so no scene
    /// rotation or sideways drift can tell the participant which way the leader is about to go. When the leader
    /// turns, their forward progress along that axis falls off, the camera slows with it, and the leader leaves the
    /// view sideways — which is what we want them to have to notice from the body itself.
    ///
    /// It drives the XR rig origin, never the camera, so headset 6-DoF tracking is untouched.</summary>
    [DisallowMultipleComponent]
    public sealed class LeaderFollowCamera : MonoBehaviour
    {
        [Tooltip("Distance held behind the leader while they walk straight, in metres.")]
        public float followDistance = 2f;
        [Tooltip("Metres per second of catch-up. 0 pins the distance exactly; a small value hides per-frame jitter.")]
        public float smoothing = 6f;
        [Tooltip("Never let the rig travel backwards along the axis.")]
        public bool forwardOnly = true;

        Transform rig;
        Vector3 axis = Vector3.forward;   // unit, horizontal, fixed for the trial
        Vector3 rigStart;
        Vector3 rigHome;                  // where the rig sits between trials
        bool haveHome;
        float offset;                     // metres travelled along axis
        bool running;

        public bool Frozen { get; private set; }
        /// <summary>Metres the rig has moved along the axis this trial. Logged so the data can show it never strayed.</summary>
        public float TravelledAlongAxis => offset;

        public void Attach(Transform rigRoot)
        {
            rig = rigRoot;
            // Remember where the participant actually is, once. Every trial returns here.
            if (rig && !haveHome) { rigHome = rig.position; haveHome = true; }
        }

        /// <summary>Put the participant back at the starting position. Without this the rig keeps whatever ground it
        /// gained last trial, so the view creeps forward further and further and never comes back.</summary>
        public void ResetToHome()
        {
            if (rig && haveHome) rig.position = rigHome;
            offset = 0f;
        }

        /// <summary>Start a trial. <paramref name="walkingAxis"/> is the leader's heading at the first frame shown.</summary>
        public void BeginTrial(Vector3 walkingAxis, Vector3 leaderStart)
        {
            if (!rig) { running = false; return; }
            axis = new Vector3(walkingAxis.x, 0f, walkingAxis.z);
            axis = axis.sqrMagnitude > 1e-6f ? axis.normalized : Vector3.forward;
            // Start already at the following distance behind the leader, so every trial opens framed the same way and
            // the view never has to catch up (which looked like a zoom-in). Measured from home, so nothing accumulates.
            ResetToHome();
            rig.position += axis * (Vector3.Dot(leaderStart - rig.position, axis) - followDistance);
            rigStart = rig.position;
            offset = 0f;
            Frozen = false;
            running = true;
        }

        /// <summary>Call every frame of playback with the leader's current root position.</summary>
        public void Follow(Vector3 leaderPosition, float deltaTime)
        {
            if (!running || Frozen || !rig) return;
            // How far ahead the leader is, measured only along the trial's axis. A turn stops adding to this.
            float ahead = Vector3.Dot(leaderPosition - rigStart, axis);
            float wanted = ahead - followDistance;
            if (forwardOnly) wanted = Mathf.Max(offset, wanted);
            offset = smoothing <= 0f ? wanted : Mathf.MoveTowards(offset, wanted, smoothing * deltaTime);
            // One axis, one scalar. Position only: the rig's rotation is never written.
            rig.position = rigStart + axis * offset;
        }

        /// <summary>Stop dead, in the same frame the avatar freezes.</summary>
        public void Freeze() => Frozen = true;

        public void EndTrial() { running = false; Frozen = false; ResetToHome(); }

        /// <summary>Rig pose at this moment, for the trial record.</summary>
        public void Sample(out Vector3 position, out Quaternion rotation)
        {
            position = rig ? rig.position : Vector3.zero;
            rotation = rig ? rig.rotation : Quaternion.identity;
        }
    }
}

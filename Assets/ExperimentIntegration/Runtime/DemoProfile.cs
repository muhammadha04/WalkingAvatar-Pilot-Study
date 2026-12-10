using UnityEngine;

namespace WalkingEyeExperiment
{
    /// <summary>
    /// The demonstration profile. It exists so a visually convincing build for an audience can be switched on and off
    /// without disturbing anything used for data collection: the scientific libraries (SourceMotion, SourceMotionAll),
    /// the retargeting pipeline, the validation evidence and the stimulus inspector are all untouched by it.
    ///
    /// When it is on: the demonstration motion library is active, and the realistic character casts real soft shadows in
    /// both the virtual room and passthrough, instead of the controlled profile's identical non-directional contact shadow.
    /// Controlled by Resources/DemoProfile.txt ("1" = on), written by Experiment Integration > Demonstration.
    /// </summary>
    public static class DemoProfile
    {
        public const string Library = "DemoMotion";
        static bool? cached;

        public static bool Active
        {
            get
            {
                if (cached == null)
                {
                    var flag = Resources.Load<TextAsset>("DemoProfile");
                    cached = flag && flag.text.Trim() == "1";
                }
                return cached.Value;
            }
        }

        public static void ClearCache() => cached = null;

        /// <summary>The rendering profile this session should use. In the demonstration the character always casts
        /// real shadows; otherwise passthrough does and the controlled experiment does not.</summary>
        public static StimulusProfile ProfileFor(bool passthrough)
            => Active || passthrough ? StimulusProfile.PassthroughDemo : StimulusProfile.Controlled;
    }
}

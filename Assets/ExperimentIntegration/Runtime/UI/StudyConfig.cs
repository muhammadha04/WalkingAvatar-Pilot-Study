using System.Collections.Generic;
using PerceptionPilot;
using WalkingEyeExperiment;

namespace WalkingEyeExperiment.UI
{
    /// <summary>Everything the researcher sets before a session, in one object.
    ///
    /// The desktop and the headset interfaces are two presentations of this, not two configurations: both read and
    /// write the same instance, so what is set on a laptop is what runs in the headset.</summary>
    public sealed class StudyConfig
    {
        public string ParticipantId = "P001";
        public string SessionId = "01";
        public string Group = "Not set";

        public readonly HashSet<MocapFigure.Mode> Representations = new HashSet<MocapFigure.Mode>
        { MocapFigure.Mode.Realistic, MocapFigure.Mode.StickFigure, MocapFigure.Mode.PointLight };

        public readonly HashSet<ManeuverType> Conditions =
            new HashSet<ManeuverType>(PerceptionPilotDemoRunner.DetectionConditions);

        public int Repetitions = 6;
        public int PracticeTrials = 8;
        public int BreakEveryTrials = 36;
        public int RandomisationSeed;          // 0 = derive from the participant number
        public float FollowDistance = 2f;
        public bool GazeRecording;
        public bool SimulatedFieldLoss = true;
        public int FieldOfViewDeg = 15;
        public bool DevelopmentMode = true;

        // ── experimental environment ────────────────────────────────────────────
        // Open space is the default for development and pilot testing; the corridor is kept as an alternative.
        public SceneEnvironment Environment = SceneEnvironment.OpenSpace;
        public float TileSizeMeters = 1.0f;
        public float TileContrast = 0.26f;
        public float FloorBrightness = 0.655f;
        public float LightIntensity = 0.85f;
        public bool CastBodyShadow;           // off: a cast silhouette would re-expose body shape in point-light
        public string SkyboxResource = "Environment/OpenSky";

        /// <summary>Pushes the environment settings onto the live scene. Call after any of them changes.</summary>
        public void ApplyEnvironment()
        {
            OpenSpaceEnvironment.TileSizeMeters = TileSizeMeters;
            OpenSpaceEnvironment.TileContrast = TileContrast;
            OpenSpaceEnvironment.FloorColour = new UnityEngine.Color(FloorBrightness, FloorBrightness * 0.985f, FloorBrightness * 0.946f);
            OpenSpaceEnvironment.LightIntensity = LightIntensity;
            OpenSpaceEnvironment.CastBodyShadow = CastBodyShadow;
            OpenSpaceEnvironment.SkyboxResource = SkyboxResource;
            if (Environment == SceneEnvironment.OpenSpace) { OpenSpaceEnvironment.Ensure(); OpenSpaceEnvironment.Apply(); }
            else OpenSpaceEnvironment.Teardown();
        }

        public int TotalTrials => Representations.Count * Conditions.Count * Repetitions;

        public int ParticipantNumber
        {
            get
            {
                var digits = ParticipantId == null ? "" : ParticipantId.TrimStart('P', 'p');
                return int.TryParse(digits, out int n) && n > 0 ? n : 1;
            }
        }
    }
}

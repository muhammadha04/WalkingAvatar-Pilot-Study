using System.Collections.Generic;
using System.Text;
using PerceptionPilot;

namespace WalkingEyeExperiment
{
    /// <summary>Whether the motion behind each condition is validated stimulus material or a placeholder.
    ///
    /// Temporary clips are allowed while the final library is being built, but they must never be mistaken for
    /// validated research stimuli: a formal participant session refuses to start while any selected condition
    /// rests on one, and every row recorded in development mode is stamped unvalidated.</summary>
    public static class MotionValidation
    {
        public sealed class Report
        {
            public readonly List<ManeuverType> Missing = new List<ManeuverType>();
            public readonly List<ManeuverType> Unvalidated = new List<ManeuverType>();
            public readonly List<ManeuverType> Ready = new List<ManeuverType>();
            public bool FormalSessionAllowed => Missing.Count == 0 && Unvalidated.Count == 0;

            /// <summary>A form short enough for a status row, where the full condition list would be truncated.</summary>
            public string ShortSummary()
            {
                if (FormalSessionAllowed) return $"{Ready.Count} conditions validated";
                var parts = new List<string>();
                if (Ready.Count > 0) parts.Add($"{Ready.Count} validated");
                if (Unvalidated.Count > 0) parts.Add($"{Unvalidated.Count} placeholder");
                if (Missing.Count > 0) parts.Add($"{Missing.Count} missing");
                return string.Join(", ", parts);
            }

            public string Summary()
            {
                if (FormalSessionAllowed) return $"All {Ready.Count} conditions have validated motion.";
                var sb = new StringBuilder();
                if (Missing.Count > 0) sb.Append("no clips: ").Append(string.Join(", ", Missing)).Append(".  ");
                if (Unvalidated.Count > 0) sb.Append("placeholder motion: ").Append(string.Join(", ", Unvalidated)).Append('.');
                return sb.ToString().TrimEnd();
            }
        }

        /// <summary>A condition counts as ready only when every clip behind it is marked validated, so one
        /// placeholder among good clips cannot slip through on a lucky draw.</summary>
        public static Report Check(MocapClipLibrary library, IEnumerable<ManeuverType> conditions)
        {
            var report = new Report();
            if (library == null) return report;
            foreach (var m in conditions)
            {
                var clips = library.For(m);
                if (clips == null || clips.Count == 0) { report.Missing.Add(m); continue; }
                bool allValidated = true;
                foreach (var c in clips) if (!c.info.validated) { allValidated = false; break; }
                if (allValidated) report.Ready.Add(m); else report.Unvalidated.Add(m);
            }
            return report;
        }

        /// <summary>What goes in the motion_validation_status column for one clip.</summary>
        public static string StatusOf(MocapClipLibrary.Clip clip)
            => clip != null && clip.info.validated ? "validated" : "unvalidated";
    }
}

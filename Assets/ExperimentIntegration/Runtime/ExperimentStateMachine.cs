using System;
using UnityEngine;

namespace WalkingEyeExperiment
{
    /// <summary>The stages of a session, as the protocol defines them. A trial runs
    /// TrialPreparation -> MotionPlayback -> Detection -> Freeze -> DirectionSelection -> InterTrial.</summary>
    public enum ExperimentState
    {
        Setup, Calibration, Instructions, Practice,
        TrialPreparation, MotionPlayback, Detection, Freeze, DirectionSelection,
        InterTrial, Break, Completion, Aborted
    }

    /// <summary>How a trial ended. Anything other than Answered has to be recorded rather than silently dropped.</summary>
    public enum TrialOutcome { None, Answered, MissingResponse, TrackingLost, Repeated, Aborted }

    /// <summary>Holds where the session is, and nothing about how it looks.
    ///
    /// The UI observes <see cref="Changed"/> and never writes trial state itself: a UI callback that moved the
    /// session on directly is how an interface ends up disagreeing with the data being recorded. Everything that
    /// changes state goes through the methods here, each of which is legal only from certain states, so an
    /// impossible transition fails loudly in the log instead of quietly corrupting a session.</summary>
    public sealed class ExperimentStateMachine
    {
        public ExperimentState State { get; private set; } = ExperimentState.Setup;
        public TrialOutcome LastOutcome { get; private set; } = TrialOutcome.None;

        /// <summary>Raised after every accepted transition, with the previous and the new state.</summary>
        public event Action<ExperimentState, ExperimentState> Changed;

        /// <summary>True while the participant is being shown a stimulus and may press the detection button.</summary>
        public bool AcceptingDetection => State == ExperimentState.MotionPlayback;
        /// <summary>True while a direction answer may be given.</summary>
        public bool AcceptingDirection => State == ExperimentState.DirectionSelection;
        /// <summary>Which input map belongs to the current state.</summary>
        public InputMap MapForState
        {
            get
            {
                switch (State)
                {
                    case ExperimentState.MotionPlayback:
                    case ExperimentState.Detection:
                    case ExperimentState.Freeze:
                    case ExperimentState.DirectionSelection:
                        return InputMap.Response;
                    case ExperimentState.Setup:
                    case ExperimentState.Break:
                    case ExperimentState.Completion:
                        return InputMap.Menu;
                    default:
                        return InputMap.Response;
                }
            }
        }

        bool Allowed(ExperimentState to)
        {
            if (to == ExperimentState.Aborted) return true;   // always permitted
            switch (State)
            {
                case ExperimentState.Setup: return to == ExperimentState.Calibration;
                case ExperimentState.Calibration: return to == ExperimentState.Instructions;
                case ExperimentState.Instructions: return to == ExperimentState.Practice || to == ExperimentState.TrialPreparation;
                case ExperimentState.Practice: return to == ExperimentState.TrialPreparation;
                case ExperimentState.TrialPreparation: return to == ExperimentState.MotionPlayback;
                case ExperimentState.MotionPlayback: return to == ExperimentState.Detection || to == ExperimentState.InterTrial;
                case ExperimentState.Detection: return to == ExperimentState.Freeze;
                // InterTrial too: a trial can end at the freeze without a direction (tracking lost, abort,
                // or a detection the participant never followed up).
                case ExperimentState.Freeze: return to == ExperimentState.DirectionSelection || to == ExperimentState.InterTrial;
                case ExperimentState.DirectionSelection: return to == ExperimentState.InterTrial;
                case ExperimentState.InterTrial: return to == ExperimentState.TrialPreparation || to == ExperimentState.Break || to == ExperimentState.Completion;
                case ExperimentState.Break: return to == ExperimentState.TrialPreparation;
                case ExperimentState.Completion: return to == ExperimentState.Setup;
                case ExperimentState.Aborted: return to == ExperimentState.Setup;
                default: return false;
            }
        }

        public bool To(ExperimentState next)
        {
            if (State == next) return true;
            if (!Allowed(next))
            {
                Debug.LogError($"[Experiment] refused transition {State} -> {next}; the session stays in {State}.");
                return false;
            }
            var previous = State;
            State = next;
            if (XrInput.I) XrInput.I.SetMap(MapForState);
            Changed?.Invoke(previous, next);
            return true;
        }

        /// <summary>Record how the trial finished, then move to the gap before the next one.</summary>
        public void EndTrial(TrialOutcome outcome)
        {
            LastOutcome = outcome;
            if (outcome != TrialOutcome.Answered)
                Debug.LogWarning($"[Experiment] trial ended as {outcome} from {State}; it is recorded, not discarded.");
            To(ExperimentState.InterTrial);
        }

        public void Abort(string reason)
        {
            Debug.LogWarning($"[Experiment] session aborted: {reason}");
            LastOutcome = TrialOutcome.Aborted;
            To(ExperimentState.Aborted);
        }

        public void Reset() { State = ExperimentState.Setup; LastOutcome = TrialOutcome.None; }

        /// <summary>Put the session back on its feet after a refused transition, rather than letting the trial loop
        /// spin. Returns false when even that is impossible, so the caller can stop the session instead.</summary>
        public bool RecoverToTrialStart()
        {
            if (State == ExperimentState.TrialPreparation) return true;
            if (!Allowed(ExperimentState.InterTrial))
            {
                Debug.LogError($"[Experiment] cannot recover from {State}; stopping.");
                return false;
            }
            Debug.LogWarning($"[Experiment] recovering from {State} to start the next trial.");
            return To(ExperimentState.InterTrial) && To(ExperimentState.TrialPreparation);
        }
    }
}

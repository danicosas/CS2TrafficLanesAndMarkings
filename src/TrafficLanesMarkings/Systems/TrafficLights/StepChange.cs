using Unity.Mathematics;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Systems.Signals
{
    /// <summary>
    /// When a timed step ends between its minimum and its maximum time, and the sensitivity
    /// that goes with it: the step change conditions of Traffic Manager: President Edition
    /// (TimedTrafficLightsStep.GetMetric and ShouldGoToNextStep). Plain functions, used by
    /// TrafficLightProgramSystem in its job, by the panel and by the program utilities.
    /// </summary>
    public static class StepChange
    {
        public const float kMinSensitivity = 0.001f;
        public const float kMaxSensitivity = 10f;
        /// <summary>For a new step: slightly in favour of traffic that flows.</summary>
        public const float kDefaultSensitivity = 0.8f;

        /// <summary>Whether the step's condition is met by the vehicles that wait on red and
        /// flow on green.</summary>
        public static bool IsMet(in TrafficLightStep step, float wait, float flow)
        {
            switch (step.change)
            {
                case TrafficLightStepChange.FirstFlow: return flow > 0f;
                case TrafficLightStepChange.FirstWait: return wait > 0f;
                case TrafficLightStepChange.NoFlow: return flow <= 0f;
                case TrafficLightStepChange.NoWait: return wait <= 0f;
                default: return wait > flow / math.max(step.sensitivity, kMinSensitivity);
            }
        }

        /// <summary>Into the range a step can have, rounded to a number the panel can show:
        /// thousandths below 0.01, hundredths below 0.1, tenths above.</summary>
        public static float SnapSensitivity(float value)
        {
            float clamped = math.clamp(value, kMinSensitivity, kMaxSensitivity);
            float grid = clamped < 0.01f ? 1000f : (clamped < 0.1f ? 100f : 10f);
            return math.round(clamped * grid) / grid;
        }
    }
}

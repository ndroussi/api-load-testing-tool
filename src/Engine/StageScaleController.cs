using Accellware.ApiLoadTest.Configuration;

namespace Accellware.ApiLoadTest.Engine;

public static class StageScaleController
{
    public static int GetTargetVUs(List<RampStage> stages, double elapsedSeconds)
    {
        if (stages is null || stages.Count == 0) return 0;

        double accumulatedTime = 0;
        int previousTargetVUs = 0; // Default start is 0 VUs

        foreach (var stage in stages)
        {
            double stageStartTime = accumulatedTime;
            double stageEndTime = accumulatedTime + stage.DurationSeconds;

            if (elapsedSeconds >= stageStartTime && elapsedSeconds <= stageEndTime)
            {
                double stageElapsed = elapsedSeconds - stageStartTime;
                double progressRatio = stage.DurationSeconds > 0 ? stageElapsed / stage.DurationSeconds : 1.0;

                // Linear interpolation between previousTargetVUs and stage.TargetVUs
                double currentVUs = previousTargetVUs + (stage.TargetVUs - previousTargetVUs) * progressRatio;
                return (int)Math.Round(currentVUs);
            }

            accumulatedTime += stage.DurationSeconds;
            previousTargetVUs = stage.TargetVUs;
        }

        // If elapsed time exceeds all stages, return the final stage's target VUs
        return stages.Last().TargetVUs;
    }
}

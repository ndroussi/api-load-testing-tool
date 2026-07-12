using Accellware.ApiLoadTest.Models;

namespace Accellware.ApiLoadTest.Configuration;

public static class SlaEvaluationService
{
    public static SlaEvaluationResult Evaluate(LoadTestConfig config, OverallMetrics metrics)
    {
        if (config.SlaRules is null || config.SlaRules.Count == 0)
        {
            return new SlaEvaluationResult(true, new List<SlaEvaluation>());
        }

        var evaluations = new List<SlaEvaluation>();
        bool allPassed = true;

        foreach (var rule in config.SlaRules)
        {
            double actualValue = GetMetricValue(rule.TargetMetric, metrics);
            bool passed = EvaluateCondition(actualValue, rule.Operator, rule.ThresholdValue);

            if (!passed)
            {
                allPassed = false;
            }

            evaluations.Add(new SlaEvaluation(
                RuleName: $"{rule.TargetMetric} {rule.Operator} {rule.ThresholdValue}",
                TargetMetric: rule.TargetMetric,
                Operator: rule.Operator,
                ThresholdValue: rule.ThresholdValue,
                ActualValue: actualValue,
                Passed: passed
            ));
        }

        return new SlaEvaluationResult(allPassed, evaluations);
    }

    private static double GetMetricValue(string targetMetric, OverallMetrics metrics)
    {
        return targetMetric.ToLowerInvariant() switch
        {
            "p50" => metrics.LatencyPercentiles.P50,
            "p90" => metrics.LatencyPercentiles.P90,
            "p95" => metrics.LatencyPercentiles.P95,
            "p99" => metrics.LatencyPercentiles.P99,
            "max" => metrics.LatencyPercentiles.Max,
            "errorrate" => metrics.ErrorRatePercent,
            "errorratepercent" => metrics.ErrorRatePercent,
            "rpsavg" => metrics.RpsAvg,
            "rps" => metrics.RpsAvg,
            _ => 0.0
        };
    }

    private static bool EvaluateCondition(double actual, string op, double threshold)
    {
        return op switch
        {
            "<" => actual < threshold,
            "<=" => actual <= threshold,
            ">" => actual > threshold,
            ">=" => actual >= threshold,
            "==" => Math.Abs(actual - threshold) < 0.0001,
            "!=" => Math.Abs(actual - threshold) >= 0.0001,
            _ => false
        };
    }
}

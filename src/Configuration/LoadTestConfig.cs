namespace Accellware.ApiLoadTest.Configuration;

public sealed class LoadTestConfig
{
    public string TargetUrl { get; set; } = string.Empty;
    public int Concurrency { get; set; } = 50;
    public int DurationSeconds { get; set; } = 60;
    public int? TargetRps { get; set; }
    public List<string> IncludePaths { get; set; } = new();
    public List<string> ExcludePaths { get; set; } = new();
    public List<RampStage>? Stages { get; set; }
    public List<SlaRule>? SlaRules { get; set; }
    public double ErrorSampleRatePercent { get; set; } = 0.5;
    public bool ShiftHeaders { get; set; } = true;
    public bool RandomizeUserAgent { get; set; } = true;
    public bool RandomizeXForwardedFor { get; set; } = true;
}

public class SlaRule
{
    public required string TargetMetric { get; set; }
    public required string Operator { get; set; }
    public required double ThresholdValue { get; set; }
}

public class RampStage
{
    public int DurationSeconds { get; set; }
    public int TargetVUs { get; set; }
}

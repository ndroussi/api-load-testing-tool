namespace Accellware.ApiLoadTest.Configuration;

public sealed class SlaRules
{
    public double? MaxP95LatencyMs { get; set; }
    public double? MaxP99LatencyMs { get; set; }
    public double? MaxErrorRatePercent { get; set; }
    public double? MinRPS { get; set; }
}

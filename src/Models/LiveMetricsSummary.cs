namespace Accellware.ApiLoadTest.Models;

public sealed class LiveMetricsSummary
{
    public long TotalRequests { get; init; }
    public long TotalSuccess2xx { get; init; }
    public long TotalErrors4xx { get; init; }
    public long TotalErrors5xx { get; init; }
    public long TotalTimeouts { get; init; }
    public long TotalErrorSamples { get; init; }
    public double CurrentRps { get; init; }
    public double AvgLatencyMs { get; init; }
    public double P50LatencyMs { get; init; }
    public double P90LatencyMs { get; init; }
    public double P95LatencyMs { get; init; }
    public double P99LatencyMs { get; init; }
    public double MaxLatencyMs { get; init; }
    public double AvgDnsMs { get; init; }
    public double AvgConnectMs { get; init; }
    public double AvgTlsMs { get; init; }
    public double AvgTtfbMs { get; init; }
    public double AvgDownloadMs { get; init; }
}

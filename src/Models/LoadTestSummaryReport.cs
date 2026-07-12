namespace Accellware.ApiLoadTest.Models;

public record LoadTestSummaryReport
{
    public required TestMetadata Metadata { get; init; }
    public required OverallMetrics Summary { get; init; }
    public required PhaseTimingAveragesMs PhaseBreakdown { get; init; }
    public required List<EndpointBreakdownRecord> Endpoints { get; init; }
    public required SlaEvaluationResult SlaResults { get; init; }
    public required List<TimeSeriesDataPoint> TimeSeries { get; init; }
    public List<ErrorSampleRecord>? ErrorSamples { get; init; } = new();
}

public record TestMetadata(
    string ProjectName,
    string TimestampIso,
    string TargetUrl,
    string ConcurrencyMode,
    int DurationSeconds,
    int TotalVirtualUsers,
    List<string> IncludedPaths,
    List<string> ExcludedPaths,
    string VerbosityLevel = "Default ((none) | WARNING/ERROR)",
    string RawLogPath = "raw.log",
    string AppLogPath = "app.log");

public record OverallMetrics(
    long TotalRequests,
    long TotalErrors,
    double ErrorRatePercent,
    double RpsAvg,
    double RpsPeak,
    LatencyPercentilesMs LatencyPercentiles);

public record LatencyPercentilesMs(
    double P50,
    double P90,
    double P95,
    double P99,
    double Max);

public record PhaseTimingAveragesMs(
    double DnsLookup,
    double TcpConnect,
    double TlsHandshake,
    double Ttfb,
    double ContentDownload);

public record EndpointBreakdownRecord(
    string Method,
    string Endpoint,
    long RequestCount,
    long SuccessCount,
    long ErrorCount,
    double P95LatencyMs,
    double AvgTtfbMs);

public record SlaEvaluationResult(
    bool AllPassed,
    List<SlaEvaluation> Evaluations);

public record SlaEvaluation(
    string RuleName,
    string TargetMetric,
    string Operator,
    double ThresholdValue,
    double ActualValue,
    bool Passed);

public record TimeSeriesDataPoint(
    long TimestampSec,
    double Rps,
    int ActiveVUs,
    double P50Ms,
    double P95Ms,
    double P99Ms,
    long ErrorCount = 0,
    long RequestCount = 0,
    Dictionary<int, long>? StatusCodes = null);

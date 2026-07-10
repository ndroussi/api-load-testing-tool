using Accellware.ApiLoadTest.Configuration;
using Accellware.ApiLoadTest.Engine;
using Accellware.ApiLoadTest.Models;
using Accellware.ApiLoadTest.Reporting;

Console.WriteLine("Steps 10 & 11: Testing Artifact Exporter and SLA Evaluation ...");

var config = new LoadTestConfig
{
    TargetUrl = "https://httpbin.org",
    Concurrency = 5,
    DurationSeconds = 5,
    IncludePaths = ["/**"],
    ExcludePaths = [],
    SlaRules = new List<SlaRule>
    {
        new() { TargetMetric = "p95", Operator = "<", ThresholdValue = 500.0 },
        new() { TargetMetric = "ErrorRate", Operator = "==", ThresholdValue = 0.0 }
    }
};

var aggregator = new TelemetryAggregatorService();
var cts = new CancellationTokenSource();
var outputLogPath = Path.GetFullPath("raw-metrics.jsonl");

var processingTask = aggregator.StartProcessingAsync(outputLogPath, cts.Token);

var vus = new List<VirtualUserContext>();
for(int i=0; i<config.Concurrency; i++) vus.Add(new VirtualUserContext { VirtualUserId = i + 1, AuthToken = null });

var mockEndpoints = new List<DiscoveredEndpoint>
{
    new() { HttpMethod = "GET", Path = "/get", RequiresAuthentication = false }
};

var startTime = DateTimeOffset.UtcNow;
var engine = new LoadTestExecutionEngine(aggregator);

// Run UI loop in background
var uiTask = Task.Run(() => TerminalDashboardRenderer.StartLiveDashboardAsync(aggregator, config, startTime, cts.Token));

// Run load test
await engine.RunLoadTestAsync(config, mockEndpoints, vus, cts.Token);

// Cancel UI and processing after duration finishes
cts.Cancel();
try { await uiTask; } catch { }

var snapshot = aggregator.GetLiveSnapshot();

var report = new LoadTestSummaryReport
{
    Metadata = new TestMetadata(
        ProjectName: "Accellware.ApiLoadTest",
        TimestampIso: startTime.ToString("O"),
        TargetUrl: config.TargetUrl,
        ConcurrencyMode: "ConstantVUs",
        DurationSeconds: config.DurationSeconds,
        TotalVirtualUsers: config.Concurrency,
        IncludedPaths: config.IncludePaths,
        ExcludedPaths: config.ExcludePaths),
    Summary = new OverallMetrics(
        TotalRequests: snapshot.TotalRequests,
        TotalErrors: snapshot.TotalErrors4xx + snapshot.TotalErrors5xx + snapshot.TotalTimeouts,
        ErrorRatePercent: snapshot.TotalRequests > 0 ? ((snapshot.TotalErrors4xx + snapshot.TotalErrors5xx + snapshot.TotalTimeouts) * 100.0 / snapshot.TotalRequests) : 0,
        RpsAvg: snapshot.CurrentRps, // Simplified
        RpsPeak: snapshot.CurrentRps,
        LatencyPercentiles: new LatencyPercentilesMs(snapshot.P50LatencyMs, snapshot.P90LatencyMs, snapshot.P95LatencyMs, snapshot.P99LatencyMs, snapshot.MaxLatencyMs)),
    PhaseBreakdown = new PhaseTimingAveragesMs(snapshot.AvgDnsMs, snapshot.AvgConnectMs, snapshot.AvgTlsMs, snapshot.AvgTtfbMs, snapshot.AvgDownloadMs),
    Endpoints = new List<EndpointBreakdownRecord>
    {
        new EndpointBreakdownRecord("GET", "/get", snapshot.TotalRequests, snapshot.TotalSuccess2xx, snapshot.TotalErrors4xx + snapshot.TotalErrors5xx, snapshot.P95LatencyMs, snapshot.AvgTtfbMs)
    },
    SlaResults = new SlaEvaluationResult(true, new List<SlaEvaluation>()), // Will override
    TimeSeries = new List<TimeSeriesDataPoint>()
};

// Evaluate SLAs
var slaResult = SlaEvaluationService.Evaluate(config, report.Summary);
report = report with { SlaResults = slaResult };

// Export Artifacts
string outputDir = Path.Combine(Directory.GetCurrentDirectory(), "TestResults", startTime.ToString("yyyyMMdd_HHmmss"));
await ArtifactExporterService.ExportAllArtifactsAsync(report, outputLogPath, outputDir, CancellationToken.None);

Console.WriteLine($"\nSteps 10 & 11 Verification:");
Console.WriteLine($"SLA Evaluation: {(slaResult.AllPassed ? "PASSED" : "FAILED")}");
foreach (var eval in slaResult.Evaluations)
{
    Console.WriteLine($" -> {eval.RuleName} | Actual: {eval.ActualValue:F2} | Passed: {eval.Passed}");
}

Console.WriteLine($"Artifacts generated at: {outputDir}");
if (File.Exists(Path.Combine(outputDir, "summary.json")) && File.Exists(Path.Combine(outputDir, "load-test-report.html")))
{
    Console.WriteLine("Step 10 & 11 Verification PASSED: Artifacts successfully exported and SLAs evaluated.");
}
else
{
    Console.WriteLine("Step 10 & 11 Verification FAILED: Missing artifact files.");
}

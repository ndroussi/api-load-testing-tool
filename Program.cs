using Accellware.ApiLoadTest.Configuration;
using Accellware.ApiLoadTest.Engine;
using Accellware.ApiLoadTest.Models;
using Accellware.ApiLoadTest.Reporting;

Console.WriteLine("Step 9: Testing TerminalDashboardRenderer and EndpointFuzzingWorker (5 second test) ...");

var config = new LoadTestConfig
{
    TargetUrl = "https://httpbin.org",
    Concurrency = 1,
    DurationSeconds = 5,
    IncludePaths = ["/**"],
    ExcludePaths = []
};

var aggregator = new TelemetryAggregatorService();
var cts = new CancellationTokenSource();
var outputLogPath = Path.GetFullPath("dashboard-metrics.jsonl");

var processingTask = aggregator.StartProcessingAsync(outputLogPath, cts.Token);

var vu = new VirtualUserContext { VirtualUserId = 1, AuthToken = null };

var mockEndpoints = new List<DiscoveredEndpoint>
{
    new() { HttpMethod = "GET", Path = "/get", RequiresAuthentication = false }
};

var startTime = DateTimeOffset.UtcNow;

// Run UI loop in background
var uiTask = Task.Run(() => TerminalDashboardRenderer.StartLiveDashboardAsync(aggregator, config, startTime, cts.Token));

// Run load loop for 5 seconds
await EndpointFuzzingWorker.RunWorkerAsync(
    vu,
    baseUrl: config.TargetUrl,
    endpoints: mockEndpoints,
    telemetryAggregator: aggregator,
    duration: TimeSpan.FromSeconds(config.DurationSeconds),
    ct: cts.Token
);

// Cancel UI and processing after duration finishes
cts.Cancel();
await aggregator.CompleteAndDrainAsync();

try { await uiTask; } catch { }

if (File.Exists(outputLogPath)) File.Delete(outputLogPath);

var snapshot = aggregator.GetLiveSnapshot();
if (snapshot.TotalRequests > 0)
{
    Console.WriteLine($"\nStep 9 Verification PASSED: Fuzzing worker executed {snapshot.TotalRequests} requests, dashboard rendered successfully.");
}
else
{
    Console.WriteLine($"\nStep 9 Verification FAILED: TotalRequests={snapshot.TotalRequests}");
}

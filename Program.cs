using Accellware.ApiLoadTest.Engine;
using Accellware.ApiLoadTest.Models;

Console.WriteLine("Step 8: Testing EndpointFuzzingWorker (2 second fuzzing loop) ...");

var aggregator = new TelemetryAggregatorService();
var cts = new CancellationTokenSource();
var outputLogPath = Path.GetFullPath("fuzzing-metrics.jsonl");

var processingTask = aggregator.StartProcessingAsync(outputLogPath, cts.Token);

var vu = new VirtualUserContext { VirtualUserId = 1, AuthToken = null };

var mockEndpoints = new List<DiscoveredEndpoint>
{
    new() { HttpMethod = "GET", Path = "/get", RequiresAuthentication = false } // Using httpbin.org/get
};

// We will target httpbin.org for the loop, meaning it will actually make HTTP requests
// so we shouldn't spam it too hard, but 2 seconds for 1 VU is fine.
Console.WriteLine("Starting fuzzing worker for 2 seconds against https://httpbin.org/get...");

await EndpointFuzzingWorker.RunWorkerAsync(
    vu,
    baseUrl: "https://httpbin.org",
    endpoints: mockEndpoints,
    telemetryAggregator: aggregator,
    duration: TimeSpan.FromSeconds(2),
    ct: cts.Token
);

await aggregator.CompleteAndDrainAsync();

var snapshot = aggregator.GetLiveSnapshot();

Console.WriteLine($"[Worker Completed] Total Requests executed in 2s: {snapshot.TotalRequests}");
Console.WriteLine($"[Latency Breakdown ms] p50: {snapshot.P50LatencyMs} | p95: {snapshot.P95LatencyMs} | p99: {snapshot.P99LatencyMs} | Max: {snapshot.MaxLatencyMs}");

if (File.Exists(outputLogPath)) File.Delete(outputLogPath);

if (snapshot.TotalRequests > 0)
{
    Console.WriteLine("Step 8 Verification PASSED: Fuzzing worker successfully executed load loop.");
}
else
{
    Console.WriteLine($"Step 8 Verification FAILED: TotalRequests={snapshot.TotalRequests}");
}

using Accellware.ApiLoadTest.Engine;

Console.WriteLine("Step 3: Testing TelemetryAggregatorService and PhaseTimingHttpHandler (10 concurrent requests) ...");

var aggregator = new TelemetryAggregatorService();
var cts = new CancellationTokenSource();

var outputLogPath = Path.GetFullPath("./raw-metrics.jsonl");
if (File.Exists(outputLogPath))
{
    File.Delete(outputLogPath);
}

var processingTask = aggregator.StartProcessingAsync(outputLogPath, cts.Token);

var tasks = Enumerable.Range(0, 10).Select(async i =>
{
    using var request = new HttpRequestMessage(HttpMethod.Get, "https://example.com");
    var (response, telemetry) = await PhaseTimingHttpHandler.SendWithPhaseTimingAsync(request, cts.Token);
    aggregator.Enqueue(telemetry);
});

await Task.WhenAll(tasks);
await aggregator.CompleteAndDrainAsync();

var snapshot = aggregator.GetLiveSnapshot();

Console.WriteLine($"[Snapshot Summary] Total Requests: {snapshot.TotalRequests} | 2xx: {snapshot.TotalSuccess2xx} | 4xx: {snapshot.TotalErrors4xx} | 5xx: {snapshot.TotalErrors5xx} | Timeouts: {snapshot.TotalTimeouts}");
Console.WriteLine($"[Latency Percentiles ms] p50: {snapshot.P50LatencyMs} | p90: {snapshot.P90LatencyMs} | p95: {snapshot.P95LatencyMs} | p99: {snapshot.P99LatencyMs} | Max: {snapshot.MaxLatencyMs} | Avg: {snapshot.AvgLatencyMs}");
Console.WriteLine($"[Phase Averages ms] DNS: {snapshot.AvgDnsMs} | Connect: {snapshot.AvgConnectMs} | TLS: {snapshot.AvgTlsMs} | TTFB: {snapshot.AvgTtfbMs} | Download: {snapshot.AvgDownloadMs}");

int lineCount = 0;
if (File.Exists(outputLogPath))
{
    var lines = await File.ReadAllLinesAsync(outputLogPath);
    lineCount = lines.Length;
    Console.WriteLine($"[JSONL Verification] {outputLogPath} exists and contains {lineCount} lines.");
    if (lineCount > 0)
    {
        Console.WriteLine($"Sample JSONL line 1: {lines[0]}");
    }
}
else
{
    Console.WriteLine($"[JSONL Verification ERROR] {outputLogPath} does not exist!");
}

if (snapshot.TotalRequests == 10 && lineCount == 10)
{
    Console.WriteLine("Step 3 Verification PASSED: 10 requests executed, aggregated, and streamed to raw-metrics.jsonl successfully.");
}
else
{
    Console.WriteLine($"Step 3 Verification FAILED: Expected 10 requests and 10 JSONL lines, got {snapshot.TotalRequests} / {lineCount}");
}

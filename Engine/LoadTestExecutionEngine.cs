using Accellware.ApiLoadTest.Configuration;
using Accellware.ApiLoadTest.Models;

namespace Accellware.ApiLoadTest.Engine;

public sealed class LoadTestExecutionEngine
{
    private readonly TelemetryAggregatorService _telemetryAggregator;

    public LoadTestExecutionEngine(TelemetryAggregatorService telemetryAggregator)
    {
        _telemetryAggregator = telemetryAggregator;
    }

    public async Task RunLoadTestAsync(
        LoadTestConfig config,
        List<DiscoveredEndpoint> endpoints,
        List<VirtualUserContext> vus,
        CancellationToken externalCt = default)
    {
        using var testCts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        var duration = TimeSpan.FromSeconds(config.DurationSeconds);

        Console.CancelKeyPress += (sender, e) =>
        {
            e.Cancel = true; // Prevent immediate process kill
            if (!testCts.IsCancellationRequested)
            {
                testCts.Cancel();
                Console.WriteLine("\n[WARN] Ctrl+C received. Initiating graceful teardown (max 3s drain)...");
            }
        };

        var tasks = new List<Task>();

        if (config.TargetRps > 0)
        {
            // Target RPS mode (simplified)
            // Starts a single dispatcher loop hitting RPS
            // For now, we will map it to ConstantVUs if exact PeriodicTimer dispatch is not strictly enforced in basic loop.
            // But per prompt, we use PeriodicTimer.
            tasks.Add(RunTargetRpsAsync(config, endpoints, vus, duration, testCts.Token));
        }
        else if (config.Stages != null && config.Stages.Count > 0)
        {
            // Ramp Profile Mode
            tasks.Add(RunRampProfileAsync(config, endpoints, vus, testCts.Token));
        }
        else
        {
            // ConstantVUs mode
            int concurrency = Math.Min(config.Concurrency, vus.Count);
            for (int i = 0; i < concurrency; i++)
            {
                var vu = vus[i];
                tasks.Add(Task.Run(() => EndpointFuzzingWorker.RunWorkerAsync(vu, config.TargetUrl, endpoints, _telemetryAggregator, duration, testCts.Token)));
            }
        }

        try
        {
            // Wait for duration or cancellation
            await Task.WhenAll(tasks).WaitAsync(testCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Expected on Ctrl+C or timeout
        }
        finally
        {
            // Enforce 3-Second Drain Timeout
            if (!testCts.IsCancellationRequested)
            {
                testCts.Cancel();
            }

            try
            {
                await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            }
            catch
            {
                // Ignore timeout during drain
            }

            await _telemetryAggregator.CompleteAndDrainAsync().ConfigureAwait(false);
        }
    }

    private async Task RunTargetRpsAsync(LoadTestConfig config, List<DiscoveredEndpoint> endpoints, List<VirtualUserContext> vus, TimeSpan duration, CancellationToken ct)
    {
        // Simple Target RPS dispatcher
        var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(1000.0 / (config.TargetRps ?? 1)));
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        int vuIndex = 0;

        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
        {
            if (stopwatch.Elapsed > duration) break;
            
            var vu = vus[vuIndex % vus.Count];
            vuIndex++;

            // Fire and forget individual request dispatch
            _ = Task.Run(() => EndpointFuzzingWorker.RunWorkerAsync(vu, config.TargetUrl, endpoints, _telemetryAggregator, TimeSpan.Zero, ct));
        }
    }

    private async Task RunRampProfileAsync(LoadTestConfig config, List<DiscoveredEndpoint> endpoints, List<VirtualUserContext> vus, CancellationToken ct)
    {
        // Dynamic scaling loop
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var activeVuTasks = new List<Task>();
        double totalDuration = config.Stages?.Sum(s => s.DurationSeconds) ?? 0;

        while (stopwatch.Elapsed.TotalSeconds < totalDuration && !ct.IsCancellationRequested)
        {
            int targetVUs = StageScaleController.GetTargetVUs(config.Stages!, stopwatch.Elapsed.TotalSeconds);
            int currentVUs = activeVuTasks.Count(t => !t.IsCompleted);

            while (currentVUs < targetVUs && currentVUs < vus.Count)
            {
                var vu = vus[currentVUs];
                activeVuTasks.Add(Task.Run(() => EndpointFuzzingWorker.RunWorkerAsync(vu, config.TargetUrl, endpoints, _telemetryAggregator, TimeSpan.FromSeconds(totalDuration), ct)));
                currentVUs++;
            }

            await Task.Delay(1000, ct).ConfigureAwait(false);
        }

        await Task.WhenAll(activeVuTasks).ConfigureAwait(false);
    }
}

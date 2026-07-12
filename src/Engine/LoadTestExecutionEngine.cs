using System.Threading;
using Accellware.ApiLoadTest.Configuration;
using Accellware.ApiLoadTest.Models;
using Accellware.ApiLoadTest.Infrastructure;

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
                TestLogger.LogWarning("Ctrl+C received. Initiating graceful teardown (max 3s drain)...");
            }
        };

        TestLogger.LogInfo($"Starting load execution loop: Concurrency={config.Concurrency}, Duration={config.DurationSeconds}s, TargetRps={(config.TargetRps > 0 ? config.TargetRps.ToString() : "None")}");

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
                tasks.Add(Task.Run(() => EndpointFuzzingWorker.RunWorkerAsync(vu, config, endpoints, _telemetryAggregator, duration, testCts.Token)));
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
        int targetRps = config.TargetRps ?? 1;
        // Use a 10ms tick interval (or 1000/Rps if RPS < 100) to ensure smooth frequency and avoid OS clock resolution bottlenecks
        double intervalMs = Math.Max(1.0, Math.Min(15.0, 1000.0 / targetRps));
        var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(intervalMs));
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        
        long requestsDispatched = 0;
        int vuIndex = 0;
        int inFlight = 0;
        int maxInFlight = Math.Max(config.Concurrency * 10, targetRps * 5); // Safety limit against thread exhaustion if target server hangs

        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
        {
            if (stopwatch.Elapsed >= duration) break;

            long targetRequests = (long)(stopwatch.Elapsed.TotalSeconds * targetRps);
            long toDispatch = targetRequests - requestsDispatched;

            for (long i = 0; i < toDispatch; i++)
            {
                if (stopwatch.Elapsed >= duration) break;
                if (Volatile.Read(ref inFlight) >= maxInFlight) break; // Safety backpressure

                var vu = vus[vuIndex % vus.Count];
                vuIndex = (vuIndex + 1) % vus.Count;
                requestsDispatched++;

                Interlocked.Increment(ref inFlight);
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await EndpointFuzzingWorker.RunWorkerAsync(vu, config, endpoints, _telemetryAggregator, TimeSpan.Zero, ct).ConfigureAwait(false);
                    }
                    finally
                    {
                        Interlocked.Decrement(ref inFlight);
                    }
                });
            }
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
                activeVuTasks.Add(Task.Run(() => EndpointFuzzingWorker.RunWorkerAsync(vu, config, endpoints, _telemetryAggregator, TimeSpan.FromSeconds(totalDuration), ct)));
                currentVUs++;
            }

            await Task.Delay(1000, ct).ConfigureAwait(false);
        }

        await Task.WhenAll(activeVuTasks).ConfigureAwait(false);
    }
}

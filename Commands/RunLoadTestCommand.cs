using Spectre.Console.Cli;
using System.ComponentModel;
using Accellware.ApiLoadTest.Configuration;
using Accellware.ApiLoadTest.Engine;
using Accellware.ApiLoadTest.Models;
using Accellware.ApiLoadTest.Reporting;
using Accellware.ApiLoadTest.Exploring;

namespace Accellware.ApiLoadTest.Commands;

public class RunLoadTestCommand : AsyncCommand<RunLoadTestCommand.Settings>
{
    private readonly TelemetryAggregatorService _telemetryAggregator;
    private readonly LoadTestExecutionEngine _executionEngine;

    public RunLoadTestCommand(
        TelemetryAggregatorService telemetryAggregator,
        LoadTestExecutionEngine executionEngine)
    {
        _telemetryAggregator = telemetryAggregator;
        _executionEngine = executionEngine;
    }

    public class Settings : CommandSettings
    {
        [CommandOption("-u|--url <URL>")]
        [Description("Target base URL")]
        public string TargetUrl { get; set; } = string.Empty;

        [CommandOption("-s|--swagger <PATH_OR_URL>")]
        [Description("Path or URL to Swagger/OpenAPI definition")]
        public string? SwaggerPath { get; set; }

        [CommandOption("--credentials <CSV_PATH>")]
        [Description("Path to CSV containing credentials (username,password)")]
        public string? CredentialsCsvPath { get; set; }

        [CommandOption("-c|--concurrency <VUS>")]
        [Description("Number of concurrent Virtual Users")]
        public int Concurrency { get; set; } = 50;

        [CommandOption("-d|--duration <SECONDS>")]
        [Description("Test duration in seconds")]
        public int DurationSeconds { get; set; } = 60;

        [CommandOption("--rps <TARGET_RPS>")]
        [Description("Target Requests Per Second")]
        public int? TargetRps { get; set; }

        [CommandOption("--include-paths <PATHS>")]
        [Description("Comma-separated list of paths to include")]
        public string? IncludePathsRaw { get; set; }

        [CommandOption("--exclude-paths <PATHS>")]
        [Description("Comma-separated list of paths to exclude")]
        public string? ExcludePathsRaw { get; set; }

        [CommandOption("-o|--output-dir <PATH>")]
        [Description("Output directory for artifacts")]
        public string OutputDir { get; set; } = "./TestResults";

        [CommandOption("--sla-max-p95 <MS>")]
        [Description("SLA Max P95 Latency Threshold")]
        public double? SlaMaxP95Ms { get; set; }

        [CommandOption("--sla-max-error-rate <PCT>")]
        [Description("SLA Max Error Rate Percentage")]
        public double? SlaMaxErrorRatePct { get; set; }

        [CommandOption("--fail-on-sla")]
        [Description("Fail process with exit code 1 if SLA is violated")]
        public bool FailOnSla { get; set; }

        [CommandOption("--error-sample-rate <PCT>")]
        [Description("Percentage of 4xx/5xx errors to sample and save (0.01 to 100)")]
        public double ErrorSampleRatePercent { get; set; } = 0.5;

        [CommandOption("--shift-headers <BOOL>")]
        [Description("Enable shifting/randomizing load testing headers (User-Agent, X-Forwarded-For) to bypass WAF/flood protections")]
        public bool? ShiftHeaders { get; set; }

        [CommandOption("--randomize-user-agent <BOOL>")]
        [Description("Randomize User-Agent header for each request")]
        public bool? RandomizeUserAgent { get; set; }

        [CommandOption("--randomize-x-forwarded-for <BOOL>")]
        [Description("Include randomized X-Forwarded-For and X-Real-IP headers for each request")]
        public bool? RandomizeXForwardedFor { get; set; }
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.TargetUrl))
        {
            Spectre.Console.AnsiConsole.MarkupLine("[bold red]Error: Target URL (-u) is required.[/]");
            return 1;
        }

        if (settings.ErrorSampleRatePercent < 0.01 || settings.ErrorSampleRatePercent > 100.0)
        {
            Spectre.Console.AnsiConsole.MarkupLine("[bold red]Error: --error-sample-rate must be a percentage between 0.01 and 100.[/]");
            return 1;
        }

        var config = new LoadTestConfig
        {
            TargetUrl = settings.TargetUrl.TrimEnd('/'),
            Concurrency = settings.Concurrency,
            DurationSeconds = settings.DurationSeconds,
            TargetRps = settings.TargetRps,
            IncludePaths = string.IsNullOrWhiteSpace(settings.IncludePathsRaw) ? new List<string> { "/**" } : settings.IncludePathsRaw.Split(',').Select(s => s.Trim()).ToList(),
            ExcludePaths = string.IsNullOrWhiteSpace(settings.ExcludePathsRaw) ? new List<string>() : settings.ExcludePathsRaw.Split(',').Select(s => s.Trim()).ToList(),
            SlaRules = new List<SlaRule>(),
            ErrorSampleRatePercent = settings.ErrorSampleRatePercent,
            ShiftHeaders = settings.ShiftHeaders ?? true,
            RandomizeUserAgent = settings.RandomizeUserAgent ?? true,
            RandomizeXForwardedFor = settings.RandomizeXForwardedFor ?? true
        };
        _telemetryAggregator.ErrorSampleRatePercent = config.ErrorSampleRatePercent;

        if (settings.SlaMaxP95Ms.HasValue)
            config.SlaRules.Add(new SlaRule { TargetMetric = "p95", Operator = "<=", ThresholdValue = settings.SlaMaxP95Ms.Value });
        if (settings.SlaMaxErrorRatePct.HasValue)
            config.SlaRules.Add(new SlaRule { TargetMetric = "ErrorRate", Operator = "<=", ThresholdValue = settings.SlaMaxErrorRatePct.Value });

        List<DiscoveredEndpoint> endpoints = new();
        if (!string.IsNullOrWhiteSpace(settings.SwaggerPath))
        {
            endpoints = await SwaggerParserService.ParseAndDiscoverAsync(settings.SwaggerPath, config.IncludePaths, config.ExcludePaths, config: config, ct: CancellationToken.None);
        }
        else
        {
            endpoints.Add(new DiscoveredEndpoint { HttpMethod = "GET", Path = "/", RequiresAuthentication = false });
            if (!string.IsNullOrWhiteSpace(settings.IncludePathsRaw) || !string.IsNullOrWhiteSpace(settings.ExcludePathsRaw))
            {
                endpoints = EndpointFilterService.FilterEndpoints(endpoints, config.IncludePaths, config.ExcludePaths);
            }
        }

        if (endpoints.Count == 0)
        {
            Spectre.Console.AnsiConsole.MarkupLine("[bold yellow]Warning: 0 active endpoints found. Halting process.[/]");
            return 1;
        }

        var vus = new List<VirtualUserContext>();
        for (int i = 0; i < config.Concurrency; i++)
        {
            vus.Add(new VirtualUserContext { VirtualUserId = i + 1 });
        }

        if (!string.IsNullOrWhiteSpace(settings.CredentialsCsvPath))
        {
            var credentials = AuthenticationService.LoadCredentialsFromCsv(settings.CredentialsCsvPath);
            AuthenticationService.AssignCredentialsRoundRobin(vus, credentials);
            await AuthenticationService.AuthenticateVirtualUsersAsync(vus, config.TargetUrl, endpoints, config: config, telemetryAggregator: _telemetryAggregator, ct: CancellationToken.None);
        }

        using var appCts = new CancellationTokenSource();
        var startTime = DateTimeOffset.UtcNow;
        string timestampDir = startTime.ToString("yyyyMMdd_HHmmss");
        string finalOutputDir = Path.Combine(Path.GetFullPath(settings.OutputDir), timestampDir);
        string rawMetricsPath = Path.Combine(Path.GetTempPath(), $"raw-metrics-{timestampDir}.jsonl");

        var processingTask = _telemetryAggregator.StartProcessingAsync(rawMetricsPath, appCts.Token);
        var uiTask = Task.Run(() => TerminalDashboardRenderer.StartLiveDashboardAsync(_telemetryAggregator, config, startTime, appCts.Token));

        await _executionEngine.RunLoadTestAsync(config, endpoints, vus, appCts.Token);

        if (!appCts.IsCancellationRequested) appCts.Cancel();
        try { await uiTask; } catch { }
        await _telemetryAggregator.CompleteAndDrainAsync();

        var snapshot = _telemetryAggregator.GetLiveSnapshot();

        var report = new LoadTestSummaryReport
        {
            Metadata = new TestMetadata(
                ProjectName: "Accellware.ApiLoadTest",
                TimestampIso: startTime.ToString("O"),
                TargetUrl: config.TargetUrl,
                ConcurrencyMode: config.TargetRps.HasValue ? "TargetRPS" : "ConstantVUs",
                DurationSeconds: config.DurationSeconds,
                TotalVirtualUsers: config.Concurrency,
                IncludedPaths: config.IncludePaths,
                ExcludedPaths: config.ExcludePaths),
            Summary = new OverallMetrics(
                TotalRequests: snapshot.TotalRequests,
                TotalErrors: snapshot.TotalErrors4xx + snapshot.TotalErrors5xx + snapshot.TotalTimeouts,
                ErrorRatePercent: snapshot.TotalRequests > 0 ? ((snapshot.TotalErrors4xx + snapshot.TotalErrors5xx + snapshot.TotalTimeouts) * 100.0 / snapshot.TotalRequests) : 0,
                RpsAvg: snapshot.CurrentRps,
                RpsPeak: snapshot.CurrentRps,
                LatencyPercentiles: new LatencyPercentilesMs(snapshot.P50LatencyMs, snapshot.P90LatencyMs, snapshot.P95LatencyMs, snapshot.P99LatencyMs, snapshot.MaxLatencyMs)),
            PhaseBreakdown = new PhaseTimingAveragesMs(snapshot.AvgDnsMs, snapshot.AvgConnectMs, snapshot.AvgTlsMs, snapshot.AvgTtfbMs, snapshot.AvgDownloadMs),
            Endpoints = _telemetryAggregator.GetEndpointBreakdowns(),
            SlaResults = new SlaEvaluationResult(true, new List<SlaEvaluation>()),
            TimeSeries = _telemetryAggregator.GetTimeSeries(),
            ErrorSamples = _telemetryAggregator.GetErrorSamples()
        };

        var slaResult = SlaEvaluationService.Evaluate(config, report.Summary);
        report = report with { SlaResults = slaResult };

        await ArtifactExporterService.ExportAllArtifactsAsync(report, rawMetricsPath, finalOutputDir, CancellationToken.None);

        Spectre.Console.AnsiConsole.MarkupLine("\n[bold]Load Test Completed[/]");
        if (!slaResult.AllPassed)
        {
            Spectre.Console.AnsiConsole.MarkupLine("[bold red][[SLA VIOLATION]] One or more SLA thresholds were exceeded![/]");
            foreach (var eval in slaResult.Evaluations.Where(e => !e.Passed))
            {
                Spectre.Console.AnsiConsole.MarkupLine($"[bold red] -> {eval.RuleName} | Actual: {eval.ActualValue:F2}[/]");
            }

            if (settings.FailOnSla)
            {
                Spectre.Console.AnsiConsole.MarkupLine("[bold red]FATAL: SLA verification failed under strict CI/CD mode (--fail-on-sla). Terminating build with ExitCode = 1.[/]");
                return 1;
            }
        }
        else
        {
            Spectre.Console.AnsiConsole.MarkupLine("[bold green]All SLA validations passed.[/]");
        }

        if (report.ErrorSamples is not null && report.ErrorSamples.Count > 0)
        {
            Spectre.Console.AnsiConsole.MarkupLine($"[bold yellow]Captured {report.ErrorSamples.Count} error sample(s) at {config.ErrorSampleRatePercent}% sampling rate. Saved to error-samples.json[/]");
        }

        Console.WriteLine($"Artifacts saved to: {finalOutputDir}");
        return 0;
    }
}

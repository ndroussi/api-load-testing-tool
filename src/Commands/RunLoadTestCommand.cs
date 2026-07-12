using Spectre.Console.Cli;
using System.ComponentModel;
using Accellware.ApiLoadTest.Configuration;
using Accellware.ApiLoadTest.Engine;
using Accellware.ApiLoadTest.Models;
using Accellware.ApiLoadTest.Reporting;
using Accellware.ApiLoadTest.Exploring;
using Accellware.ApiLoadTest.Infrastructure;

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
        [Description("Path to CSV containing credentials (expected format: username,password or username,password,role per line. Lines starting with # are ignored)")]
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

        [CommandOption("-v|--verbose")]
        [Description("Verbose log output (INFO level)")]
        public bool Verbose { get; set; }

        public bool VeryVerbose { get; set; }
        public bool InsanelyVerbose { get; set; }

        [CommandOption("--verbosity <LEVEL>")]
        [Description("Explicit verbosity level: None (or Default), Verbose (or INFO), VeryVerbose (or DEBUG), InsanelyVerbose (or TRACE)")]
        public string? VerbosityLevelStr { get; set; }

        public int GetVerbosityLevel()
        {
            if (!string.IsNullOrWhiteSpace(VerbosityLevelStr))
            {
                if (int.TryParse(VerbosityLevelStr, out int intVal)) return Math.Clamp(intVal, 0, 3);
                if (VerbosityLevelStr.Equals("TRACE", StringComparison.OrdinalIgnoreCase) || VerbosityLevelStr.Equals("InsanelyVerbose", StringComparison.OrdinalIgnoreCase) || VerbosityLevelStr.Equals("insane", StringComparison.OrdinalIgnoreCase)) return 3;
                if (VerbosityLevelStr.Equals("DEBUG", StringComparison.OrdinalIgnoreCase) || VerbosityLevelStr.Equals("VeryVerbose", StringComparison.OrdinalIgnoreCase) || VerbosityLevelStr.Equals("very", StringComparison.OrdinalIgnoreCase)) return 2;
                if (VerbosityLevelStr.Equals("INFO", StringComparison.OrdinalIgnoreCase) || VerbosityLevelStr.Equals("Verbose", StringComparison.OrdinalIgnoreCase)) return 1;
                return 0;
            }
            if (InsanelyVerbose) return 3;
            if (VeryVerbose) return 2;
            if (Verbose) return 1;
            return 0;
        }
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings)
    {
        int verbosityLevel = settings.GetVerbosityLevel();
        string tempRawLogPath = Path.Combine(Path.GetTempPath(), $"raw-log-{DateTimeOffset.UtcNow:yyyyMMdd_HHmmss}.log");
        string tempAppLogPath = Path.Combine(Path.GetTempPath(), $"app-log-{DateTimeOffset.UtcNow:yyyyMMdd_HHmmss}.log");
        TestLogger.Initialize(tempRawLogPath, verbosityLevel, tempAppLogPath);
        TestLogger.LogInfo($"Initializing Accellware API Load Test CLI. Verbosity: {TestLogger.GetVerbosityName(verbosityLevel)}");

        try
        {
            if (string.IsNullOrWhiteSpace(settings.TargetUrl))
            {
                TestLogger.LogError("Target URL (-u) is required.");
                return 1;
            }

            if (settings.ErrorSampleRatePercent < 0.01 || settings.ErrorSampleRatePercent > 100.0)
            {
                TestLogger.LogError("--error-sample-rate must be a percentage between 0.01 and 100.");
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
                TestLogger.LogWarning("0 active endpoints found. Halting process.");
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
                    ExcludedPaths: config.ExcludePaths,
                    VerbosityLevel: TestLogger.GetVerbosityName(verbosityLevel),
                    RawLogPath: "raw.log",
                    AppLogPath: "app.log"),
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

            TestLogger.LogInfo("Load Test Completed");
            if (!slaResult.AllPassed)
            {
                TestLogger.LogError("[SLA VIOLATION] One or more SLA thresholds were exceeded!");
                foreach (var eval in slaResult.Evaluations.Where(e => !e.Passed))
                {
                    TestLogger.LogError($" -> {eval.RuleName} | Actual: {eval.ActualValue:F2}");
                }

                if (settings.FailOnSla)
                {
                    TestLogger.LogError("FATAL: SLA verification failed under strict CI/CD mode (--fail-on-sla). Terminating build with ExitCode = 1.");
                    await TestLogger.CompleteAndDrainAsync();
                    SyncFinalLogFiles(finalOutputDir, report.Metadata);
                    return 1;
                }
            }
            else
            {
                TestLogger.LogInfo("All SLA validations passed.");
            }

            if (report.ErrorSamples is not null && report.ErrorSamples.Count > 0)
            {
                TestLogger.LogWarning($"Captured {report.ErrorSamples.Count} error sample(s) at {config.ErrorSampleRatePercent}% sampling rate. Saved to error-samples.json");
            }

            TestLogger.LogInfo($"Artifacts, app log (app.log), and raw log saved to: {finalOutputDir}");
            await TestLogger.CompleteAndDrainAsync();
            SyncFinalLogFiles(finalOutputDir, report.Metadata);
            return 0;
        }
        catch (Exception ex)
        {
            TestLogger.LogAppException("Fatal exception during load test execution", ex);
            await TestLogger.CompleteAndDrainAsync();
            return 1;
        }
    }

    private static void SyncFinalLogFiles(string outputDir, TestMetadata metadata)
    {
        try
        {
            if (!Directory.Exists(outputDir)) Directory.CreateDirectory(outputDir);
            if (!string.IsNullOrEmpty(TestLogger.LogFilePath) && File.Exists(TestLogger.LogFilePath))
            {
                File.Copy(TestLogger.LogFilePath, Path.Combine(outputDir, metadata.RawLogPath), overwrite: true);
                File.Copy(TestLogger.LogFilePath, Path.Combine(outputDir, "execution.log"), overwrite: true);
            }
            if (!string.IsNullOrEmpty(TestLogger.AppLogFilePath) && File.Exists(TestLogger.AppLogFilePath))
            {
                File.Copy(TestLogger.AppLogFilePath, Path.Combine(outputDir, metadata.AppLogPath), overwrite: true);
            }
        }
        catch { }
    }
}

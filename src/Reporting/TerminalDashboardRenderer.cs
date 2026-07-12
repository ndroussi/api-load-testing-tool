using Spectre.Console;
using Accellware.ApiLoadTest.Configuration;
using Accellware.ApiLoadTest.Engine;
using Accellware.ApiLoadTest.Models;
using Accellware.ApiLoadTest.Infrastructure;

namespace Accellware.ApiLoadTest.Reporting;

public static class TerminalDashboardRenderer
{
    public static async Task StartLiveDashboardAsync(
        TelemetryAggregatorService telemetryAggregator,
        LoadTestConfig config,
        DateTimeOffset startTime,
        CancellationToken ct)
    {
        var targetDuration = TimeSpan.FromSeconds(config.DurationSeconds);
        TestLogger.IsDashboardActive = true;

        try
        {
            await AnsiConsole.Live(new Text("Initializing Dashboard..."))
                .AutoClear(false)
                .Overflow(VerticalOverflow.Ellipsis)
                .Cropping(VerticalOverflowCropping.Bottom)
                .StartAsync(async ctx =>
                {
                    while (!ct.IsCancellationRequested)
                    {
                        try
                        {
                            var elapsed = DateTimeOffset.UtcNow - startTime;
                            if (elapsed > targetDuration) elapsed = targetDuration;
                            
                            var snapshot = telemetryAggregator.GetLiveSnapshot();

                            var layout = new Grid()
                                .AddColumn(new GridColumn().PadRight(2))
                                .AddColumn(new GridColumn().PadRight(2))
                                .AddColumn(new GridColumn());

                            layout.AddRow(
                                new Panel(new Markup($"[bold cyan]Target:[/]\n{config.TargetUrl}")).Expand(),
                                new Panel(new Markup($"[bold cyan]Config:[/]\nVUs: {config.Concurrency}\nDuration: {config.DurationSeconds}s\nLog: [yellow]{TestLogger.GetVerbosityName(TestLogger.VerbosityLevel)}[/]")).Expand(),
                                new Panel(new Markup($"[bold cyan]Status:[/]\nElapsed: {elapsed:mm\\:ss} / {targetDuration:mm\\:ss}\nRPS: [green]{snapshot.CurrentRps:N2}[/]")).Expand()
                            );

                        var metricsGrid = new Grid()
                            .AddColumn(new GridColumn().PadRight(4))
                            .AddColumn(new GridColumn().PadRight(4))
                            .AddColumn(new GridColumn());

                        metricsGrid.AddRow(
                            new Markup("[bold yellow]Latency Percentiles[/]\n" +
                                       $"p50: {snapshot.P50LatencyMs:N2} ms\n" +
                                       $"p90: {snapshot.P90LatencyMs:N2} ms\n" +
                                       $"p95: {snapshot.P95LatencyMs:N2} ms\n" +
                                       $"p99: {snapshot.P99LatencyMs:N2} ms\n" +
                                       $"Max: {snapshot.MaxLatencyMs:N2} ms\n" +
                                       $"Avg: {snapshot.AvgLatencyMs:N2} ms"),
                            new Markup("[bold magenta]Phase Averages[/]\n" +
                                       $"DNS: {snapshot.AvgDnsMs:N2} ms\n" +
                                       $"Connect: {snapshot.AvgConnectMs:N2} ms\n" +
                                       $"TLS: {snapshot.AvgTlsMs:N2} ms\n" +
                                       $"TTFB: {snapshot.AvgTtfbMs:N2} ms\n" +
                                       $"Download: {snapshot.AvgDownloadMs:N2} ms"),
                            new Markup("[bold green]Status Codes[/]\n" +
                                       $"Total Req: {snapshot.TotalRequests}\n" +
                                       $"2xx: [green]{snapshot.TotalSuccess2xx}[/]\n" +
                                       $"4xx: [yellow]{snapshot.TotalErrors4xx}[/]\n" +
                                       $"5xx: [red]{snapshot.TotalErrors5xx}[/]\n" +
                                       $"Timeouts: [red]{snapshot.TotalTimeouts}[/]\n" +
                                       $"Samples: [yellow]{snapshot.TotalErrorSamples}[/]")
                        );

                        var mainPanel = new Panel(
                            new Rows(
                                new Rule("[bold blue]Accellware.ApiLoadTest Live Dashboard[/]").LeftJustified(),
                                layout,
                                new Rule().RuleStyle("grey"),
                                metricsGrid
                            )
                        ).Expand().Border(BoxBorder.Rounded);

                        ctx.UpdateTarget(mainPanel);
                        
                        await Task.Delay(500, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception)
                    {
                        // Ignore UI loop errors to prevent crashing load engine
                        await Task.Delay(500, ct).ConfigureAwait(false);
                    }
                }
            });
        }
        finally
        {
            TestLogger.IsDashboardActive = false;
        }
    }
}

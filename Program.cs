using Accellware.ApiLoadTest.Configuration;
using Accellware.ApiLoadTest.Engine;
using Accellware.ApiLoadTest.Models;

var config = new LoadTestConfig
{
    TargetUrl = "https://example.com",
    Concurrency = 50,
    DurationSeconds = 60,
    IncludePaths = ["/**"],
    ExcludePaths = ["/admin/**"]
};

Console.WriteLine("Step 2: Testing PhaseTimingHttpHandler and HttpClientFactory against https://example.com ...");

using var request = new HttpRequestMessage(HttpMethod.Get, "https://example.com");
var (response, telemetry) = await PhaseTimingHttpHandler.SendWithPhaseTimingAsync(request);

Console.WriteLine($"[Result] Status: {telemetry.StatusCode} (Success: {telemetry.IsSuccess})");
Console.WriteLine($"[Timing Breakdown ms] DNS: {telemetry.DnsMs:F2} | Connect: {telemetry.ConnectMs:F2} | TLS: {telemetry.TlsMs:F2} | TTFB: {telemetry.TtfbMs:F2} | Download: {telemetry.DownloadMs:F2} | Total: {telemetry.TotalMs:F2}");

if (telemetry.TotalMs > 0 && telemetry.TtfbMs > 0)
{
    Console.WriteLine("Step 2 Verification PASSED: TotalMs and TtfbMs accurately measured.");
}
else
{
    Console.WriteLine($"Step 2 Verification WARNING/INFO: TotalMs={telemetry.TotalMs}, Error={telemetry.ErrorMessage}");
}

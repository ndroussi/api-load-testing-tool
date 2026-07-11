using System.Diagnostics;
using System.Net.Sockets;
using Accellware.ApiLoadTest.Models;
using Accellware.ApiLoadTest.Infrastructure;

namespace Accellware.ApiLoadTest.Engine;

public sealed class SocketTimingMilestones
{
    public double DnsMs { get; set; }
    public double ConnectMs { get; set; }
    public double TlsMs { get; set; }
}

public static class PhaseTimingHttpHandler
{
    private static readonly AsyncLocal<SocketTimingMilestones?> _currentMilestones = new();

    public static SocketTimingMilestones? CurrentMilestones
    {
        get => _currentMilestones.Value;
        set => _currentMilestones.Value = value;
    }

    public static async Task<(HttpResponseMessage? Response, RequestTelemetryRecord Telemetry)> SendWithPhaseTimingAsync(
        HttpRequestMessage request, bool bufferResponse = false, CancellationToken ct = default)
    {
        var milestones = new SocketTimingMilestones();
        CurrentMilestones = milestones;
        long startTimestamp = Stopwatch.GetTimestamp();

        try
        {
            if (TestLogger.VerbosityLevel >= 3)
            {
                TestLogger.LogTrace($"HTTP Send -> {request.Method} {request.RequestUri}");
            }

            var client = HttpClientFactory.GetClient();
            var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            long headersReceivedTimestamp = Stopwatch.GetTimestamp();

            double rawTtfbMs = Stopwatch.GetElapsedTime(startTimestamp, headersReceivedTimestamp).TotalMilliseconds;
            double socketSetupMs = milestones.DnsMs + milestones.ConnectMs + milestones.TlsMs;
            double ttfbMs = rawTtfbMs >= socketSetupMs && socketSetupMs > 0 ? rawTtfbMs - socketSetupMs : rawTtfbMs;

            long downloadStartTimestamp = Stopwatch.GetTimestamp();
            if (bufferResponse)
            {
                await response.Content.LoadIntoBufferAsync().ConfigureAwait(false);
            }
            else
            {
                await response.Content.CopyToAsync(Stream.Null, ct).ConfigureAwait(false);
            }
            long downloadEndTimestamp = Stopwatch.GetTimestamp();

            double downloadMs = Stopwatch.GetElapsedTime(downloadStartTimestamp, downloadEndTimestamp).TotalMilliseconds;
            double totalMs = Stopwatch.GetElapsedTime(startTimestamp, downloadEndTimestamp).TotalMilliseconds;

            var telemetry = new RequestTelemetryRecord
            {
                TimestampEpochMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                HttpMethod = request.Method.Method,
                EndpointPath = request.RequestUri?.PathAndQuery ?? string.Empty,
                StatusCode = (int)response.StatusCode,
                IsSuccess = response.IsSuccessStatusCode,
                ErrorMessage = null,
                DnsMs = milestones.DnsMs,
                ConnectMs = milestones.ConnectMs,
                TlsMs = milestones.TlsMs,
                TtfbMs = ttfbMs,
                DownloadMs = downloadMs,
                TotalMs = totalMs
            };

            if (TestLogger.VerbosityLevel >= 3)
            {
                TestLogger.LogTrace($"HTTP Resp <- {(int)response.StatusCode} {request.RequestUri} ({totalMs:F2}ms | DNS: {milestones.DnsMs:F2}ms, Conn: {milestones.ConnectMs:F2}ms, TLS: {milestones.TlsMs:F2}ms, TTFB: {ttfbMs:F2}ms)");
            }
            else if (!response.IsSuccessStatusCode && TestLogger.VerbosityLevel >= 2)
            {
                TestLogger.LogDebug($"HTTP Error <- {(int)response.StatusCode} {request.Method} {request.RequestUri} ({totalMs:F2}ms)");
            }

            return (response, telemetry);
        }
        catch (Exception ex) when (ex is HttpRequestException or SocketException or TaskCanceledException or TimeoutException)
        {
            long errTimestamp = Stopwatch.GetTimestamp();
            double totalMs = Stopwatch.GetElapsedTime(startTimestamp, errTimestamp).TotalMilliseconds;

            var telemetry = new RequestTelemetryRecord
            {
                TimestampEpochMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                HttpMethod = request.Method.Method,
                EndpointPath = request.RequestUri?.PathAndQuery ?? string.Empty,
                StatusCode = ex is TaskCanceledException or TimeoutException ? 504 : 0,
                IsSuccess = false,
                ErrorMessage = ex.Message,
                DnsMs = milestones.DnsMs,
                ConnectMs = milestones.ConnectMs,
                TlsMs = milestones.TlsMs,
                TtfbMs = 0,
                DownloadMs = 0,
                TotalMs = totalMs
            };

            if (TestLogger.VerbosityLevel >= 2)
            {
                TestLogger.LogDebug($"HTTP Exception on {request.Method} {request.RequestUri}: {ex.Message}");
            }

            return (null, telemetry);
        }
        finally
        {
            CurrentMilestones = null;
        }
    }
}

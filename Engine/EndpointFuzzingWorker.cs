using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Accellware.ApiLoadTest.Exploring;
using Accellware.ApiLoadTest.Models;

namespace Accellware.ApiLoadTest.Engine;

public static class EndpointFuzzingWorker
{
    private static readonly JsonSerializerOptions _jsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static async Task RunWorkerAsync(
        VirtualUserContext vu,
        string baseUrl,
        List<DiscoveredEndpoint> endpoints,
        TelemetryAggregatorService telemetryAggregator,
        TimeSpan duration,
        CancellationToken ct)
    {
        if (endpoints is null || endpoints.Count == 0) return;

        var stopwatch = Stopwatch.StartNew();
        var random = new Random(Guid.NewGuid().GetHashCode() ^ vu.VirtualUserId);

        while (!ct.IsCancellationRequested)
        {
            await ExecuteSingleRequestAsync(vu, baseUrl, endpoints, telemetryAggregator, random, ct).ConfigureAwait(false);

            if (duration == TimeSpan.Zero || stopwatch.Elapsed >= duration)
            {
                break;
            }
        }
    }

    private static async Task ExecuteSingleRequestAsync(
        VirtualUserContext vu,
        string baseUrl,
        List<DiscoveredEndpoint> endpoints,
        TelemetryAggregatorService telemetryAggregator,
        Random random,
        CancellationToken ct)
    {
        var endpoint = endpoints[random.Next(endpoints.Count)];
        string interpolatedPath = FuzzingGeneratorService.InterpolateUrlPath(endpoint.Path, vu.EntityCache);

        string requestUrl = interpolatedPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                            interpolatedPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? interpolatedPath
            : new Uri(new Uri(baseUrl.TrimEnd('/') + "/"), interpolatedPath.TrimStart('/')).ToString();

        var method = new HttpMethod(endpoint.HttpMethod.ToUpperInvariant());
        using var request = new HttpRequestMessage(method, requestUrl);

        if (endpoint.RequiresAuthentication && !string.IsNullOrWhiteSpace(vu.AuthToken))
        {
            if (vu.AuthToken.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", vu.AuthToken.Substring(7).Trim());
            }
            else
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", vu.AuthToken.Trim());
            }
        }

        if ((method == HttpMethod.Post || method == HttpMethod.Put) && endpoint.RequestBodySchema is not null)
        {
            var payloadDict = FuzzingGeneratorService.GeneratePayload(endpoint.RequestBodySchema, vu.EntityCache);
            string jsonPayload = JsonSerializer.Serialize(payloadDict, _jsonOptions);
            request.Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
        }

        bool needsBuffering = true;
        var (response, telemetry) = await PhaseTimingHttpHandler.SendWithPhaseTimingAsync(request, needsBuffering, ct).ConfigureAwait(false);
        telemetryAggregator.Enqueue(telemetry);

        if (response is not null && response.IsSuccessStatusCode && needsBuffering)
        {
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            vu.EntityCache.ExtractAndCacheFromResponse(body);
        }
    }
}

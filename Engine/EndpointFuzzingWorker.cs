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

        while (stopwatch.Elapsed < duration && !ct.IsCancellationRequested)
        {
            var endpoint = endpoints[random.Next(endpoints.Count)];
            string interpolatedPath = FuzzingGeneratorService.InterpolateUrlPath(endpoint.Path, vu.EntityCache);

            // Construct full URL
            string requestUrl = interpolatedPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                                interpolatedPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                ? interpolatedPath
                : new Uri(new Uri(baseUrl.TrimEnd('/') + "/"), interpolatedPath.TrimStart('/')).ToString();

            var method = new HttpMethod(endpoint.HttpMethod.ToUpperInvariant());
            using var request = new HttpRequestMessage(method, requestUrl);

            // Set Auth Header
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

            // Generate Payload for POST/PUT
            if ((method == HttpMethod.Post || method == HttpMethod.Put) && endpoint.RequestBodySchema is not null)
            {
                var payloadDict = FuzzingGeneratorService.GeneratePayload(endpoint.RequestBodySchema, vu.EntityCache);
                string jsonPayload = JsonSerializer.Serialize(payloadDict, _jsonOptions);
                request.Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
            }

            // Append Query Parameters (if not in path)
            // Simplified: we interpolate parameters inside the path if they are `{param}`. If query, we append them randomly.
            // But per spec, we only focus heavily on path and body right now.

            // We must set bufferResponse = true because we need to extract entities from the response body.
            // However, NFR-2 limits allocations. For strict performance, we could skip extraction on GETs.
            // We'll buffer it because we want to call ExtractAndCacheFromResponse.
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
}

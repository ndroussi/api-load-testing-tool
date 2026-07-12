using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.OpenApi.Models;
using Accellware.ApiLoadTest.Configuration;
using Accellware.ApiLoadTest.Exploring;
using Accellware.ApiLoadTest.Models;

namespace Accellware.ApiLoadTest.Engine;

public static class EndpointFuzzingWorker
{
    private static readonly JsonSerializerOptions _jsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static async Task RunWorkerAsync(
        VirtualUserContext vu,
        LoadTestConfig config,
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
            await ExecuteSingleRequestAsync(vu, config, endpoints, telemetryAggregator, random, ct).ConfigureAwait(false);

            if (duration == TimeSpan.Zero || stopwatch.Elapsed >= duration)
            {
                break;
            }
        }
    }

    private static async Task ExecuteSingleRequestAsync(
        VirtualUserContext vu,
        LoadTestConfig config,
        List<DiscoveredEndpoint> endpoints,
        TelemetryAggregatorService telemetryAggregator,
        Random random,
        CancellationToken ct)
    {
        string baseUrl = config.TargetUrl;
        var endpoint = endpoints[random.Next(endpoints.Count)];
        string interpolatedPath = FuzzingGeneratorService.InterpolateUrlPath(endpoint.Path, vu.EntityCache);

        if (endpoint.Parameters is not null && endpoint.Parameters.Count > 0)
        {
            var queryParams = new List<string>();
            foreach (var param in endpoint.Parameters)
            {
                if (param.In == ParameterLocation.Query)
                {
                    if (param.Required || param.Name.Equals("culture", StringComparison.OrdinalIgnoreCase) ||
                        param.Name.Equals("lang", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!interpolatedPath.Contains($"?{param.Name}=", StringComparison.OrdinalIgnoreCase) &&
                            !interpolatedPath.Contains($"&{param.Name}=", StringComparison.OrdinalIgnoreCase))
                        {
                            var val = FuzzingGeneratorService.GenerateValueForParameter(param, vu.EntityCache);
                            if (val is not null)
                            {
                                queryParams.Add($"{Uri.EscapeDataString(param.Name)}={Uri.EscapeDataString(val.ToString() ?? string.Empty)}");
                            }
                        }
                    }
                }
            }
            if (queryParams.Count > 0)
            {
                string separator = interpolatedPath.Contains('?') ? "&" : "?";
                interpolatedPath = $"{interpolatedPath}{separator}{string.Join("&", queryParams)}";
            }
        }

        string requestUrl = interpolatedPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                            interpolatedPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? interpolatedPath
            : new Uri(new Uri(baseUrl.TrimEnd('/') + "/"), interpolatedPath.TrimStart('/')).ToString();

        var method = new HttpMethod(endpoint.HttpMethod.ToUpperInvariant());
        using var request = new HttpRequestMessage(method, requestUrl);

        if (endpoint.Parameters is not null && endpoint.Parameters.Count > 0)
        {
            foreach (var param in endpoint.Parameters)
            {
                if (param.In == ParameterLocation.Header)
                {
                    if (param.Required || param.Name.Equals("culture", StringComparison.OrdinalIgnoreCase) ||
                        param.Name.Equals("accept-language", StringComparison.OrdinalIgnoreCase))
                    {
                        var val = FuzzingGeneratorService.GenerateValueForParameter(param, vu.EntityCache);
                        if (val is not null)
                        {
                            request.Headers.TryAddWithoutValidation(param.Name, val.ToString());
                        }
                    }
                }
            }
        }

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

        string? jsonPayload = null;
        if ((method == HttpMethod.Post || method == HttpMethod.Put) && endpoint.RequestBodySchema is not null)
        {
            var payloadDict = FuzzingGeneratorService.GeneratePayload(endpoint.RequestBodySchema, vu.EntityCache);
            jsonPayload = JsonSerializer.Serialize(payloadDict, _jsonOptions);
            request.Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
        }

        HeaderShiftService.ApplyShiftHeaders(request, config, random);
        bool needsBuffering = true;
        var (response, telemetry) = await PhaseTimingHttpHandler.SendWithPhaseTimingAsync(request, needsBuffering, ct).ConfigureAwait(false);
        telemetryAggregator.Enqueue(telemetry);

        if (response is not null && response.IsSuccessStatusCode && needsBuffering)
        {
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            vu.EntityCache.ExtractAndCacheFromResponse(body);
        }
        else if (!telemetry.IsSuccess && (telemetry.StatusCode >= 400 || telemetry.ErrorMessage is not null))
        {
            if (telemetryAggregator.ShouldSampleError())
            {
                string? responseBody = null;
                if (response is not null)
                {
                    try
                    {
                        responseBody = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    }
                    catch { }
                }

                var sample = new ErrorSampleRecord(
                    TimestampEpochMs: telemetry.TimestampEpochMs,
                    TimestampIso: DateTimeOffset.FromUnixTimeMilliseconds(telemetry.TimestampEpochMs).ToString("O"),
                    VirtualUserId: vu.VirtualUserId,
                    HttpMethod: telemetry.HttpMethod,
                    EndpointPath: telemetry.EndpointPath,
                    RequestUrl: requestUrl,
                    StatusCode: telemetry.StatusCode,
                    ErrorMessage: telemetry.ErrorMessage ?? (response is not null ? response.ReasonPhrase : null),
                    RequestBody: jsonPayload,
                    ResponseBody: responseBody
                );
                telemetryAggregator.EnqueueErrorSample(sample);
            }
        }
    }
}

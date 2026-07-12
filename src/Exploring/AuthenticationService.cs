using System.Text;
using System.Text.Json;
using Spectre.Console;
using Accellware.ApiLoadTest.Configuration;
using Accellware.ApiLoadTest.Engine;
using Accellware.ApiLoadTest.Models;
using Accellware.ApiLoadTest.Infrastructure;

namespace Accellware.ApiLoadTest.Exploring;

public static class AuthenticationService
{
    public static List<UserCredentialRecord> LoadCredentialsFromCsv(string csvFilePath)
    {
        var records = new List<UserCredentialRecord>();
        if (!File.Exists(csvFilePath))
        {
            return records;
        }

        foreach (var line in File.ReadLines(csvFilePath))
        {
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("#"))
            {
                continue;
            }

            var parts = line.Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length >= 2)
            {
                string username = parts[0];
                string password = parts[1];
                string role = parts.Length >= 3 ? parts[2] : "User";
                records.Add(new UserCredentialRecord(username, password, role));
            }
        }

        return records;
    }

    public static void AssignCredentialsRoundRobin(List<VirtualUserContext> vus, List<UserCredentialRecord> credentials)
    {
        if (credentials.Count == 0 || vus.Count == 0) return;

        if (vus.Count > credentials.Count)
        {
            TestLogger.LogWarning($"{vus.Count} VUs requested but only {credentials.Count} credentials provided. Assigning in round-robin mode.");
        }

        for (int i = 0; i < vus.Count; i++)
        {
            vus[i].AssignedCredential = credentials[i % credentials.Count];
        }
    }

    public static async Task AuthenticateVirtualUsersAsync(
        List<VirtualUserContext> vus,
        string baseUrl,
        List<DiscoveredEndpoint> endpoints,
        LoadTestConfig? config = null,
        string? customAuthEndpoint = null,
        string? customTokenJsonPath = null,
        TelemetryAggregatorService? telemetryAggregator = null,
        CancellationToken ct = default)
    {
        string? loginPath = customAuthEndpoint;
        if (string.IsNullOrWhiteSpace(loginPath))
        {
            var loginEp = endpoints.FirstOrDefault(e =>
                e.HttpMethod.Equals("POST", StringComparison.OrdinalIgnoreCase) &&
                (e.Path.Contains("/login", StringComparison.OrdinalIgnoreCase) ||
                 e.Path.Contains("/token", StringComparison.OrdinalIgnoreCase) ||
                 e.Path.Contains("/auth", StringComparison.OrdinalIgnoreCase)));

            if (loginEp is not null)
            {
                loginPath = loginEp.Path;
            }
        }

        if (string.IsNullOrWhiteSpace(loginPath))
        {
            // No login endpoint discovered, check if assigned username is already a token
            foreach (var vu in vus)
            {
                if (vu.AssignedCredential.HasValue &&
                    (vu.AssignedCredential.Value.Username.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
                     vu.AssignedCredential.Value.Username.StartsWith("ey", StringComparison.Ordinal)))
                {
                    vu.AuthToken = vu.AssignedCredential.Value.Username;
                }
            }
            return;
        }

        string fullLoginUrl = loginPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                              loginPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? loginPath
            : new Uri(new Uri(baseUrl.TrimEnd('/') + "/"), loginPath.TrimStart('/')).ToString();

        await Parallel.ForEachAsync(vus, new ParallelOptions { MaxDegreeOfParallelism = 10, CancellationToken = ct }, async (vu, token) =>
        {
            if (!vu.AssignedCredential.HasValue) return;

            var cred = vu.AssignedCredential.Value;
            var payloadObj = new { username = cred.Username, password = cred.Password };
            string jsonPayload = JsonSerializer.Serialize(payloadObj);

            using var request = new HttpRequestMessage(HttpMethod.Post, fullLoginUrl)
            {
                Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json")
            };

            HeaderShiftService.ApplyShiftHeaders(request, config);

            var (response, telemetry) = await PhaseTimingHttpHandler.SendWithPhaseTimingAsync(request, true, token).ConfigureAwait(false);
            if (telemetryAggregator is not null)
            {
                telemetryAggregator.Enqueue(telemetry);
            }

            if (response is not null && telemetry.IsSuccess)
            {
                string respBody = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
                string? extractedToken = ExtractToken(respBody, customTokenJsonPath);
                if (!string.IsNullOrEmpty(extractedToken))
                {
                    vu.AuthToken = extractedToken.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                        ? extractedToken
                        : $"Bearer {extractedToken}";
                    TestLogger.LogDebug($"VU #{vu.VirtualUserId} authenticated successfully as '{cred.Username}'.");
                }
            }
            else
            {
                TestLogger.LogWarning($"VU #{vu.VirtualUserId} authentication failed for user '{cred.Username}' (HTTP {telemetry.StatusCode}).");
            }
        }).ConfigureAwait(false);
    }

    private static string? ExtractToken(string jsonBody, string? customJsonPath)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonBody);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            if (!string.IsNullOrWhiteSpace(customJsonPath))
            {
                string propName = customJsonPath.Replace("$.", "").Replace("$", "").Trim();
                if (root.TryGetProperty(propName, out var customVal) && customVal.ValueKind == JsonValueKind.String)
                {
                    return customVal.GetString();
                }
            }

            string[] tokenKeys = ["accessToken", "access_token", "token", "jwt", "authToken"];
            foreach (var key in tokenKeys)
            {
                if (root.TryGetProperty(key, out var val) && val.ValueKind == JsonValueKind.String)
                {
                    return val.GetString();
                }
            }
        }
        catch
        {
            // Ignore JSON parsing errors during token extraction
        }

        return null;
    }
}

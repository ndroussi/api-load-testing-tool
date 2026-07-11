using System.Text;
using Microsoft.OpenApi.Models;
using Microsoft.OpenApi.Readers;
using Spectre.Console;
using Accellware.ApiLoadTest.Configuration;
using Accellware.ApiLoadTest.Engine;
using Accellware.ApiLoadTest.Models;
using Accellware.ApiLoadTest.Infrastructure;

namespace Accellware.ApiLoadTest.Exploring;

public static class SwaggerParserService
{
    public static async Task<List<DiscoveredEndpoint>> ParseAndDiscoverAsync(
        string swaggerUrlOrFilePath,
        List<string> includePaths,
        List<string> excludePaths,
        LoadTestConfig? config = null,
        CancellationToken ct = default)
    {
        OpenApiDocument? document = null;
        OpenApiDiagnostic? diagnostic = null;

        TestLogger.LogInfo($"Parsing OpenAPI definition: {swaggerUrlOrFilePath}");

        try
        {
            if (swaggerUrlOrFilePath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                swaggerUrlOrFilePath.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                var client = HttpClientFactory.GetClient();
                using var request = new HttpRequestMessage(HttpMethod.Get, swaggerUrlOrFilePath);
                HeaderShiftService.ApplyShiftHeaders(request, config);
                using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                var reader = new OpenApiStreamReader();
                var result = await reader.ReadAsync(stream, ct).ConfigureAwait(false);
                document = result.OpenApiDocument;
                diagnostic = result.OpenApiDiagnostic;
            }
            else if (File.Exists(swaggerUrlOrFilePath))
            {
                await using var stream = File.OpenRead(swaggerUrlOrFilePath);
                var reader = new OpenApiStreamReader();
                var result = await reader.ReadAsync(stream, ct).ConfigureAwait(false);
                document = result.OpenApiDocument;
                diagnostic = result.OpenApiDiagnostic;
            }
            else
            {
                // Treat as raw JSON/YAML string
                using var stream = new MemoryStream(Encoding.UTF8.GetBytes(swaggerUrlOrFilePath));
                var reader = new OpenApiStreamReader();
                var result = await reader.ReadAsync(stream, ct).ConfigureAwait(false);
                document = result.OpenApiDocument;
                diagnostic = result.OpenApiDiagnostic;
            }
        }
        catch (Exception ex)
        {
            LogFatalDiagnostic($"Failed to read schema input: {ex.Message}");
            throw new InvalidOperationException("Malformed OpenAPI schema", ex);
        }

        if (document is null || (diagnostic?.Errors is not null && diagnostic.Errors.Count > 0 && document.Paths == null))
        {
            var errDetails = diagnostic?.Errors != null ? string.Join(", ", diagnostic.Errors.Select(e => e.Message)) : "Unknown error";
            LogFatalDiagnostic($"Malformed OpenAPI schema: {errDetails}");
            throw new InvalidOperationException("Malformed OpenAPI schema");
        }

        var rawList = new List<DiscoveredEndpoint>();
        bool globalRequiresAuth = document.SecurityRequirements is not null && document.SecurityRequirements.Count > 0;

        if (document.Paths is not null)
        {
            foreach (var (path, pathItem) in document.Paths)
            {
                if (pathItem?.Operations is null) continue;

                foreach (var (opType, operation) in pathItem.Operations)
                {
                    string httpMethod = opType switch
                    {
                        OperationType.Get => "GET",
                        OperationType.Post => "POST",
                        OperationType.Put => "PUT",
                        OperationType.Delete => "DELETE",
                        _ => string.Empty
                    };

                    if (string.IsNullOrEmpty(httpMethod)) continue;

                    bool opRequiresAuth = globalRequiresAuth || (operation.Security is not null && operation.Security.Count > 0);
                    OpenApiSchema? requestBodySchema = null;
                    if (operation.RequestBody?.Content is not null && operation.RequestBody.Content.TryGetValue("application/json", out var mediaType))
                    {
                        requestBodySchema = mediaType.Schema;
                    }

                    rawList.Add(new DiscoveredEndpoint
                    {
                        HttpMethod = httpMethod,
                        Path = path,
                        Parameters = operation.Parameters?.ToList() ?? new List<OpenApiParameter>(),
                        RequestBodySchema = requestBodySchema,
                        RequiresAuthentication = opRequiresAuth
                    });
                }
            }
        }

        TestLogger.LogDebug($"Parsed {rawList.Count} raw operations from OpenAPI schema. Global Auth Required={globalRequiresAuth}");
        return EndpointFilterService.FilterEndpoints(rawList, includePaths, excludePaths);
    }

    private static void LogFatalDiagnostic(string message)
    {
        TestLogger.LogError($"FATAL: {message}");
    }
}

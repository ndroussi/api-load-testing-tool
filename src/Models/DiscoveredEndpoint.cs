using Microsoft.OpenApi.Models;

namespace Accellware.ApiLoadTest.Models;

public sealed record DiscoveredEndpoint
{
    public required string HttpMethod { get; init; }
    public required string Path { get; init; }
    public List<OpenApiParameter> Parameters { get; init; } = new();
    public OpenApiSchema? RequestBodySchema { get; init; }
    public bool RequiresAuthentication { get; init; }
}

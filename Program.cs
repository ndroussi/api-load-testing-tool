using Accellware.ApiLoadTest.Exploring;
using Accellware.ApiLoadTest.Models;

Console.WriteLine("Step 4: Testing EndpointFilterService (Superior Priority Exclude vs Include) ...");

var mockEndpoints = new List<DiscoveredEndpoint>
{
    new() { HttpMethod = "GET", Path = "/api/v1/Announces/123" },
    new() { HttpMethod = "GET", Path = "/api/v1/Announces/list" },
    new() { HttpMethod = "DELETE", Path = "/api/v1/admin/Announces/purge" },
    new() { HttpMethod = "GET", Path = "/api/v1/users/home" }
};

var includePatterns = new List<string> { "api/**/Announces, api/**/Announces/*" };
var excludePatterns = new List<string> { "api/**/admin/**" };

var accepted = EndpointFilterService.FilterEndpoints(mockEndpoints, includePatterns, excludePatterns);

Console.WriteLine($"[Accepted Count] {accepted.Count}");
foreach (var ep in accepted)
{
    Console.WriteLine($" -> {ep.HttpMethod} {ep.Path}");
}

if (accepted.Count == 2 && accepted.Any(e => e.Path == "/api/v1/Announces/123") && accepted.Any(e => e.Path == "/api/v1/Announces/list"))
{
    Console.WriteLine("Step 4 Verification PASSED: Exact 2 endpoints accepted; admin and user endpoints rejected accurately.");
}
else
{
    Console.WriteLine($"Step 4 Verification FAILED: Accepted count={accepted.Count}");
}

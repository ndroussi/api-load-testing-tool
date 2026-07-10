using Accellware.ApiLoadTest.Exploring;

Console.WriteLine("Step 5: Testing SwaggerParserService with embedded OpenAPI JSON string ...");

string sampleSwaggerJson = """
{
  "openapi": "3.0.1",
  "info": {
    "title": "Accellware Sample API",
    "version": "v1"
  },
  "paths": {
    "/api/v1/Announces": {
      "get": {
        "summary": "List announces",
        "parameters": [
          {
            "name": "limit",
            "in": "query",
            "required": false,
            "schema": { "type": "integer" }
          }
        ],
        "security": [ { "Bearer": [] } ],
        "responses": {
          "200": { "description": "OK" }
        }
      }
    },
    "/api/v1/admin/users": {
      "delete": {
        "summary": "Delete user",
        "responses": {
          "204": { "description": "Deleted" }
        }
      }
    }
  }
}
""";

var discovered = await SwaggerParserService.ParseAndDiscoverAsync(
    sampleSwaggerJson,
    includePaths: ["api/**/Announces"],
    excludePaths: ["api/**/admin/**"]
);

Console.WriteLine($"[Discovered Active Endpoints Count] {discovered.Count}");
foreach (var ep in discovered)
{
    Console.WriteLine($" -> Method: {ep.HttpMethod} | Path: {ep.Path} | Parameters: {ep.Parameters.Count} | RequiresAuth: {ep.RequiresAuthentication}");
}

if (discovered.Count == 1 && discovered[0].Path == "/api/v1/Announces" && discovered[0].RequiresAuthentication && discovered[0].Parameters.Count == 1)
{
    Console.WriteLine("Step 5 Verification PASSED: OpenAPI schema parsed, filtered, and discovered accurately.");
}
else
{
    Console.WriteLine($"Step 5 Verification FAILED: Count={discovered.Count}");
}

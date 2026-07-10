using System.Text.Json;
using Microsoft.OpenApi.Models;
using Accellware.ApiLoadTest.Exploring;

Console.WriteLine("Step 7: Testing SessionEntityCache and FuzzingGeneratorService ...");

var cache = new SessionEntityCache();
cache.StoreEntityId("userId", "uuid-1234");
Console.WriteLine("[Cache] Stored userId: uuid-1234");

var param = new OpenApiParameter
{
    Name = "userId",
    In = ParameterLocation.Path,
    Schema = new OpenApiSchema { Type = "string" }
};

var generatedParamVal = FuzzingGeneratorService.GenerateValueForParameter(param, cache);
Console.WriteLine($"[Fuzzing] Parameter 'userId' generated value: {generatedParamVal}");

var mockSchema = new OpenApiSchema
{
    Type = "object",
    Properties = new Dictionary<string, OpenApiSchema>
    {
        { "title", new OpenApiSchema { Type = "string" } },
        { "categoryId", new OpenApiSchema { Type = "integer" } },
        { "isActive", new OpenApiSchema { Type = "boolean" } }
    }
};

cache.StoreEntityId("categoryId", "999");
var generatedPayload = FuzzingGeneratorService.GeneratePayload(mockSchema, cache);
string jsonPayload = JsonSerializer.Serialize(generatedPayload, new JsonSerializerOptions { WriteIndented = true });

Console.WriteLine($"[Fuzzing] Payload generated from schema:\n{jsonPayload}");

if (generatedParamVal?.ToString() == "uuid-1234" && jsonPayload.Contains("999"))
{
    Console.WriteLine("Step 7 Verification PASSED: Stateful entity caching and payload fuzzing succeeded.");
}
else
{
    Console.WriteLine($"Step 7 Verification FAILED: generatedParamVal={generatedParamVal}");
}

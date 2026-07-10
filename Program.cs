using Accellware.ApiLoadTest.Configuration;
using Accellware.ApiLoadTest.Models;

var config = new LoadTestConfig
{
    TargetUrl = "https://api.accellware.internal",
    Concurrency = 50,
    DurationSeconds = 60,
    IncludePaths = ["api/**/Announces*"],
    ExcludePaths = ["api/**/admin/**"]
};

var telemetry = new RequestTelemetryRecord
{
    TimestampEpochMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
    HttpMethod = "GET",
    EndpointPath = "/api/v1/Announces/123",
    StatusCode = 200,
    IsSuccess = true,
    TotalMs = 12.5
};

Console.WriteLine("Step 1: Models and project structure initialized successfully.");
Console.WriteLine($"Config Sample: TargetUrl={config.TargetUrl}, Concurrency={config.Concurrency}, IncludePaths={string.Join(",", config.IncludePaths)}");
Console.WriteLine($"Telemetry Sample: Method={telemetry.HttpMethod}, Path={telemetry.EndpointPath}, Status={telemetry.StatusCode}, TotalMs={telemetry.TotalMs}");

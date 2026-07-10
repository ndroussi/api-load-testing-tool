using Microsoft.Extensions.DependencyInjection;
using Spectre.Console.Cli;
using Accellware.ApiLoadTest.Commands;
using Accellware.ApiLoadTest.Engine;
using Accellware.ApiLoadTest.Infrastructure;

var services = new ServiceCollection();

// Register Core Services
services.AddSingleton<TelemetryAggregatorService>();
services.AddSingleton<LoadTestExecutionEngine>();
// Note: PhaseTimingHttpHandler, SwaggerParserService, AuthenticationService, SlaEvaluationService, ArtifactExporterService are mostly static right now.
// For true DI, they would be injected, but static is fine for this project scale per our previous implementations.

var registrar = new TypeRegistrar(services);
var app = new CommandApp<RunLoadTestCommand>(registrar);

app.Configure(config =>
{
    config.SetApplicationName("accellware-loadtest");
    config.AddExample(new[] { "-u", "https://api.accellware.internal", "-s", "./swagger.json", "--include-paths", "api/**/Announces*", "--exclude-paths", "api/**/admin/**", "-c", "100", "-d", "120" });
});

return await app.RunAsync(args);

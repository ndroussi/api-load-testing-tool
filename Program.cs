using Accellware.ApiLoadTest.Exploring;
using Accellware.ApiLoadTest.Models;

Console.WriteLine("Step 6: Testing AuthenticationService with CSV ingestion and parallel login handshake ...");

string csvPath = Path.GetFullPath("test_credentials.csv");
await File.WriteAllTextAsync(csvPath, """
user1,secret1,Admin
user2,secret2,User
""");

var creds = AuthenticationService.LoadCredentialsFromCsv(csvPath);
Console.WriteLine($"[CSV Loaded] {creds.Count} credentials.");

var vus = new List<VirtualUserContext>
{
    new() { VirtualUserId = 1 },
    new() { VirtualUserId = 2 },
    new() { VirtualUserId = 3 }
};

AuthenticationService.AssignCredentialsRoundRobin(vus, creds);

Console.WriteLine($"[Round-Robin Assignment check] VU1: {vus[0].AssignedCredential?.Username} | VU2: {vus[1].AssignedCredential?.Username} | VU3: {vus[2].AssignedCredential?.Username}");

await AuthenticationService.AuthenticateVirtualUsersAsync(
    vus,
    baseUrl: "https://httpbin.org",
    endpoints: new List<DiscoveredEndpoint>(),
    customAuthEndpoint: "/post",
    customTokenJsonPath: "url"
);

int authedCount = vus.Count(v => !string.IsNullOrEmpty(v.AuthToken));
Console.WriteLine($"[Authenticated VUs] {authedCount} / {vus.Count}");
foreach (var v in vus)
{
    Console.WriteLine($" -> VU {v.VirtualUserId}: {v.AuthToken?.Substring(0, Math.Min(30, v.AuthToken?.Length ?? 0))}...");
}

if (File.Exists(csvPath))
{
    File.Delete(csvPath);
}

if (authedCount == 3 && vus[2].AssignedCredential?.Username == "user1" && vus[2].AuthToken == "Bearer https://httpbin.org/post")
{
    Console.WriteLine("Step 6 Verification PASSED: Round-robin recycling and token extraction succeeded.");
}
else
{
    Console.WriteLine($"Step 6 Verification FAILED: authedCount={authedCount}");
}

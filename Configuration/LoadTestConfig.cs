namespace Accellware.ApiLoadTest.Configuration;

public sealed class LoadTestConfig
{
    public string TargetUrl { get; set; } = string.Empty;
    public int Concurrency { get; set; } = 50;
    public int DurationSeconds { get; set; } = 60;
    public int? TargetRps { get; set; }
    public List<string> IncludePaths { get; set; } = new();
    public List<string> ExcludePaths { get; set; } = new();
    public SlaRules SlaRules { get; set; } = new();
}

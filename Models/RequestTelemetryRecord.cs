namespace Accellware.ApiLoadTest.Models;

public readonly struct RequestTelemetryRecord
{
    public long TimestampEpochMs { get; init; }
    public string HttpMethod { get; init; }
    public string EndpointPath { get; init; }
    public int StatusCode { get; init; }
    public bool IsSuccess { get; init; }
    public string? ErrorMessage { get; init; }
    public double DnsMs { get; init; }
    public double ConnectMs { get; init; }
    public double TlsMs { get; init; }
    public double TtfbMs { get; init; }
    public double DownloadMs { get; init; }
    public double TotalMs { get; init; }
}

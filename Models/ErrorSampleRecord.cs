namespace Accellware.ApiLoadTest.Models;

public record ErrorSampleRecord(
    long TimestampEpochMs,
    string TimestampIso,
    int VirtualUserId,
    string HttpMethod,
    string EndpointPath,
    string? RequestUrl,
    int StatusCode,
    string? ErrorMessage,
    string? RequestBody,
    string? ResponseBody);

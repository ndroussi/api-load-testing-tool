namespace Accellware.ApiLoadTest.Models;

public sealed class VirtualUserContext
{
    public required int VirtualUserId { get; init; }
    public UserCredentialRecord? AssignedCredential { get; set; }
    public string? AuthToken { get; set; }
    public Exploring.SessionEntityCache EntityCache { get; } = new();
}

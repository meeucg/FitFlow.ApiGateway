namespace ApiGateway.Data;

/// <summary>
/// Local ApiGateway user record linked to a Keycloak subject and at most one interview.
/// </summary>
public sealed class User
{
    /// <summary>
    /// ApiGateway local user identifier.
    /// </summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>
    /// Stable Keycloak subject claim that owns this local user row.
    /// </summary>
    public required string KeycloakSubject { get; set; }

    /// <summary>
    /// Email address synchronized from Keycloak claims.
    /// </summary>
    public required string Email { get; set; }

    /// <summary>
    /// Optional first name synchronized from Keycloak claims.
    /// </summary>
    public string? FirstName { get; set; }

    /// <summary>
    /// Optional last name synchronized from Keycloak claims.
    /// </summary>
    public string? LastName { get; set; }

    /// <summary>
    /// Hidden InterviewService interview id owned by this user.
    /// </summary>
    public Guid? CurrentInterviewId { get; set; }

    /// <summary>
    /// UTC timestamp for when this user row was created.
    /// </summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// UTC timestamp for when this user row was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

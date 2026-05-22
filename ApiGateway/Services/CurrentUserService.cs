using System.Security.Claims;
using ApiGateway.Data;
using Microsoft.EntityFrameworkCore;

namespace ApiGateway.Services;

/// <summary>
/// Resolves the current Keycloak principal into an ApiGateway local user row.
/// </summary>
/// <param name="dbContext">Database context used to read and update local users.</param>
public sealed class CurrentUserService(ApiGatewayDbContext dbContext)
{
    /// <summary>
    /// Gets the local user for the authenticated principal, creating or refreshing the row when needed.
    /// </summary>
    /// <param name="principal">Authenticated claims principal produced by JWT bearer validation.</param>
    /// <param name="cancellationToken">Cancellation token for database work.</param>
    /// <returns>The local user synchronized from the Keycloak subject, email, and optional name claims.</returns>
    public async Task<User> GetOrCreateAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
    {
        var subject = principal.FindFirstValue(ClaimTypes.NameIdentifier)
                      ?? principal.FindFirstValue("sub")
                      ?? throw new InvalidOperationException("Authenticated user token is missing the 'sub' claim.");

        var email = principal.FindFirstValue(ClaimTypes.Email)
                    ?? principal.FindFirstValue("email")
                    ?? $"{subject}@unknown.local";

        var firstName = principal.FindFirstValue(ClaimTypes.GivenName)
                        ?? principal.FindFirstValue("given_name");
        var lastName = principal.FindFirstValue(ClaimTypes.Surname)
                       ?? principal.FindFirstValue("family_name");

        var user = await dbContext.Users.SingleOrDefaultAsync(
            x => x.KeycloakSubject == subject,
            cancellationToken);

        if (user is null)
        {
            user = new User
            {
                KeycloakSubject = subject,
                Email = email,
                FirstName = NormalizeProfileValue(firstName),
                LastName = NormalizeProfileValue(lastName),
            };

            dbContext.Users.Add(user);
            await dbContext.SaveChangesAsync(cancellationToken);
            return user;
        }

        firstName = NormalizeProfileValue(firstName);
        lastName = NormalizeProfileValue(lastName);

        if (user.Email != email || user.FirstName != firstName || user.LastName != lastName)
        {
            user.Email = email;
            user.FirstName = firstName;
            user.LastName = lastName;
            user.UpdatedAt = DateTimeOffset.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return user;
    }

    private static string? NormalizeProfileValue(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}

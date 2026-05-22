using Microsoft.EntityFrameworkCore;

namespace ApiGateway.Data;

/// <summary>
/// Entity Framework database context for ApiGateway-owned persistence.
/// </summary>
/// <param name="options">Entity Framework options for the ApiGateway database connection.</param>
public sealed class ApiGatewayDbContext(DbContextOptions<ApiGatewayDbContext> options) : DbContext(options)
{
    /// <summary>
    /// Local users synchronized from Keycloak access-token claims.
    /// </summary>
    public DbSet<User> Users => Set<User>();

    /// <summary>
    /// Configures the ApiGateway relational model and indexes.
    /// </summary>
    /// <param name="modelBuilder">Entity Framework model builder used to configure entity mappings.</param>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var user = modelBuilder.Entity<User>();
        user.ToTable("users");
        user.HasKey(x => x.Id);
        user.Property(x => x.Id).HasColumnName("id");
        user.Property(x => x.KeycloakSubject).HasColumnName("keycloak_subject").HasMaxLength(128).IsRequired();
        user.Property(x => x.Email).HasColumnName("email").HasMaxLength(320).IsRequired();
        user.Property(x => x.FirstName).HasColumnName("first_name").HasMaxLength(255);
        user.Property(x => x.LastName).HasColumnName("last_name").HasMaxLength(255);
        user.Property(x => x.CurrentInterviewId).HasColumnName("current_interview_id");
        user.Property(x => x.CreatedAt).HasColumnName("created_at");
        user.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        user.HasIndex(x => x.KeycloakSubject).IsUnique();
        user.HasIndex(x => x.CurrentInterviewId).IsUnique();
    }
}

using ApiGateway.Endpoints;
using ApiGateway.Mapping;
using ApiGateway.Data;
using ApiGateway.Services;
using FitFlow.Interview.Grpc.Contracts;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);

var builder = WebApplication.CreateBuilder(args);

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(
    options =>
    {
        options.AddDefaultPolicy(
            policy =>
            {
                policy.WithOrigins(allowedOrigins)
                    .AllowAnyHeader()
                    .AllowAnyMethod();
            });
    });

builder.Services.AddDbContext<ApiGatewayDbContext>(
    options => options.UseNpgsql(builder.Configuration.GetConnectionString("ApiGateway")));
builder.Services.AddScoped<CurrentUserService>();
builder.Services.AddAutoMapper(_ => { }, typeof(InterviewMappingProfile).Assembly);
builder.Services.AddGrpcClient<InterviewGateway.InterviewGatewayClient>(
    options =>
    {
        var address = builder.Configuration["InterviewService:GrpcAddress"];
        if (string.IsNullOrWhiteSpace(address))
        {
            throw new InvalidOperationException("Configuration value 'InterviewService:GrpcAddress' is required.");
        }

        options.Address = new Uri(address);
    });
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(
        options =>
        {
            var authority = builder.Configuration["Authentication:Authority"]
                            ?? throw new InvalidOperationException("Configuration value 'Authentication:Authority' is required.");
            var metadataAddress = builder.Configuration["Authentication:MetadataAddress"]
                                  ?? throw new InvalidOperationException("Configuration value 'Authentication:MetadataAddress' is required.");
            var backchannelAuthority = builder.Configuration["Authentication:BackchannelAuthority"];

            options.Authority = authority;
            options.MetadataAddress = metadataAddress;
            options.Audience = builder.Configuration["Authentication:Audience"];
            options.RequireHttpsMetadata = builder.Configuration.GetValue("Authentication:RequireHttpsMetadata", true);
            options.IncludeErrorDetails = builder.Environment.IsDevelopment();
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = authority,
                ValidateAudience = true,
                ValidAudience = builder.Configuration["Authentication:Audience"],
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,
            };
            options.ConfigurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                metadataAddress,
                new OpenIdConnectConfigurationRetriever(),
                new AuthorityRewritingDocumentRetriever(
                    authority,
                    backchannelAuthority,
                    options.RequireHttpsMetadata));
        });
builder.Services.AddAuthorization();

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<ApiGatewayDbContext>();
    await dbContext.Database.MigrateAsync();
}

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

app.MapFitFlowApiGatewayEndpoints();

app.Run();

/// <summary>
/// Retrieves OIDC discovery documents through an optional backchannel authority while preserving the public issuer.
/// </summary>
internal sealed class AuthorityRewritingDocumentRetriever : IDocumentRetriever
{
    private readonly string publicAuthority;
    private readonly string? backchannelAuthority;
    private readonly HttpDocumentRetriever inner;

    /// <summary>
    /// Creates a metadata retriever that can fetch OIDC discovery through an internal Docker hostname while preserving the public issuer.
    /// </summary>
    /// <param name="publicAuthority">The issuer URL that must remain visible in validated tokens.</param>
    /// <param name="backchannelAuthority">Optional internal authority used for server-to-server metadata retrieval.</param>
    /// <param name="requireHttps">Whether HTTP metadata retrieval should be rejected.</param>
    public AuthorityRewritingDocumentRetriever(
        string publicAuthority,
        string? backchannelAuthority,
        bool requireHttps)
    {
        this.publicAuthority = TrimSlash(publicAuthority);
        this.backchannelAuthority = string.IsNullOrWhiteSpace(backchannelAuthority)
            ? null
            : TrimSlash(backchannelAuthority);
        inner = new HttpDocumentRetriever { RequireHttps = requireHttps };
    }

    /// <summary>
    /// Gets an OIDC metadata document, rewriting the request address to the backchannel authority when configured.
    /// </summary>
    /// <param name="address">The metadata or signing-key document URL requested by the JWT middleware.</param>
    /// <param name="cancel">Cancellation token for the document retrieval request.</param>
    /// <returns>The raw metadata document content.</returns>
    public Task<string> GetDocumentAsync(string address, CancellationToken cancel)
    {
        return inner.GetDocumentAsync(Rewrite(address), cancel);
    }

    private string Rewrite(string address)
    {
        if (backchannelAuthority is null ||
            !address.StartsWith(publicAuthority, StringComparison.OrdinalIgnoreCase))
        {
            return address;
        }

        return backchannelAuthority + address[publicAuthority.Length..];
    }

    private static string TrimSlash(string value)
    {
        return value.TrimEnd('/');
    }
}

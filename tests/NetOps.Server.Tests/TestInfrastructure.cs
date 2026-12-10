using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using NetOps.Server.Data;
using NetOps.Server.Data.Entities;
using NetOps.Server.Services;
using NetOps.Shared;

namespace NetOps.Server.Tests;

internal sealed class TestDbContextFactory(DbContextOptions<NetOpsDbContext> options) : IDbContextFactory<NetOpsDbContext>
{
    public NetOpsDbContext CreateDbContext() => new(options);
}

internal sealed class SqliteHarness(SqliteConnection connection, IDbContextFactory<NetOpsDbContext> factory) : IAsyncDisposable
{
    public IDbContextFactory<NetOpsDbContext> Factory { get; } = factory;
    public ValueTask DisposeAsync() => connection.DisposeAsync();
}

internal static class TestInfrastructure
{
    public static async Task<SqliteHarness> CreateSqliteDatabaseAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<NetOpsDbContext>()
            .UseSqlite(connection)
            .Options;

        var factory = new TestDbContextFactory(options);
        await using var db = factory.CreateDbContext();
        await db.Database.EnsureCreatedAsync();

        return new SqliteHarness(connection, factory);
    }

    public static async Task SeedAgentAsync(
        IDbContextFactory<NetOpsDbContext> factory,
        string agentId,
        string hostname,
        string osDescription = "Microsoft Windows 11 Pro",
        long totalMemoryBytes = 8L * 1024 * 1024 * 1024,
        DateTime? seenUtc = null)
    {
        var now = seenUtc ?? DateTime.UtcNow;
        await using var db = await factory.CreateDbContextAsync();
        db.Agents.Add(new AgentEntity
        {
            AgentId = agentId,
            Hostname = hostname,
            IpAddress = "10.0.0.10",
            OsDescription = osDescription,
            OsPlatform = osDescription.Contains("Windows", StringComparison.OrdinalIgnoreCase) ? "Windows"
                : osDescription.Contains("Linux", StringComparison.OrdinalIgnoreCase) || osDescription.Contains("Ubuntu", StringComparison.OrdinalIgnoreCase) ? "Linux"
                : "Unknown",
            CpuCores = 4,
            TotalMemoryBytes = totalMemoryBytes,
            FirstSeenUtc = now,
            LastSeenUtc = now,
            UpdatedAtUtc = now
        });
        await db.SaveChangesAsync();
    }

    public static RegisterAgentRequest CreateAgentInfo(
        string agentId,
        string osDescription = "Microsoft Windows 11 Pro",
        long totalMemoryBytes = 8L * 1024 * 1024 * 1024) => new()
    {
        AgentId = agentId,
        Hostname = agentId.ToUpperInvariant(),
        IpAddress = "10.0.0.50",
        OsDescription = osDescription,
        CpuCores = 4,
        TotalMemoryBytes = totalMemoryBytes
    };

    public static ClaimsPrincipal CreatePrincipal(string userId, string username, string role) =>
        new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, userId),
            new Claim("preferred_username", username),
            new Claim("realm_access", JsonSerializer.Serialize(new { roles = new[] { role } }), JsonClaimValueTypes.Json)
        ], "TestAuth"));
}

internal sealed class NetOpsApiTestServer(
    IDbContextFactory<NetOpsDbContext>? dbFactory = null,
    IReadOnlyDictionary<string, string?>? settings = null,
    Action<IServiceCollection>? configureExtraServices = null) : WebApplicationFactory<AgentHubService>
{
    private const string Issuer = "https://keycloak.test/realms/netops";
    private readonly SymmetricSecurityKey _key = new(RandomNumberGenerator.GetBytes(32));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Database:AutoMigrate", "false");
        if (settings is not null)
        {
            foreach (var (k, v) in settings)
                builder.UseSetting(k, v);
        }

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IHostedService>();
            services.RemoveAll<IDbContextFactory<NetOpsDbContext>>();
            services.RemoveAll<IAgentRegistryStore>();

            if (dbFactory is not null)
            {
                services.AddSingleton(dbFactory);
                services.AddSingleton<IAgentRegistryStore>(new PostgresAgentRegistryStore(dbFactory));
            }
            else
            {
                services.AddSingleton<IAgentRegistryStore, NullAgentRegistryStore>();
            }

            configureExtraServices?.Invoke(services);

            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                var metadata = new OpenIdConnectConfiguration { Issuer = Issuer };
                metadata.SigningKeys.Add(_key);
                options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(metadata);
                options.TokenValidationParameters.ValidIssuer = Issuer;
            });
        });
    }

    public HttpClient CreateAuthenticatedClient(string userId, string username, string role)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IssueUserToken(userId, username, role));
        return client;
    }

    public string IssueUserToken(string userId, string username, string role)
    {
        var claims = new List<Claim>
        {
            new("sub", userId),
            new("preferred_username", username),
            new("realm_access", JsonSerializer.Serialize(new { roles = new[] { role } }), JsonClaimValueTypes.Json)
        };

        var token = new JwtSecurityToken(
            Issuer,
            "netops-backend",
            claims,
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(_key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}

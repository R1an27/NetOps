using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NetOps.Server.Services;

namespace NetOps.Server.Data;

/// <summary>
/// Đăng ký PostgreSQL DbContext, health check và khởi tạo migration/danh bạ Agent khi Server khởi động.
/// </summary>
public static class DatabaseServiceExtensions
{
    public static IServiceCollection AddNetOpsDatabase(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.SectionName));

        var connectionString = configuration.GetConnectionString("netopsdb");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            services.AddSingleton<IAgentRegistryStore, NullAgentRegistryStore>();
            return services;
        }

        services.AddDbContextFactory<NetOpsDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql =>
            {
                npgsql.MigrationsAssembly(typeof(NetOpsDbContext).Assembly.FullName);
                npgsql.EnableRetryOnFailure(maxRetryCount: 5, maxRetryDelay: TimeSpan.FromSeconds(5), errorCodesToAdd: null);
            }));

        services.AddScoped(sp => sp.GetRequiredService<IDbContextFactory<NetOpsDbContext>>().CreateDbContext());
        services.AddSingleton<IAgentRegistryStore, PostgresAgentRegistryStore>();
        services.AddHealthChecks().AddDbContextCheck<NetOpsDbContext>("postgres-netops", tags: ["ready"]);

        return services;
    }

    public static async Task InitializeNetOpsDatabaseAsync(this WebApplication app, CancellationToken ct = default)
    {
        var dbFactory = app.Services.GetService<IDbContextFactory<NetOpsDbContext>>();
        if (dbFactory is null)
        {
            app.Logger.LogInformation("ConnectionStrings:netopsdb chưa được cấu hình; bỏ qua PostgreSQL migration.");
            return;
        }

        var dbOptions = app.Services.GetRequiredService<IOptions<DatabaseOptions>>().Value;
        if (dbOptions.AutoMigrate)
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            await db.Database.MigrateAsync(ct);
            app.Logger.LogInformation("Đã áp dụng xong EF Core migrations cho database netops.");
        }

        var store = app.Services.GetRequiredService<IAgentRegistryStore>();
        var knownAgents = await store.GetAllKnownAgentsAsync(ct);
        var manager = app.Services.GetRequiredService<AgentConnectionManager>();
        var seededCount = manager.SeedKnownAgents(knownAgents);

        app.Logger.LogInformation("Đã khôi phục {Count} Agent từ PostgreSQL vào danh bạ.", seededCount);

        var commandHistory = app.Services.GetService<CommandHistoryService>();
        if (commandHistory is not null)
        {
            var recoveredCount = await commandHistory.RecoverInterruptedOnStartupAsync(ct);
            if (recoveredCount > 0)
            {
                app.Logger.LogWarning("Đã đánh dấu Interrupted cho {Count} lệnh còn dở từ phiên Server trước.", recoveredCount);
            }
        }
    }
}

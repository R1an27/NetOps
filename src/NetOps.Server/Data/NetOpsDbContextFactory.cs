using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace NetOps.Server.Data;

/// <summary>
/// Hỗ trợ công cụ dotnet-ef tạo và cập nhật migration độc lập với AppHost khi design-time.
/// </summary>
public sealed class NetOpsDbContextFactory : IDesignTimeDbContextFactory<NetOpsDbContext>
{
    private const string DefaultDesignTimeConnection =
        "Host=localhost;Port=5432;Database=netops;Username=netops;Password=netops_design_time_only";

    public NetOpsDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__netopsdb")
            ?? Environment.GetEnvironmentVariable("NETOPS_DB_CONNECTION")
            ?? DefaultDesignTimeConnection;

        var optionsBuilder = new DbContextOptionsBuilder<NetOpsDbContext>();
        optionsBuilder.UseNpgsql(connectionString, npgsql =>
            npgsql.MigrationsAssembly(typeof(NetOpsDbContext).Assembly.FullName));

        return new NetOpsDbContext(optionsBuilder.Options);
    }
}

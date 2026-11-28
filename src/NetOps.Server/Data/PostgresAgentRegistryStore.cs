using Microsoft.EntityFrameworkCore;
using NetOps.Server.Data.Entities;
using NetOps.Shared;

namespace NetOps.Server.Data;

/// <summary>
/// Lưu và khôi phục danh bạ Agent trên PostgreSQL (bảng agents) để giữ trạng thái qua các lần restart Server.
/// </summary>
public sealed class PostgresAgentRegistryStore(IDbContextFactory<NetOpsDbContext> dbFactory) : IAgentRegistryStore
{
    public async Task UpsertAsync(RegisterAgentRequest info, DateTime seenUtc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(info);

        var utcNow = seenUtc.Kind == DateTimeKind.Utc ? seenUtc : seenUtc.ToUniversalTime();
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var entity = await db.Agents.FindAsync([info.AgentId], ct);
        if (entity is null)
        {
            db.Agents.Add(new AgentEntity
            {
                AgentId = info.AgentId,
                Hostname = info.Hostname,
                IpAddress = info.IpAddress,
                OsDescription = info.OsDescription,
                OsPlatform = InferOsPlatform(info.OsDescription),
                CpuCores = info.CpuCores,
                TotalMemoryBytes = info.TotalMemoryBytes,
                IsMonitoringOnly = false,
                FirstSeenUtc = utcNow,
                LastSeenUtc = utcNow,
                UpdatedAtUtc = utcNow
            });
        }
        else
        {
            entity.Hostname = info.Hostname;
            entity.IpAddress = info.IpAddress;
            entity.OsDescription = info.OsDescription;
            entity.OsPlatform = InferOsPlatform(info.OsDescription);
            entity.CpuCores = info.CpuCores;
            entity.TotalMemoryBytes = info.TotalMemoryBytes;
            entity.LastSeenUtc = utcNow;
            entity.UpdatedAtUtc = utcNow;
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<RegisterAgentRequest>> GetAllKnownAgentsAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        return await db.Agents
            .AsNoTracking()
            .OrderBy(x => x.AgentId)
            .Select(x => new RegisterAgentRequest
            {
                AgentId = x.AgentId,
                Hostname = x.Hostname,
                IpAddress = x.IpAddress,
                OsDescription = x.OsDescription,
                CpuCores = x.CpuCores,
                TotalMemoryBytes = x.TotalMemoryBytes
            })
            .ToListAsync(ct);
    }

    internal static string InferOsPlatform(string? osDescription)
    {
        if (string.IsNullOrWhiteSpace(osDescription))
            return "Unknown";

        if (osDescription.Contains("windows", StringComparison.OrdinalIgnoreCase))
            return "Windows";

        if (osDescription.Contains("linux", StringComparison.OrdinalIgnoreCase)
            || osDescription.Contains("ubuntu", StringComparison.OrdinalIgnoreCase)
            || osDescription.Contains("debian", StringComparison.OrdinalIgnoreCase)
            || osDescription.Contains("centos", StringComparison.OrdinalIgnoreCase)
            || osDescription.Contains("rhel", StringComparison.OrdinalIgnoreCase)
            || osDescription.Contains("alpine", StringComparison.OrdinalIgnoreCase)
            || osDescription.Contains("fedora", StringComparison.OrdinalIgnoreCase))
        {
            return "Linux";
        }

        if (osDescription.Contains("darwin", StringComparison.OrdinalIgnoreCase)
            || osDescription.Contains("macos", StringComparison.OrdinalIgnoreCase))
        {
            return "macOS";
        }

        return "Unknown";
    }
}

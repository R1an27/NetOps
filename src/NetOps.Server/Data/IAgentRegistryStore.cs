using NetOps.Shared;

namespace NetOps.Server.Data;

/// <summary>
/// Cổng lưu trữ bền vững danh bạ các Agent đã đăng ký (tự động fallback sang no-op khi chạy offline không có PostgreSQL).
/// </summary>
public interface IAgentRegistryStore
{
    Task UpsertAsync(RegisterAgentRequest info, DateTime seenUtc, CancellationToken ct = default);
    Task<IReadOnlyList<RegisterAgentRequest>> GetAllKnownAgentsAsync(CancellationToken ct = default);
}

/// <summary>
/// Bản cài đặt rỗng dùng khi không cấu hình ConnectionStrings:netopsdb (như khi chạy unit test offline).
/// </summary>
public sealed class NullAgentRegistryStore : IAgentRegistryStore
{
    public Task UpsertAsync(RegisterAgentRequest info, DateTime seenUtc, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task<IReadOnlyList<RegisterAgentRequest>> GetAllKnownAgentsAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<RegisterAgentRequest>>(Array.Empty<RegisterAgentRequest>());
}

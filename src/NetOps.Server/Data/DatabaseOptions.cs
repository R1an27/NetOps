namespace NetOps.Server.Data;

/// <summary>
/// Tùy chọn khởi tạo cơ sở dữ liệu PostgreSQL khi NetOps.Server khởi động.
/// </summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>
    /// Tự động chạy EF Core migrations khi khởi động nếu có ConnectionStrings:netopsdb.
    /// </summary>
    public bool AutoMigrate { get; set; } = true;
}

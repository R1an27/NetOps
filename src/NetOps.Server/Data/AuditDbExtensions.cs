using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using NetOps.Server.Data.Entities;

namespace NetOps.Server.Data;

/// <summary>
/// Extension methods gọn nhẹ giúp trích danh tính Keycloak, kiểm tra policy có sẵn và ghi audit_logs trong cùng transaction DbContext.
/// </summary>
public static class AuditDbExtensions
{
    public static string GetUserId(this ClaimsPrincipal? user, string? fallback = null) =>
        Truncate(user?.FindFirstValue(ClaimTypes.NameIdentifier) ?? user?.FindFirstValue("sub"), 128,
            Truncate(fallback, 128, "unknown"));

    public static string GetUsername(this ClaimsPrincipal? user, string? fallbackUserId = null) =>
        Truncate(user?.FindFirstValue("preferred_username") ?? user?.Identity?.Name, 128,
            Truncate(fallbackUserId, 128, "unknown"));

    public static async Task<bool> IsAdminAsync(this IAuthorizationService auth, ClaimsPrincipal? user) =>
        user is not null && (await auth.AuthorizeAsync(user, "AdminOnly")).Succeeded;

    public static async Task<string> ResolvePrimaryRoleAsync(this IAuthorizationService auth, ClaimsPrincipal? user)
    {
        if (user is null) return "Unknown";
        if ((await auth.AuthorizeAsync(user, "AdminOnly")).Succeeded) return "NetOpsAdmin";
        if ((await auth.AuthorizeAsync(user, "RunCommands")).Succeeded) return "NetOpsOperator";
        if ((await auth.AuthorizeAsync(user, "ReadMetrics")).Succeeded) return "NetOpsViewer";
        return "Unknown";
    }

    public static void AddAuditLog(
        this NetOpsDbContext db,
        ClaimsPrincipal? user,
        string actorRole,
        string action,
        string targetType,
        string targetId,
        string? correlationId = null,
        string outcome = "Succeeded",
        object? details = null,
        string? fallbackUserId = null)
    {
        var userId = user.GetUserId(fallbackUserId);
        db.AuditLogs.Add(new AuditLogEntity
        {
            OccurredAtUtc = DateTime.UtcNow,
            ActorUserId = userId,
            ActorUsername = user.GetUsername(userId),
            ActorRole = Truncate(actorRole, 64, "Unknown"),
            Action = Truncate(action, 128, "Unknown"),
            TargetType = Truncate(targetType, 64, "Unknown"),
            TargetId = Truncate(targetId, 128, "unknown"),
            CorrelationId = string.IsNullOrWhiteSpace(correlationId) ? null : Truncate(correlationId, 128, string.Empty),
            Outcome = Truncate(outcome, 32, "Succeeded"),
            DetailsJson = details is null ? "{}" : JsonSerializer.Serialize(details)
        });
    }

    internal static string Truncate(string? value, int maxLength, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}

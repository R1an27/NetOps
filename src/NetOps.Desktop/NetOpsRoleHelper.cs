// === [CK10] START ===
using System.Text.Json;

namespace NetOps.Desktop;

/// <summary>
/// [CK10] Kết quả phân tích quyền hạn người dùng khớp với Authorization Policy trên NetOps.Server (Program.cs).
/// </summary>
public sealed record NetOpsUserPermissionsCk10(
    IReadOnlyList<string> Roles,
    bool CanReadMetrics,
    bool CanRunCommands,
    bool IsAdmin,
    string DisplayRoleName);

/// <summary>
/// [CK10] Giải mã phần Payload Base64Url của JWT Access Token Keycloak để đọc claim realm_access.roles.
/// </summary>
public static class NetOpsRoleHelper
{
    public const string AdminRole = "NetOpsAdmin";
    public const string OperatorRole = "NetOpsOperator";
    public const string ViewerRole = "NetOpsViewer";

    public static NetOpsUserPermissionsCk10 ResolvePermissions(string? accessToken)
    {
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            return new NetOpsUserPermissionsCk10([], false, false, false, "Chưa đăng nhập");
        }

        var roles = ExtractRealmRoles(accessToken);
        var set = new HashSet<string>(roles, StringComparer.OrdinalIgnoreCase);

        var isAdmin = set.Contains(AdminRole);
        var isOperator = set.Contains(OperatorRole);
        var isViewer = set.Contains(ViewerRole);

        // Khớp 1-1 với Authorization Policies trong src/NetOps.Server/Program.cs:58-81
        var canRunCommands = isAdmin || isOperator;
        var canReadMetrics = canRunCommands || isViewer;

        var displayRole = isAdmin
            ? AdminRole
            : isOperator
                ? OperatorRole
                : isViewer
                    ? ViewerRole
                    : "Chưa cấp Role";

        return new NetOpsUserPermissionsCk10(roles, canReadMetrics, canRunCommands, isAdmin, displayRole);
    }

    public static List<string> ExtractRealmRoles(string? accessToken)
    {
        if (string.IsNullOrWhiteSpace(accessToken))
            return [];

        try
        {
            var parts = accessToken.Split('.');
            if (parts.Length < 2 || string.IsNullOrWhiteSpace(parts[1]))
                return [];

            var base64 = parts[1].Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');

            var payloadBytes = Convert.FromBase64String(base64);
            using var doc = JsonDocument.Parse(payloadBytes);

            if (!doc.RootElement.TryGetProperty("realm_access", out var realmAccess)
                || !realmAccess.TryGetProperty("roles", out var rolesElement)
                || rolesElement.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            var result = new List<string>();
            foreach (var item in rolesElement.EnumerateArray())
            {
                var role = item.GetString();
                if (!string.IsNullOrWhiteSpace(role))
                    result.Add(role);
            }
            return result;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentException)
        {
            return [];
        }
    }
}
// === [CK10] END ===
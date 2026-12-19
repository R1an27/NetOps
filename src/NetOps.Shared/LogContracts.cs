using System.Net;
using System.Text.RegularExpressions;

namespace NetOps.Shared;

// 1. Một dòng log Agent gom được để gửi lên Server
public sealed class AgentLogItemDto
{
    public string Source { get; set; } = string.Empty;   // vd: "sshd", "auth.log", "System", "Application", "OpenSSH"
    public string Level { get; set; } = "Error";         // "Warning" | "Error" | "Critical"
    public string Message { get; set; } = string.Empty;
    public string? SourceIp { get; set; }
    public bool IsSshAuthFailure { get; set; }
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
}

// 2. Gói batch gửi qua SignalR AgentHubService.SubmitAgentLogs
public sealed class SubmitAgentLogsRequest
{
    public string AgentId { get; set; } = string.Empty;
    public List<AgentLogItemDto> Entries { get; set; } = new();
}

// 3. DTO trả về cho REST API GET /api/logs (phục vụ màn hình Logs của CK10)
public sealed record AgentLogEntryDto(
    long Id,
    string AgentId,
    string? Hostname,
    string Source,
    string Level,
    string Message,
    string? SourceIp,
    bool IsSshAuthFailure,
    DateTime OccurredAtUtc,
    DateTime IngestedAtUtc);

// 4. DTO trả về cho GET /api/logs/ssh-suspects (danh sách IP dò mật khẩu SSH)
public sealed record SshBruteForceSuspectDto(
    string SourceIp,
    string AgentId,
    string? Hostname,
    int FailureCount,
    int WindowMinutes,
    bool IsFlagged,
    DateTime FirstAttemptUtc,
    DateTime LastAttemptUtc);

// 5. DTO thống kê nhanh cho GET /api/logs/summary
public sealed record LogSummaryDto(
    int WindowMinutes,
    int WarningCount,
    int ErrorCount,
    int CriticalCount,
    int SshFailureCount,
    int FlaggedIpCount);

// 6. Bộ Regex dùng chung cho cả Agent và Server để trích xuất IP dò mật khẩu SSH
public static partial class SshLogAnalyzer
{
    private static readonly Regex[] FailurePatterns =
    [
        // Linux sshd & Windows OpenSSH: "Failed password for root from 1.2.3.4 port 55123 ssh2"
        new Regex(@"Failed (?:password|publickey|keyboard-interactive) for (?:invalid user )?\S+ from (?<ip>[0-9a-fA-F:.]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled),
        // "Invalid user admin from 1.2.3.4 port 12345"
        new Regex(@"Invalid user \S+ from (?<ip>[0-9a-fA-F:.]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled),
        // PAM: "authentication failure; ... rhost=1.2.3.4"
        new Regex(@"authentication failure;.*?\brhost=(?<ip>[0-9a-fA-F:.]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled),
        // "maximum authentication attempts exceeded for ... from 1.2.3.4"
        new Regex(@"maximum authentication attempts exceeded.*?\bfrom (?<ip>[0-9a-fA-F:.]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled),
        // "Connection closed by authenticating user ... 1.2.3.4"
        new Regex(@"Connection (?:closed|reset) by authenticating user \S+ (?<ip>[0-9a-fA-F:.]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled),
        // Windows Security Event 4625 (Logon Failure): "Source Network Address: 1.2.3.4"
        new Regex(@"Source Network Address:\s*(?<ip>[0-9a-fA-F:.]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled)
    ];

    public static (bool IsSshFailure, string? SourceIp) Analyze(string? source, string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return (false, null);

        foreach (var pattern in FailurePatterns)
        {
            var match = pattern.Match(message);
            if (!match.Success)
                continue;

            var rawIp = match.Groups["ip"].Value.Trim();
            if (IPAddress.TryParse(rawIp, out var parsed) && rawIp != "-")
                return (true, parsed.ToString());

            return (true, null);
        }

        // Trường hợp nguồn là sshd/OpenSSH có từ khóa failed/invalid nhưng không trích được IP
        var isSshSource = !string.IsNullOrWhiteSpace(source)
            && (source.Contains("ssh", StringComparison.OrdinalIgnoreCase)
                || source.Contains("auth", StringComparison.OrdinalIgnoreCase));

        if (isSshSource && (message.Contains("Failed password", StringComparison.OrdinalIgnoreCase)
            || message.Contains("Invalid user", StringComparison.OrdinalIgnoreCase)))
        {
            return (true, null);
        }

        return (false, null);
    }
}

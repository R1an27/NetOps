using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using NetOps.Shared;

namespace NetOps.Agent.Services;

public sealed class LogCollectorService
{
    private const int MaxBatchSize = 80;
    private const int MaxMessageLength = 4000;
    private const int MaxDedupKeys = 1000;

    private readonly ILogger<LogCollectorService> _logger;
    private readonly Queue<string> _recentQueue = new();
    private readonly HashSet<string> _recentSet = new(StringComparer.Ordinal);
    private DateTime _cursorUtc = DateTime.UtcNow.AddMinutes(-5); // Lần đầu gom 5 phút gần nhất

    public LogCollectorService(ILogger<LogCollectorService> logger)
    {
        _logger = logger;
    }

    public async Task<List<AgentLogItemDto>> CollectAsync(CancellationToken ct)
    {
        var sinceUtc = _cursorUtc;
        var nowUtc = DateTime.UtcNow;

        var rawEntries = OperatingSystem.IsWindows()
            ? await CollectWindowsAsync(sinceUtc, ct)
            : OperatingSystem.IsLinux()
                ? await CollectLinuxAsync(sinceUtc, ct)
                : new List<AgentLogItemDto>();

        var result = new List<AgentLogItemDto>();
        foreach (var entry in rawEntries.OrderBy(e => e.OccurredAtUtc))
        {
            var (isSshFail, ip) = SshLogAnalyzer.Analyze(entry.Source, entry.Message);
            entry.IsSshAuthFailure = entry.IsSshAuthFailure || isSshFail;
            if (string.IsNullOrWhiteSpace(entry.SourceIp) && !string.IsNullOrWhiteSpace(ip))
                entry.SourceIp = ip;

            // Chỉ giữ WARN/ERROR/CRITICAL hoặc log đăng nhập SSH thất bại
            if (!entry.IsSshAuthFailure && !IsWarnOrHigher(entry.Level))
                continue;

            if (entry.IsSshAuthFailure && !IsWarnOrHigher(entry.Level))
                entry.Level = "Warning";

            if (entry.Message.Length > MaxMessageLength)
                entry.Message = entry.Message[..MaxMessageLength];

            var dedupKey = $"{entry.OccurredAtUtc.Ticks}|{entry.Source}|{entry.Message}";
            if (!TryRemember(dedupKey))
                continue;

            result.Add(entry);
            if (result.Count >= MaxBatchSize)
                break;
        }

        // Lùi nhẹ 2 giây để tránh lọt log ghi trễ ở ranh giới (đã có dedup chống trùng)
        _cursorUtc = nowUtc.AddSeconds(-2);
        return result;
    }

    private async Task<List<AgentLogItemDto>> CollectWindowsAsync(DateTime sinceUtc, CancellationToken ct)
    {
        var items = new List<AgentLogItemDto>();
        var sinceIso = sinceUtc.ToString("O", CultureInfo.InvariantCulture);

        // Đọc System + Application (Level 1=Critical, 2=Error, 3=Warning) và OpenSSH/Operational (mọi level để bắt SSH fail)
        var script = $@"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$since = [DateTime]::Parse('{sinceIso}').ToUniversalTime().ToLocalTime()
$out = @()
foreach ($log in @('System', 'Application')) {{
    try {{
        $ev = Get-WinEvent -FilterHashtable @{{ LogName=$log; Level=1,2,3; StartTime=$since }} -MaxEvents 40 -ErrorAction SilentlyContinue
        if ($ev) {{ $out += $ev }}
    }} catch {{}}
}}
try {{
    $sshEv = Get-WinEvent -FilterHashtable @{{ LogName='OpenSSH/Operational'; StartTime=$since }} -MaxEvents 40 -ErrorAction SilentlyContinue
    if ($sshEv) {{ $out += $sshEv }}
}} catch {{}}
$out | ForEach-Object {{
    [PSCustomObject]@{{
        Source = if ($_.ProviderName) {{ $_.ProviderName }} else {{ $_.LogName }}
        Level = switch ($_.Level) {{ 1 {{ 'Critical' }} 2 {{ 'Error' }} 3 {{ 'Warning' }} default {{ 'Info' }} }}
        Message = if ($_.Message) {{ $_.Message }} else {{ '' }}
        TimeUtc = $_.TimeCreated.ToUniversalTime().ToString('O')
    }}
}} | ConvertTo-Json -Compress
";

        var json = await RunCommandCaptureAsync("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", script], ct);
        if (string.IsNullOrWhiteSpace(json))
            return items;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in doc.RootElement.EnumerateArray())
                    TryAddWindowsJsonElement(el, items);
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                TryAddWindowsJsonElement(doc.RootElement, items);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Khong parse duoc JSON log Windows.");
        }

        return items;
    }

    private static void TryAddWindowsJsonElement(JsonElement el, List<AgentLogItemDto> items)
    {
        var msg = el.TryGetProperty("Message", out var m) ? m.GetString() : null;
        if (string.IsNullOrWhiteSpace(msg))
            return;

        var src = el.TryGetProperty("Source", out var s) ? s.GetString() ?? "Windows" : "Windows";
        var lvl = el.TryGetProperty("Level", out var l) ? l.GetString() ?? "Warning" : "Warning";
        var timeUtc = el.TryGetProperty("TimeUtc", out var t)
            && DateTime.TryParse(t.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var dt)
            ? dt
            : DateTime.UtcNow;

        items.Add(new AgentLogItemDto
        {
            Source = src,
            Level = lvl,
            Message = msg.Trim(),
            OccurredAtUtc = timeUtc
        });
    }

    private async Task<List<AgentLogItemDto>> CollectLinuxAsync(DateTime sinceUtc, CancellationToken ct)
    {
        var items = new List<AgentLogItemDto>();
        var sinceArg = sinceUtc.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);

        // 1. Gom log hệ thống mức warning..emerg từ journalctl
        var sysOutput = await RunCommandCaptureAsync("journalctl",
            ["-p", "warning..emerg", "--since", sinceArg, "--no-pager", "-n", "50", "-o", "json"], ct);
        ParseJournalJsonLines(sysOutput, items);

        // 2. Gom log riêng của ssh / sshd để không bỏ sót dòng Failed password (thường có priority Info)
        var sshOutput = await RunCommandCaptureAsync("journalctl",
            ["-u", "ssh", "-u", "sshd", "--since", sinceArg, "--no-pager", "-n", "50", "-o", "json"], ct);
        ParseJournalJsonLines(sshOutput, items);

        // Fallback đọc /var/log/auth.log nếu journalctl không có dữ liệu SSH
        if (string.IsNullOrWhiteSpace(sshOutput) && File.Exists("/var/log/auth.log"))
        {
            try
            {
                var tailLines = (await File.ReadAllLinesAsync("/var/log/auth.log", ct))
                    .TakeLast(80);
                foreach (var line in tailLines)
                {
                    if (string.IsNullOrWhiteSpace(line))
                        continue;

                    var (isSshFailure, sourceIp) = SshLogAnalyzer.Analyze("auth.log", line);
                    if (!isSshFailure)
                        continue;

                    items.Add(new AgentLogItemDto
                    {
                        Source = "auth.log",
                        Level = "Warning",
                        Message = line.Trim(),
                        SourceIp = sourceIp,
                        IsSshAuthFailure = true,
                        OccurredAtUtc = DateTime.UtcNow
                    });
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Khong the doc fallback /var/log/auth.log.");
            }
        }

        return items;
    }

    private static void ParseJournalJsonLines(string? output, List<AgentLogItemDto> items)
    {
        if (string.IsNullOrWhiteSpace(output))
            return;

        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                var msg = root.TryGetProperty("MESSAGE", out var m) && m.ValueKind == JsonValueKind.String
                    ? m.GetString()
                    : null;
                if (string.IsNullOrWhiteSpace(msg))
                    continue;

                var src = root.TryGetProperty("SYSLOG_IDENTIFIER", out var s) && s.ValueKind == JsonValueKind.String
                    ? s.GetString() ?? "systemd"
                    : "systemd";

                var prio = root.TryGetProperty("PRIORITY", out var p) ? p.GetString() : "6";
                var level = prio switch
                {
                    "0" or "1" or "2" => "Critical",
                    "3" => "Error",
                    "4" => "Warning",
                    _ => "Info"
                };

                var timeUtc = DateTime.UtcNow;
                if (root.TryGetProperty("__REALTIME_TIMESTAMP", out var ts)
                    && long.TryParse(ts.GetString(), out var micros))
                {
                    timeUtc = DateTimeOffset.FromUnixTimeMilliseconds(micros / 1000).UtcDateTime;
                }

                items.Add(new AgentLogItemDto
                {
                    Source = src,
                    Level = level,
                    Message = msg.Trim(),
                    OccurredAtUtc = timeUtc
                });
            }
            catch
            {
                // Bỏ qua dòng không hợp lệ
            }
        }
    }

    private async Task<string?> RunCommandCaptureAsync(string fileName, string[] arguments, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var arg in arguments)
                psi.ArgumentList.Add(arg);

            using var proc = Process.Start(psi);
            if (proc is null)
                return null;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));

            var outTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var errTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            await Task.WhenAll(outTask, errTask);
            await proc.WaitForExitAsync(timeoutCts.Token);
            return await outTask;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Khong the doc log bang {FileName}", fileName);
            return null;
        }
    }

    private static bool IsWarnOrHigher(string? level) =>
        string.Equals(level, "Warning", StringComparison.OrdinalIgnoreCase)
        || string.Equals(level, "Error", StringComparison.OrdinalIgnoreCase)
        || string.Equals(level, "Critical", StringComparison.OrdinalIgnoreCase);

    private bool TryRemember(string key)
    {
        if (!_recentSet.Add(key))
            return false;

        _recentQueue.Enqueue(key);
        while (_recentQueue.Count > MaxDedupKeys)
            _recentSet.Remove(_recentQueue.Dequeue());

        return true;
    }
}

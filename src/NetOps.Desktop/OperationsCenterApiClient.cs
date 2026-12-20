// === [CK10] START ===
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using NetOps.Shared;
using System.Globalization; // [CK10]

namespace NetOps.Desktop;

/// <summary>
/// [CK10] Gói kết quả chuẩn hóa từ REST API giúp UI phân biệt rõ 200 OK, 403 Forbidden, 409 Conflict và 503.
/// </summary>
public sealed record OperationsApiResult<T>(
    bool IsSuccess,
    int StatusCode,
    T? Data,
    string? ErrorMessage)
{
    public bool IsForbidden => StatusCode == (int)HttpStatusCode.Forbidden;
    public bool IsConflict => StatusCode == (int)HttpStatusCode.Conflict;
}

/// <summary>
/// [CK10] HTTP Client gọi các REST endpoint thực tế của CK06 (Alerts) và CK08 (Disk Cleanup HITL).
/// </summary>
public sealed class OperationsCenterApiClient : IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly Func<CancellationToken, Task<string?>> _getTokenAsync;

    public OperationsCenterApiClient(string baseAddress, Func<CancellationToken, Task<string?>> getTokenAsync)
    {
        _getTokenAsync = getTokenAsync;
        _httpClient = new HttpClient
        {
            BaseAddress = new Uri(baseAddress),
            // Server chờ Agent dọn rác tối đa 60 giây ở pha Approve nên đặt Timeout 75 giây.
            Timeout = TimeSpan.FromSeconds(75)
        };
    }

    // 1. CK06: Lấy danh sách sự kiện cảnh báo có lọc & phân trang
    public Task<OperationsApiResult<PagedResultDto<AlertEventDto>>> GetAlertEventsAsync(
        string? agentId = null,
        string? status = null,
        string? severity = null,
        string? metricType = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        var url =
            $"/api/alerts/events?agentId={Uri.EscapeDataString(agentId ?? "")}" +
            $"&status={Uri.EscapeDataString(status ?? "")}" +
            $"&severity={Uri.EscapeDataString(severity ?? "")}" +
            $"&metricType={Uri.EscapeDataString(metricType ?? "")}" +
            $"&page={page}&pageSize={pageSize}";
        return SendAsync<PagedResultDto<AlertEventDto>>(HttpMethod.Get, url, body: null, ct);
    }

    // 2. CK06: Lấy danh sách quy tắc cảnh báo đang cấu hình trong Prometheus YAML (chỉ đọc)
    public Task<OperationsApiResult<List<AlertRuleInfoDto>>> GetAlertRulesAsync(CancellationToken ct = default) =>
        SendAsync<List<AlertRuleInfoDto>>(HttpMethod.Get, "/api/alerts/rules", body: null, ct);

    // 3. CK06: Xác nhận tiếp nhận sự kiện cảnh báo (Policy RunCommands)
    public Task<OperationsApiResult<AlertEventDto>> AcknowledgeAlertAsync(Guid eventId, CancellationToken ct = default) =>
        SendAsync<AlertEventDto>(HttpMethod.Post, $"/api/alerts/events/{eventId}/acknowledge", body: null, ct);

    // 4. CK08: Lấy danh sách đề xuất dọn Disk (Policy RunCommands -> Viewer sẽ nhận 403)
    public Task<OperationsApiResult<List<DiskCleanupProposalDto>>> GetDiskCleanupProposalsAsync(
        string? agentId = null,
        string? status = null,
        int limit = 50,
        CancellationToken ct = default)
    {
        var url =
            $"/api/disk-cleanup/proposals?agentId={Uri.EscapeDataString(agentId ?? "")}" +
            $"&status={Uri.EscapeDataString(status ?? "")}" +
            $"&limit={limit}";
        return SendAsync<List<DiskCleanupProposalDto>>(HttpMethod.Get, url, body: null, ct);
    }

    // 5. CK08: Phê duyệt và thực thi ngay các thư mục whitelist đã chọn (Policy RunCommands)
    public Task<OperationsApiResult<DiskCleanupProposalDto>> ApproveDiskCleanupProposalAsync(
        Guid proposalId,
        List<string>? selectedTargetKeys,
        CancellationToken ct = default)
    {
        var payload = new ApproveDiskCleanupRequest(selectedTargetKeys);
        return SendAsync<DiskCleanupProposalDto>(
            HttpMethod.Post,
            $"/api/disk-cleanup/proposals/{proposalId}/approve",
            payload,
            ct);
    }

    // 6. CK08: Từ chối đề xuất dọn Disk kèm lý do (Policy RunCommands)
    public Task<OperationsApiResult<DiskCleanupProposalDto>> RejectDiskCleanupProposalAsync(
        Guid proposalId,
        string? reason,
        CancellationToken ct = default)
    {
        var payload = new RejectDiskCleanupRequest(string.IsNullOrWhiteSpace(reason) ? null : reason.Trim());
        return SendAsync<DiskCleanupProposalDto>(
            HttpMethod.Post,
            $"/api/disk-cleanup/proposals/{proposalId}/reject",
            payload,
            ct);
    }

    // 7. CK09: Tra cứu & lọc logs tập trung đa máy có phân trang (Policy ReadMetrics)
    public Task<OperationsApiResult<PagedResultDto<AgentLogEntryDto>>> GetAgentLogsAsync(
        string? agentId = null,
        string? level = null,
        string? source = null,
        string? sourceIp = null,
        bool? isSshAuthFailure = null,
        string? search = null,
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        int page = 1,
        int pageSize = 50,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = new List<string>
        {
            $"page={page}",
            $"pageSize={pageSize}"
        };

        if (!string.IsNullOrWhiteSpace(agentId))
            query.Add($"agentId={Uri.EscapeDataString(agentId.Trim())}");
        if (!string.IsNullOrWhiteSpace(level))
            query.Add($"level={Uri.EscapeDataString(level.Trim())}");
        if (!string.IsNullOrWhiteSpace(source))
            query.Add($"source={Uri.EscapeDataString(source.Trim())}");
        if (!string.IsNullOrWhiteSpace(sourceIp))
            query.Add($"sourceIp={Uri.EscapeDataString(sourceIp.Trim())}");
        // Chỉ gửi bool?/DateTime? khi có giá trị để tránh ASP.NET Core Minimal API trả 400.
        if (isSshAuthFailure.HasValue)
            query.Add($"isSshAuthFailure={(isSshAuthFailure.Value ? "true" : "false")}");
        if (!string.IsNullOrWhiteSpace(search))
            query.Add($"search={Uri.EscapeDataString(search.Trim())}");
        if (fromUtc.HasValue)
            query.Add($"fromUtc={Uri.EscapeDataString(fromUtc.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture))}");
        if (toUtc.HasValue)
            query.Add($"toUtc={Uri.EscapeDataString(toUtc.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture))}");

        var url = "/api/logs?" + string.Join("&", query);
        return SendAsync<PagedResultDto<AgentLogEntryDto>>(HttpMethod.Get, url, body: null, ct);
    }

    // 8. CK09: Lấy danh sách IP nghi vấn / bị đánh dấu SSH Brute-force (Policy ReadMetrics)
    public Task<OperationsApiResult<List<SshBruteForceSuspectDto>>> GetSshBruteForceSuspectsAsync(
        string? agentId = null,
        int windowMinutes = 60,
        int threshold = 5,
        CancellationToken ct = default)
    {
        windowMinutes = Math.Clamp(windowMinutes, 1, 24 * 60);
        threshold = Math.Clamp(threshold, 1, 100);

        var query = new List<string>
        {
            $"windowMinutes={windowMinutes}",
            $"threshold={threshold}"
        };
        if (!string.IsNullOrWhiteSpace(agentId))
            query.Add($"agentId={Uri.EscapeDataString(agentId.Trim())}");

        var url = "/api/logs/ssh-suspects?" + string.Join("&", query);
        return SendAsync<List<SshBruteForceSuspectDto>>(HttpMethod.Get, url, body: null, ct);
    }

    // 9. CK09: Thống kê nhanh 5 thẻ KPI Logs & số IP bị đánh dấu (Policy ReadMetrics)
    public Task<OperationsApiResult<LogSummaryDto>> GetLogSummaryAsync(
        string? agentId = null,
        int windowMinutes = 60,
        int threshold = 5,
        CancellationToken ct = default)
    {
        windowMinutes = Math.Clamp(windowMinutes, 1, 24 * 60);
        threshold = Math.Clamp(threshold, 1, 100);

        var query = new List<string>
        {
            $"windowMinutes={windowMinutes}",
            $"threshold={threshold}"
        };
        if (!string.IsNullOrWhiteSpace(agentId))
            query.Add($"agentId={Uri.EscapeDataString(agentId.Trim())}");

        var url = "/api/logs/summary?" + string.Join("&", query);
        return SendAsync<LogSummaryDto>(HttpMethod.Get, url, body: null, ct);
    }

    private async Task<OperationsApiResult<TResponse>> SendAsync<TResponse>(
        HttpMethod method,
        string url,
        object? body,
        CancellationToken ct)
    {
        try
        {
            var token = await _getTokenAsync(ct);
            using var request = new HttpRequestMessage(method, url);
            if (!string.IsNullOrEmpty(token))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            if (body is not null)
                request.Content = JsonContent.Create(body);

            using var response = await _httpClient.SendAsync(request, ct);
            var code = (int)response.StatusCode;

            if (response.IsSuccessStatusCode)
            {
                var data = await response.Content.ReadFromJsonAsync<TResponse>(cancellationToken: ct);
                return new OperationsApiResult<TResponse>(true, code, data, null);
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized)
                return new OperationsApiResult<TResponse>(false, code, default, "Phiên đăng nhập chưa hợp lệ hoặc đã hết hạn (401).");

            if (response.StatusCode == HttpStatusCode.Forbidden)
                return new OperationsApiResult<TResponse>(false, code, default, "Tài khoản hiện tại không đủ quyền thực hiện thao tác này (403 Forbidden).");

            var detail = await ExtractErrorMessageAsync(response, ct);
            return new OperationsApiResult<TResponse>(false, code, default, detail);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            return new OperationsApiResult<TResponse>(false, 0, default, "Yêu cầu tới Server bị quá thời gian chờ (Timeout).");
        }
        catch (HttpRequestException ex)
        {
            return new OperationsApiResult<TResponse>(false, 0, default, $"Lỗi kết nối mạng tới Server: {ex.Message}");
        }
    }

    private static async Task<string> ExtractErrorMessageAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var raw = await response.Content.ReadAsStringAsync(ct);
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                using var doc = JsonDocument.Parse(raw);
                if (doc.RootElement.TryGetProperty("error", out var errEl) && !string.IsNullOrWhiteSpace(errEl.GetString()))
                    return errEl.GetString()!;
                if (doc.RootElement.TryGetProperty("detail", out var detailEl) && !string.IsNullOrWhiteSpace(detailEl.GetString()))
                    return detailEl.GetString()!;
                if (doc.RootElement.TryGetProperty("title", out var titleEl) && !string.IsNullOrWhiteSpace(titleEl.GetString()))
                    return titleEl.GetString()!;
            }
            catch (JsonException)
            {
            }
        }
        return $"Server trả về HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).";
    }

    public void Dispose() => _httpClient.Dispose();
}
// === [CK10] END ===
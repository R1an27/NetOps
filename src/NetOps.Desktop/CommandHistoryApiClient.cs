// === [CK05] START ===
using System.Net.Http.Headers;
using System.Net.Http.Json;
using NetOps.Shared;

namespace NetOps.Desktop;

/// <summary>
/// [CK05] HTTP Client gọi 4 REST API lịch sử lệnh & gợi ý của CK04 trên NetOps.Server.
/// </summary>
public sealed class CommandHistoryApiClient : IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly Func<CancellationToken, Task<string?>> _getTokenAsync;

    public CommandHistoryApiClient(string baseAddress, Func<CancellationToken, Task<string?>> getTokenAsync)
    {
        _getTokenAsync = getTokenAsync;
        _httpClient = new HttpClient
        {
            BaseAddress = new Uri(baseAddress),
            Timeout = TimeSpan.FromSeconds(10)
        };
    }

    // 1. Lấy danh sách Top lệnh (lọc theo OS hoặc AgentId)
    public async Task<List<TopCommandDto>> GetTopCommandsAsync(
        string? os = null, string? agentId = null, int limit = 10, CancellationToken ct = default)
    {
        var url = $"/api/commands/top?os={Uri.EscapeDataString(os ?? "")}&agentId={Uri.EscapeDataString(agentId ?? "")}&limit={limit}";
        return await GetAsync<List<TopCommandDto>>(url, ct) ?? [];
    }

    // 2. Lấy gợi ý autocomplete theo chuỗi đang gõ
    public async Task<List<TopCommandDto>> GetAutocompleteAsync(
        string query, string? os = null, string? agentId = null, int limit = 8, CancellationToken ct = default)
    {
        var url = $"/api/commands/autocomplete?q={Uri.EscapeDataString(query)}&os={Uri.EscapeDataString(os ?? "")}&agentId={Uri.EscapeDataString(agentId ?? "")}&limit={limit}";
        return await GetAsync<List<TopCommandDto>>(url, ct) ?? [];
    }

    // 3. Lấy danh sách lịch sử lệnh có phân trang & bộ lọc
    public Task<PagedResultDto<CommandExecutionDto>?> GetHistoryAsync(
        string? agentId = null,
        string? os = null,
        string? status = null,
        string? search = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        var url =
            $"/api/commands/history?agentId={Uri.EscapeDataString(agentId ?? "")}" +
            $"&os={Uri.EscapeDataString(os ?? "")}" +
            $"&status={Uri.EscapeDataString(status ?? "")}" +
            $"&search={Uri.EscapeDataString(search ?? "")}" +
            $"&page={page}&pageSize={pageSize}";
        return GetAsync<PagedResultDto<CommandExecutionDto>>(url, ct);
    }

    // 4. Lấy chi tiết 1 lần chạy (kèm OutputText & ErrorOutputText tối đa 128 KB UTF-8)
    public Task<CommandExecutionDto?> GetCommandDetailAsync(string commandId, CancellationToken ct = default) =>
        GetAsync<CommandExecutionDto>($"/api/commands/{Uri.EscapeDataString(commandId)}", ct);

    private async Task<T?> GetAsync<T>(string url, CancellationToken ct)
    {
        try
        {
            var token = await _getTokenAsync(ct);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrEmpty(token))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            using var response = await _httpClient.SendAsync(request, ct);
            return response.IsSuccessStatusCode
                ? await response.Content.ReadFromJsonAsync<T>(cancellationToken: ct)
                : default;
        }
        catch (OperationCanceledException)
        {
            throw; // Để caller biết thao tác bị hủy do debounce/đóng cửa sổ
        }
        catch (Exception)
        {
            return default;
        }
    }

    public void Dispose() => _httpClient.Dispose();
}
// === [CK05] END ===
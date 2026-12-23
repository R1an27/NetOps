using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using NetOps.Shared;

namespace NetOps.Desktop;

/// <summary>
/// [CK11] HTTP Client chuyên gọi 2 API SSH Agentless trên NetOps.Server kèm JWT Bearer Token tự gia hạn.
/// </summary>
public sealed class SshApiClient : IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly Func<CancellationToken, Task<string?>> _getTokenAsync;

    public SshApiClient(string baseAddress, Func<CancellationToken, Task<string?>> getTokenAsync)
    {
        _getTokenAsync = getTokenAsync;
        _httpClient = new HttpClient
        {
            BaseAddress = new Uri(baseAddress),
            // Lệnh SSH tối đa 300s + thời gian bắt tay -> đặt timeout HttpClient 320s để không bị cắt sớm
            Timeout = TimeSpan.FromSeconds(320)
        };
    }

    // Gọi POST /api/ssh/probe-host-key để lấy Host Key SHA-256 của máy đích
    public Task<OperationsApiResult<SshProbeHostKeyResponse>> ProbeHostKeyAsync(
        string host, int port, CancellationToken ct = default) =>
        SendPostAsync<SshProbeHostKeyResponse>("/api/ssh/probe-host-key", new SshProbeHostKeyRequest(host, port), ct);

    // Gọi POST /api/ssh/execute để chạy lệnh SSH có đối chiếu Host Key
    public Task<OperationsApiResult<SshExecuteCommandResponse>> ExecuteCommandAsync(
        SshExecuteCommandRequest request, CancellationToken ct = default) =>
        SendPostAsync<SshExecuteCommandResponse>("/api/ssh/execute", request, ct);

    private async Task<OperationsApiResult<T>> SendPostAsync<T>(string url, object body, CancellationToken ct)
    {
        try
        {
            // Xin token còn hạn từ Form1 (tự động refresh nếu sắp hết hạn)
            var token = await _getTokenAsync(ct);
            if (string.IsNullOrWhiteSpace(token))
                return new OperationsApiResult<T>(false, 401, default, "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.");

            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = JsonContent.Create(body)
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            using var res = await _httpClient.SendAsync(req, ct);
            var code = (int)res.StatusCode;

            if (res.IsSuccessStatusCode)
            {
                var data = await res.Content.ReadFromJsonAsync<T>(cancellationToken: ct);
                return new OperationsApiResult<T>(true, code, data, null);
            }

            // Đọc thông báo lỗi từ JSON { "error": "..." } hoặc ProblemDetails { "detail": "..." } của Server
            var rawErr = await res.Content.ReadAsStringAsync(ct);
            var message = ExtractErrorMessage(rawErr, code);
            return new OperationsApiResult<T>(false, code, default, message);
        }
        catch (OperationCanceledException)
        {
            return new OperationsApiResult<T>(false, 0, default, "Yêu cầu đã bị hủy hoặc quá thời gian chờ.");
        }
        catch (Exception ex)
        {
            return new OperationsApiResult<T>(false, 0, default, $"Lỗi kết nối tới Server: {ex.Message}");
        }
    }

    private static string ExtractErrorMessage(string rawBody, int statusCode)
    {
        if (statusCode == 403)
            return "Bạn không có quyền chạy lệnh SSH (chỉ dành cho NetOpsAdmin / NetOpsOperator).";

        if (!string.IsNullOrWhiteSpace(rawBody))
        {
            try
            {
                using var doc = JsonDocument.Parse(rawBody);
                if (doc.RootElement.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.String)
                    return err.GetString() ?? $"HTTP {statusCode}";
                if (doc.RootElement.TryGetProperty("detail", out var det) && det.ValueKind == JsonValueKind.String)
                    return det.GetString() ?? $"HTTP {statusCode}";
            }
            catch { /* Không phải JSON -> trả văn bản gốc */ }
        }

        return string.IsNullOrWhiteSpace(rawBody) ? $"Lỗi máy chủ (HTTP {statusCode})." : rawBody;
    }

    public void Dispose() => _httpClient.Dispose();
}

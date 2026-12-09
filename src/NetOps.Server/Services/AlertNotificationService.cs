using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using NetOps.Server.Hubs;
using NetOps.Shared;

namespace NetOps.Server.Services;

/// <summary>
/// Đẩy thông báo cảnh báo tới Desktop qua SignalR và gửi song song tới Telegram/Discord (1 lần mỗi sự kiện, không retry mù quáng, không lộ secret).
/// </summary>
public sealed class AlertNotificationService : IDisposable
{
    public const string DesktopAlertGroup = "netops-alerts";

    private readonly IHubContext<NetOpsHub> _desktopHub;
    private readonly IOptions<AlertingOptions> _options;
    private readonly ILogger<AlertNotificationService> _logger;
    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;

    public AlertNotificationService(
        IHubContext<NetOpsHub> desktopHub,
        IOptions<AlertingOptions> options,
        ILogger<AlertNotificationService> logger,
        HttpClient? httpClient = null)
    {
        _desktopHub = desktopHub;
        _options = options;
        _logger = logger;
        _ownsHttpClient = httpClient is null;
        _http = httpClient ?? new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) })
        {
            Timeout = TimeSpan.FromSeconds(5)
        };
    }

    public async Task NotifyAsync(
        AlertNotificationDto notification,
        bool notifyDesktop,
        bool notifyExternal,
        CancellationToken ct = default)
    {
        if (notifyDesktop)
        {
            try
            {
                await _desktopHub.Clients.Group(DesktopAlertGroup).SendAsync("AlertNotification", notification, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning("Không gửi được AlertNotification qua SignalR cho {EventId} ({ErrorType}).",
                    notification.Alert.Id, ex.GetType().Name);
            }
        }

        if (!notifyExternal) return;

        var opts = _options.Value;
        var a = notification.Alert;
        var host = string.IsNullOrWhiteSpace(a.Hostname) ? a.AgentId : $"{a.Hostname} ({a.AgentId})";
        var text = $"[NetOps {notification.EventType.ToUpperInvariant()}][{a.Severity}] {host} — {a.Summary} "
                 + $"(Metric: {a.MetricType}, Value: {a.MetricValue:0.##}, Threshold: {a.ThresholdValue:0.##}, Status: {a.Status})";

        var tasks = new List<Task>(2);
        if (opts.IsTelegramConfigured)
        {
            var tgUrl = $"https://api.telegram.org/bot{opts.Telegram.BotToken.Trim()}/sendMessage";
            tasks.Add(PostWebhookAsync("Telegram", tgUrl, new { chat_id = opts.Telegram.ChatId.Trim(), text }, a.Id, ct));
        }

        if (opts.IsDiscordConfigured)
        {
            tasks.Add(PostWebhookAsync("Discord", opts.Discord.WebhookUrl.Trim(), new { content = text }, a.Id, ct));
        }

        if (tasks.Count > 0) await Task.WhenAll(tasks);
    }

    private async Task PostWebhookAsync(string channel, string url, object payload, Guid eventId, CancellationToken ct)
    {
        try
        {
            using var response = await _http.PostAsJsonAsync(url, payload, ct);
            if (!response.IsSuccessStatusCode)
                _logger.LogWarning("{Channel} trả về HTTP {StatusCode} cho sự kiện {EventId}.", channel, (int)response.StatusCode, eventId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Tuyệt đối không log ex.Message hoặc URL để tránh lộ BotToken / WebhookUrl.
            _logger.LogWarning("Gửi cảnh báo {Channel} thất bại cho sự kiện {EventId} ({ErrorType}).", channel, eventId, ex.GetType().Name);
        }
    }

    public void Dispose()
    {
        if (_ownsHttpClient) _http.Dispose();
    }
}

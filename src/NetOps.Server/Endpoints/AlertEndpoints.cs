using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using NetOps.Server.Data;
using NetOps.Server.Data.Entities;
using NetOps.Server.Hubs;
using NetOps.Shared;

namespace NetOps.Server.Endpoints;

/// <summary>
/// Các endpoint tối giản cho CK06: nhận webhook Alertmanager lưu alert_events + đẩy SignalR, đọc rule từ Prometheus và Acknowledge.
/// </summary>
public static class AlertEndpoints
{
    public const string DesktopAlertGroup = "netops-alerts";
    private static readonly SemaphoreSlim WebhookLock = new(1, 1);

    public sealed record AlertmanagerWebhookPayload(string? Status, List<AlertmanagerAlertItem>? Alerts);

    public sealed record AlertmanagerAlertItem(
        string? Status,
        Dictionary<string, string>? Labels,
        Dictionary<string, string>? Annotations,
        DateTimeOffset? StartsAt,
        DateTimeOffset? EndsAt);

    private sealed record PromRulesResponse(PromRulesData? Data);
    private sealed record PromRulesData(List<PromRuleGroup>? Groups);
    private sealed record PromRuleGroup(List<PromRule>? Rules);
    private sealed record PromRule(string? Name, string? Query, double Duration, Dictionary<string, string>? Labels, string? State);

    public static IEndpointRouteBuilder MapAlertEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/alerts");

        // Endpoint nội bộ nhận webhook từ Alertmanager (không dùng JWT Keycloak, xác thực bằng Bearer WebhookSecret).
        group.MapPost("/webhook", async (
            AlertmanagerWebhookPayload payload,
            HttpRequest httpRequest,
            IConfiguration config,
            IHubContext<NetOpsHub> desktopHub,
            ILoggerFactory loggerFactory,
            [FromServices] IDbContextFactory<NetOpsDbContext>? dbFactory,
            CancellationToken ct = default) =>
        {
            var expectedSecret = config["Alerting:WebhookSecret"];
            if (string.IsNullOrWhiteSpace(expectedSecret))
                return Results.Problem("Chưa cấu hình Alerting:WebhookSecret.", statusCode: StatusCodes.Status503ServiceUnavailable);

            if (!IsBearerTokenValid(httpRequest.Headers.Authorization.ToString(), expectedSecret.Trim()))
                return Results.Unauthorized();

            var hostIds = payload.Alerts?
                .Select(a => a.Labels?.GetValueOrDefault("host_id"))
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => id!)
                .Distinct(StringComparer.Ordinal)
                .ToList() ?? [];

            if (hostIds.Count == 0)
                return Results.Ok(new { processed = 0 });

            var notifications = new List<AlertNotificationDto>();
            var utcNow = DateTime.UtcNow;

            await WebhookLock.WaitAsync(ct);
            try
            {
                await using var db = await dbFactory!.CreateDbContextAsync(ct);
                var knownAgents = await db.Agents.AsNoTracking()
                    .Where(x => hostIds.Contains(x.AgentId))
                    .ToDictionaryAsync(x => x.AgentId, x => x.Hostname, ct);

                var openEvents = await db.AlertEvents
                    .Where(x => hostIds.Contains(x.AgentId) && (x.Status == "Firing" || x.Status == "Acknowledged"))
                    .OrderByDescending(x => x.FiredAtUtc)
                    .ToListAsync(ct);

                foreach (var item in payload.Alerts!)
                {
                    var labels = item.Labels ?? [];
                    if (!labels.TryGetValue("host_id", out var agentId) || !knownAgents.TryGetValue(agentId, out var hostname))
                        continue;

                    var metricType = labels.GetValueOrDefault("metric_type") ?? labels.GetValueOrDefault("alertname") ?? "unknown";
                    var ruleName = labels.GetValueOrDefault("alertname") ?? MapDefaultRuleName(metricType);
                    var severity = labels.GetValueOrDefault("severity") ?? "Warning";
                    var summary = AuditDbExtensions.Truncate(item.Annotations?.GetValueOrDefault("summary"), 512, $"{ruleName} trên {hostname}");
                    double.TryParse(labels.GetValueOrDefault("threshold"), NumberStyles.Float, CultureInfo.InvariantCulture, out var threshold);
                    double.TryParse(item.Annotations?.GetValueOrDefault("value"), NumberStyles.Float, CultureInfo.InvariantCulture, out var value);

                    var open = openEvents.FirstOrDefault(x => x.AgentId == agentId && x.MetricType == metricType);

                    if (string.Equals(item.Status, "firing", StringComparison.OrdinalIgnoreCase))
                    {
                        if (open is not null)
                        {
                            // Chỉ cập nhật số đo mới nhất; giữ nguyên Status (Firing/Acknowledged) và không spam Reminder tới Desktop.
                            open.MetricValue = value;
                            open.Summary = summary;
                            open.LastNotifiedAtUtc = utcNow;
                        }
                        else
                        {
                            var ev = new AlertEventEntity
                            {
                                Id = Guid.NewGuid(), AgentId = agentId, MetricType = metricType,
                                MetricValue = value, ThresholdValue = threshold, Status = "Firing", Severity = severity,
                                Summary = summary, FiredAtUtc = ToUtcOrFallback(item.StartsAt, utcNow), LastNotifiedAtUtc = utcNow
                            };
                            db.AlertEvents.Add(ev);
                            openEvents.Add(ev);
                            notifications.Add(new AlertNotificationDto("Fired", ToDto(ev, ruleName, hostname), utcNow));
                        }
                    }
                    else if (string.Equals(item.Status, "resolved", StringComparison.OrdinalIgnoreCase) && open is not null)
                    {
                        open.Status = "Resolved";
                        open.MetricValue = value;
                        open.Summary = summary;
                        open.ResolvedAtUtc = ToUtcOrFallback(item.EndsAt, utcNow);
                        openEvents.Remove(open);
                        notifications.Add(new AlertNotificationDto("Resolved", ToDto(open, ruleName, hostname), utcNow));
                    }
                }

                if (db.ChangeTracker.HasChanges())
                    await db.SaveChangesAsync(ct);
            }
            finally
            {
                WebhookLock.Release();
            }

            await BroadcastNotificationsAsync(desktopHub, notifications, loggerFactory.CreateLogger("AlertWebhook"), ct);
            return Results.Ok(new { processed = notifications.Count });
        }).AddEndpointFilter(CommandHistoryEndpoints.RequireDbFilter).AllowAnonymous().WithName("ReceiveAlertmanagerWebhook");

        // Đọc rule khai báo trực tiếp từ Prometheus /api/v1/rules?type=alert (1 nguồn sự thật YAML duy nhất).
        group.MapGet("/rules", async (IHttpClientFactory httpClientFactory, CancellationToken ct = default) =>
        {
            try
            {
                var client = httpClientFactory.CreateClient("Prometheus");
                var res = await client.GetFromJsonAsync<PromRulesResponse>("/api/v1/rules?type=alert", ct);
                var result = (res?.Data?.Groups ?? [])
                    .SelectMany(g => g.Rules ?? [])
                    .Select(r => new AlertRuleInfoDto(
                        Name: r.Name ?? string.Empty,
                        MetricType: r.Labels?.GetValueOrDefault("metric_type") ?? "unknown",
                        Severity: r.Labels?.GetValueOrDefault("severity") ?? "Warning",
                        Query: r.Query ?? string.Empty,
                        DurationSeconds: (int)r.Duration,
                        State: r.State ?? "inactive"))
                    .ToList();

                return Results.Ok(result);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Results.Problem($"Không đọc được danh sách alert rule từ Prometheus ({ex.GetType().Name}).",
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        }).RequireAuthorization("ReadMetrics").WithName("GetAlertRules");

        group.MapGet("/events", async (
            [FromServices] IDbContextFactory<NetOpsDbContext>? dbFactory,
            string? agentId, string? status, string? severity, string? metricType,
            int page = 1, int pageSize = 20, CancellationToken ct = default) =>
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 100);

            await using var db = await dbFactory!.CreateDbContextAsync(ct);
            var query = db.AlertEvents.AsNoTracking();

            if (!string.IsNullOrWhiteSpace(agentId)) query = query.Where(x => x.AgentId == agentId.Trim());
            if (CommandHistoryEndpoints.NormalizeExact(status, "Firing", "Acknowledged", "Resolved") is { } st)
                query = query.Where(x => x.Status == st);
            if (CommandHistoryEndpoints.NormalizeExact(severity, "Info", "Warning", "Critical") is { } sev)
                query = query.Where(x => x.Severity == sev);
            if (CommandHistoryEndpoints.NormalizeExact(metricType, "cpu_percent", "memory_percent", "disk_free_gb", "agent_offline", "ssh_bruteforce") is { } mt)
                query = query.Where(x => x.MetricType == mt);

            var totalCount = await query.CountAsync(ct);
            var rows = await query
                .OrderByDescending(x => x.FiredAtUtc)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(x => new { Entity = x, RuleName = x.Rule != null ? x.Rule.Name : null, Hostname = x.Agent != null ? x.Agent.Hostname : null })
                .ToListAsync(ct);

            var items = rows.Select(r => ToDto(r.Entity, r.RuleName ?? MapDefaultRuleName(r.Entity.MetricType), r.Hostname)).ToList();
            return Results.Ok(new PagedResultDto<AlertEventDto>(items, page, pageSize, totalCount));
        }).AddEndpointFilter(CommandHistoryEndpoints.RequireDbFilter).RequireAuthorization("ReadMetrics").WithName("GetAlertEvents");

        group.MapPost("/events/{id:guid}/acknowledge", async (
            Guid id, ClaimsPrincipal user, IAuthorizationService auth,
            [FromServices] IDbContextFactory<NetOpsDbContext>? dbFactory,
            IHubContext<NetOpsHub> desktopHub, ILoggerFactory loggerFactory, CancellationToken ct = default) =>
        {
            AlertEventDto? dto = null;
            var changed = false;
            var now = DateTime.UtcNow;

            await WebhookLock.WaitAsync(ct);
            try
            {
                await using var db = await dbFactory!.CreateDbContextAsync(ct);
                var ev = await db.AlertEvents
                    .Include(x => x.Rule)
                    .Include(x => x.Agent)
                    .FirstOrDefaultAsync(x => x.Id == id, ct);

                if (ev is null) return Results.NotFound();
                if (ev.Status == "Resolved")
                    return Results.Conflict(new { error = "Sự kiện cảnh báo đã ở trạng thái Resolved." });

                if (ev.Status == "Firing")
                {
                    ev.Status = "Acknowledged";
                    ev.AcknowledgedBy = user.GetUsername(user.GetUserId());
                    ev.AcknowledgedAtUtc = now;
                    db.AddAuditLog(user, await auth.ResolveRunRoleAsync(user), "AlertEventAcknowledged", "AlertEvent", id.ToString(), correlationId: id.ToString());
                    await db.SaveChangesAsync(ct);
                    changed = true;
                }

                dto = ToDto(ev, ev.Rule?.Name ?? MapDefaultRuleName(ev.MetricType), ev.Agent?.Hostname);
            }
            finally
            {
                WebhookLock.Release();
            }

            if (changed)
                await BroadcastNotificationsAsync(desktopHub, [new AlertNotificationDto("Acknowledged", dto, now)], loggerFactory.CreateLogger("AlertWebhook"), ct);

            return Results.Ok(dto);
        }).AddEndpointFilter(CommandHistoryEndpoints.RequireDbFilter).RequireAuthorization("RunCommands").WithName("AcknowledgeAlertEvent");

        return app;
    }

    private static async Task BroadcastNotificationsAsync(
        IHubContext<NetOpsHub> desktopHub, IEnumerable<AlertNotificationDto> notifications, ILogger logger, CancellationToken ct)
    {
        foreach (var dto in notifications)
        {
            try { await desktopHub.Clients.Group(DesktopAlertGroup).SendAsync("AlertNotification", dto, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Không gửi được SignalR AlertNotification cho {EventId} ({ErrorType}).", dto.Alert.Id, ex.GetType().Name);
            }
        }
    }

    private static bool IsBearerTokenValid(string header, string expectedSecret)
    {
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return false;
        var incoming = Encoding.UTF8.GetBytes(header["Bearer ".Length..].Trim());
        var expected = Encoding.UTF8.GetBytes(expectedSecret);
        return CryptographicOperations.FixedTimeEquals(incoming, expected);
    }

    private static DateTime ToUtcOrFallback(DateTimeOffset? value, DateTime fallbackUtc) =>
        value is { Year: >= 2000 } ts ? ts.UtcDateTime : fallbackUtc;

    private static string MapDefaultRuleName(string metricType) => metricType switch
    {
        "ssh_bruteforce" => "SshBruteForce",
        "cpu_percent" => "HighCpuUsage",
        "memory_percent" => "HighRamUsage",
        "disk_free_gb" => "LowDiskSpace",
        "agent_offline" => "AgentOffline",
        _ => metricType
    };

    private static AlertEventDto ToDto(AlertEventEntity x, string? ruleName, string? hostname) => new(
        x.Id, x.RuleId, ruleName, x.AgentId, hostname, x.MetricType, x.MetricValue, x.ThresholdValue,
        x.Status, x.Severity, x.Summary, x.FiredAtUtc, x.LastNotifiedAtUtc, x.AcknowledgedBy, x.AcknowledgedAtUtc, x.ResolvedAtUtc);
}

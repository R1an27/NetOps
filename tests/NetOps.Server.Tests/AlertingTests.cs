using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NetOps.Server.Data;
using NetOps.Server.Data.Entities;
using NetOps.Server.Hubs;
using NetOps.Server.Services;
using NetOps.Shared;
using Xunit;

namespace NetOps.Server.Tests;

public class AlertingTests
{
    [Fact]
    public async Task ResourceThresholdRequiresSustainedDurationAndResetsOnDrop()
    {
        await using var sqlite = await TestInfrastructure.CreateSqliteDatabaseAsync();
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));
        var connections = new AgentConnectionManager(NullLogger<AgentConnectionManager>.Instance, time);
        var hubRecorder = new RecordingDesktopHubContext();
        var httpRecorder = new RecordingWebhookHandler();
        var options = CreateOptions(staleAfter: 30, startupGrace: 0, repeatCooldown: 300);

        await TestInfrastructure.SeedAgentAsync(sqlite.Factory, "win-01", "WIN-01", totalMemoryBytes: 16L * 1024 * 1024 * 1024, seenUtc: time.GetUtcNow().UtcDateTime);
        var ruleId = await SeedRuleAsync(sqlite.Factory, "High CPU", "cpu_percent", "GreaterThan", 85, 30, "Warning");
        var monitor = CreateMonitor(sqlite.Factory, connections, hubRecorder, httpRecorder, options, time);

        connections.Register("conn-1", TestInfrastructure.CreateAgentInfo("win-01", totalMemoryBytes: 16L * 1024 * 1024 * 1024));
        connections.UpdateHeartbeat("win-01", "conn-1", new HeartbeatMessage { AgentId = "win-01", CpuUsagePercent = 90 });

        await monitor.EvaluateOnceAsync(); // t = 0s
        Assert.Empty(hubRecorder.Messages);

        time.Advance(TimeSpan.FromSeconds(20)); // t = 20s: tụt dưới ngưỡng -> reset
        connections.UpdateHeartbeat("win-01", "conn-1", new HeartbeatMessage { AgentId = "win-01", CpuUsagePercent = 50 });
        await monitor.EvaluateOnceAsync();
        Assert.Empty(hubRecorder.Messages);

        time.Advance(TimeSpan.FromSeconds(5)); // t = 25s: vượt ngưỡng lại
        connections.UpdateHeartbeat("win-01", "conn-1", new HeartbeatMessage { AgentId = "win-01", CpuUsagePercent = 92 });
        await monitor.EvaluateOnceAsync();
        Assert.Empty(hubRecorder.Messages);

        time.Advance(TimeSpan.FromSeconds(20)); // t = 45s (20s < 30s)
        connections.UpdateHeartbeat("win-01", "conn-1", new HeartbeatMessage { AgentId = "win-01", CpuUsagePercent = 93 });
        await monitor.EvaluateOnceAsync();
        Assert.Empty(hubRecorder.Messages);

        time.Advance(TimeSpan.FromSeconds(10)); // t = 55s (đủ 30s) -> Firing + Telegram + Discord
        connections.UpdateHeartbeat("win-01", "conn-1", new HeartbeatMessage { AgentId = "win-01", CpuUsagePercent = 94 });
        await monitor.EvaluateOnceAsync();

        var fired = Assert.Single(hubRecorder.Messages);
        Assert.Equal("Fired", fired.EventType);
        Assert.Equal(ruleId, fired.Alert.RuleId);
        Assert.Equal(2, httpRecorder.Requests.Count);

        time.Advance(TimeSpan.FromSeconds(10)); // hồi phục -> Resolved
        connections.UpdateHeartbeat("win-01", "conn-1", new HeartbeatMessage { AgentId = "win-01", CpuUsagePercent = 40 });
        await monitor.EvaluateOnceAsync();

        Assert.Equal(2, hubRecorder.Messages.Count);
        Assert.Equal("Resolved", hubRecorder.Messages[1].EventType);
    }

    [Fact]
    public async Task AgentOfflineRespectsStartupGraceAndResolvesOnReconnect()
    {
        await using var sqlite = await TestInfrastructure.CreateSqliteDatabaseAsync();
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));
        var connections = new AgentConnectionManager(NullLogger<AgentConnectionManager>.Instance, time);
        var hubRecorder = new RecordingDesktopHubContext();
        var httpRecorder = new RecordingWebhookHandler();
        var options = CreateOptions(staleAfter: 30, startupGrace: 35, repeatCooldown: 300);

        await TestInfrastructure.SeedAgentAsync(sqlite.Factory, "lnx-01", "LNX-01", "Ubuntu 24.04", 8L * 1024 * 1024 * 1024, time.GetUtcNow().UtcDateTime);
        await SeedRuleAsync(sqlite.Factory, "Agent Offline", "agent_offline", "GreaterThan", 30, 0, "Critical");
        var monitor = CreateMonitor(sqlite.Factory, connections, hubRecorder, httpRecorder, options, time);

        time.Advance(TimeSpan.FromSeconds(10)); // Trong StartupGrace 35s
        await monitor.EvaluateOnceAsync();
        Assert.Empty(hubRecorder.Messages);

        time.Advance(TimeSpan.FromSeconds(30)); // Hết grace + > 30s -> Firing
        await monitor.EvaluateOnceAsync();

        var fired = Assert.Single(hubRecorder.Messages);
        Assert.Equal("Fired", fired.EventType);
        Assert.Equal("agent_offline", fired.Alert.MetricType);

        time.Advance(TimeSpan.FromSeconds(5)); // Reconnect -> Resolved
        connections.Register("conn-lnx", TestInfrastructure.CreateAgentInfo("lnx-01", "Ubuntu 24.04", 8L * 1024 * 1024 * 1024));
        await monitor.EvaluateOnceAsync();

        Assert.Equal(2, hubRecorder.Messages.Count);
        Assert.Equal("Resolved", hubRecorder.Messages[1].EventType);
    }

    [Fact]
    public async Task StaleOrUnavailableMetricsDoNotFireOrFalselyResolveResourceAlerts()
    {
        await using var sqlite = await TestInfrastructure.CreateSqliteDatabaseAsync();
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));
        var connections = new AgentConnectionManager(NullLogger<AgentConnectionManager>.Instance, time);
        var hubRecorder = new RecordingDesktopHubContext();
        var httpRecorder = new RecordingWebhookHandler();
        var options = CreateOptions(staleAfter: 30, startupGrace: 0, repeatCooldown: 300);

        await TestInfrastructure.SeedAgentAsync(sqlite.Factory, "win-stale", "WIN-STALE", totalMemoryBytes: 0, seenUtc: time.GetUtcNow().UtcDateTime);
        var cpuRuleId = await SeedRuleAsync(sqlite.Factory, "High CPU", "cpu_percent", "GreaterThan", 85, 0, "Warning");
        await SeedRuleAsync(sqlite.Factory, "High RAM", "memory_percent", "GreaterThan", 85, 0, "Warning");

        var monitor = CreateMonitor(sqlite.Factory, connections, hubRecorder, httpRecorder, options, time);
        connections.Register("conn-s", TestInfrastructure.CreateAgentInfo("win-stale", totalMemoryBytes: 0));
        connections.UpdateHeartbeat("win-stale", "conn-s", new HeartbeatMessage
        {
            AgentId = "win-stale", CpuUsagePercent = 95, MemoryUsedBytes = 4_000_000_000
        });

        await monitor.EvaluateOnceAsync();
        Assert.Single(hubRecorder.Messages); // RAM unavailable bị bỏ qua

        time.Advance(TimeSpan.FromSeconds(35)); // Stale > 30s -> giữ Firing, KHÔNG resolve nhầm
        await monitor.EvaluateOnceAsync();

        await using var db = sqlite.Factory.CreateDbContext();
        var cpuEvent = await db.AlertEvents.SingleAsync(x => x.RuleId == cpuRuleId);
        Assert.Equal("Firing", cpuEvent.Status);
        Assert.Single(hubRecorder.Messages);
    }

    [Fact]
    public async Task AntiSpamCooldownRestartDeduplicationAndAcknowledgeSilence()
    {
        await using var sqlite = await TestInfrastructure.CreateSqliteDatabaseAsync();
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));
        var connections = new AgentConnectionManager(NullLogger<AgentConnectionManager>.Instance, time);
        var hubRecorder = new RecordingDesktopHubContext();
        var httpRecorder = new RecordingWebhookHandler();
        var options = CreateOptions(staleAfter: 30, startupGrace: 0, repeatCooldown: 300);

        await TestInfrastructure.SeedAgentAsync(sqlite.Factory, "win-01", "WIN-01", seenUtc: time.GetUtcNow().UtcDateTime);
        await SeedRuleAsync(sqlite.Factory, "High CPU", "cpu_percent", "GreaterThan", 80, 0, "Warning");

        var monitor = CreateMonitor(sqlite.Factory, connections, hubRecorder, httpRecorder, options, time);
        connections.Register("conn-1", TestInfrastructure.CreateAgentInfo("win-01"));
        connections.UpdateHeartbeat("win-01", "conn-1", new HeartbeatMessage { AgentId = "win-01", CpuUsagePercent = 90 });

        await monitor.EvaluateOnceAsync(); // Fired
        Assert.Single(hubRecorder.Messages);

        time.Advance(TimeSpan.FromSeconds(60)); // < 300s cooldown
        connections.UpdateHeartbeat("win-01", "conn-1", new HeartbeatMessage { AgentId = "win-01", CpuUsagePercent = 91 });
        await monitor.EvaluateOnceAsync();
        Assert.Single(hubRecorder.Messages);

        time.Advance(TimeSpan.FromSeconds(250)); // >= 300s -> Reminder
        connections.UpdateHeartbeat("win-01", "conn-1", new HeartbeatMessage { AgentId = "win-01", CpuUsagePercent = 92 });
        await monitor.EvaluateOnceAsync();
        Assert.Equal("Reminder", hubRecorder.Messages[1].EventType);

        // Mô phỏng restart bằng instance mới -> không tạo event trùng trong DB
        time.Advance(TimeSpan.FromSeconds(10));
        connections.UpdateHeartbeat("win-01", "conn-1", new HeartbeatMessage { AgentId = "win-01", CpuUsagePercent = 93 });
        var restarted = CreateMonitor(sqlite.Factory, connections, hubRecorder, httpRecorder, options, time);
        await restarted.EvaluateOnceAsync();

        var eventId = hubRecorder.Messages[0].Alert.Id;
        await using (var db = sqlite.Factory.CreateDbContext())
        {
            Assert.Equal(1, await db.AlertEvents.CountAsync());
            await db.AlertEvents.Where(x => x.Id == eventId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Acknowledged"));
        }

        // Sau Acknowledge -> vượt cooldown vẫn im lặng hoàn toàn
        var externalBefore = httpRecorder.Requests.Count;
        time.Advance(TimeSpan.FromSeconds(400));
        connections.UpdateHeartbeat("win-01", "conn-1", new HeartbeatMessage { AgentId = "win-01", CpuUsagePercent = 95 });
        await restarted.EvaluateOnceAsync();
        Assert.Equal(externalBefore, httpRecorder.Requests.Count);
    }

    [Fact]
    public async Task ExternalWebhookFailureDoesNotRetryBlindlyOrLeakSecretsToLogs()
    {
        var hubRecorder = new RecordingDesktopHubContext();
        var failingHandler = new FailingWebhookHandler("https://api.telegram.org/botSECRET_TG_TOKEN_123/sendMessage");
        var logCollector = new CollectingLogger<AlertNotificationService>();
        var options = Options.Create(new AlertingOptions
        {
            Telegram = new TelegramAlertOptions { BotToken = "SECRET_TG_TOKEN_123", ChatId = "99999" },
            Discord = new DiscordAlertOptions { WebhookUrl = "https://discord.com/api/webhooks/111/SECRET_DISCORD_XYZ" }
        });

        using var notifier = new AlertNotificationService(hubRecorder, options, logCollector, new HttpClient(failingHandler));
        var alert = new AlertEventDto(
            Guid.NewGuid(), Guid.NewGuid(), "High CPU", "win-01", "WIN-01",
            "cpu_percent", 95, 85, "Firing", "Warning", "CPU 95%", DateTime.UtcNow, DateTime.UtcNow, null, null, null);

        await notifier.NotifyAsync(new AlertNotificationDto("Fired", alert, DateTime.UtcNow), true, true);

        Assert.Equal(2, failingHandler.Attempts); // Chỉ gửi đúng 1 lần mỗi kênh, không retry mù quáng
        Assert.NotEmpty(logCollector.Messages);
        Assert.All(logCollector.Messages, msg =>
        {
            Assert.DoesNotContain("SECRET_TG_TOKEN_123", msg);
            Assert.DoesNotContain("SECRET_DISCORD_XYZ", msg);
        });
    }

    [Fact]
    public async Task AlertApiEnforcesRbacValidationAtomicAcknowledgeOrphanCleanupAnd503()
    {
        await using var sqlite = await TestInfrastructure.CreateSqliteDatabaseAsync();
        await TestInfrastructure.SeedAgentAsync(sqlite.Factory, "win-01", "WIN-01");
        var ruleId = await SeedRuleAsync(sqlite.Factory, "CPU Alert", "cpu_percent", "GreaterThan", 85, 30, "Warning");
        var eventId = Guid.NewGuid();
        await using (var db = sqlite.Factory.CreateDbContext())
        {
            db.AlertEvents.Add(new AlertEventEntity
            {
                Id = eventId, RuleId = ruleId, AgentId = "win-01", MetricType = "cpu_percent",
                MetricValue = 91, ThresholdValue = 85, Status = "Firing", Severity = "Warning",
                Summary = "CPU at 91%", FiredAtUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        using var server = new NetOpsApiTestServer(sqlite.Factory, new Dictionary<string, string?>
        {
            ["Alerting:Telegram:BotToken"] = "API_SECRET_TG",
            ["Alerting:Telegram:ChatId"] = "10001",
            ["Alerting:Discord:WebhookUrl"] = "https://discord.com/api/webhooks/1/API_SECRET_DISCORD"
        });
        using var anon = server.CreateClient();
        using var viewer = server.CreateAuthenticatedClient("v-1", "viewer", "NetOpsViewer");
        using var op = server.CreateAuthenticatedClient("op-1", "operator1", "NetOpsOperator");
        using var admin = server.CreateAuthenticatedClient("ad-1", "admin1", "NetOpsAdmin");

        // 1. 401 khi thiếu token; Viewer đọc rules/events được, không được ack hay CRUD rule
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/alerts/rules")).StatusCode);
        Assert.Contains((await viewer.GetFromJsonAsync<List<AlertRuleDto>>("/api/alerts/rules"))!, r => r.Id == ruleId);
        Assert.Equal(1, (await viewer.GetFromJsonAsync<PagedResultDto<AlertEventDto>>("/api/alerts/events"))!.TotalCount);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"/api/alerts/events/{eventId}/acknowledge", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync("/api/alerts/rules", new UpsertAlertRuleRequest { Name = "X", ThresholdValue = 90 })).StatusCode);

        // 2. Operator Acknowledge nguyên tử + ghi AuditLog; Operator bị chặn CRUD rule
        var ackResp = await op.PostAsync($"/api/alerts/events/{eventId}/acknowledge", null);
        Assert.Equal(HttpStatusCode.OK, ackResp.StatusCode);
        Assert.Equal("Acknowledged", (await ackResp.Content.ReadFromJsonAsync<AlertEventDto>())!.Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await op.PostAsJsonAsync("/api/alerts/rules", new UpsertAlertRuleRequest { Name = "X", ThresholdValue = 90 })).StatusCode);

        // 3. Admin validation metric-specific (cpu > 100%, agent_offline < 1 -> 400 BadRequest)
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/alerts/rules", new UpsertAlertRuleRequest
        {
            Name = "Invalid CPU", MetricType = "cpu_percent", ThresholdValue = 150
        })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/alerts/rules", new UpsertAlertRuleRequest
        {
            Name = "Invalid Offline", MetricType = "agent_offline", ThresholdValue = 0
        })).StatusCode);

        // 4. Create rule với ForDurationSeconds=0 & IsEnabled=false (giữ đúng không bị EF default 30/true ghi đè)
        var createResp = await admin.PostAsJsonAsync("/api/alerts/rules", new UpsertAlertRuleRequest
        {
            Name = "Offline Quick", AgentId = "win-01", MetricType = "agent_offline",
            Operator = "GreaterThan", ThresholdValue = 30, ForDurationSeconds = 0, Severity = "Critical",
            NotifyDesktop = true, NotifyExternal = false, IsEnabled = false
        });
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var created = await createResp.Content.ReadFromJsonAsync<AlertRuleDto>();
        Assert.Equal(0, created!.ForDurationSeconds);
        Assert.False(created.IsEnabled);

        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/alerts/rules/{created.Id}", new UpsertAlertRuleRequest
        {
            Name = "Offline Updated", AgentId = "win-01", MetricType = "agent_offline",
            ThresholdValue = 45, ForDurationSeconds = 0, Severity = "Critical", IsEnabled = true
        })).StatusCode);

        // 5. Xóa rule gốc đang có event Acknowledged -> event mồ côi phải tự Resolved, sau đó Acknowledge trả 409 Conflict
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/alerts/rules/{ruleId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await op.PostAsync($"/api/alerts/events/{eventId}/acknowledge", null)).StatusCode);

        await using var verifyDb = sqlite.Factory.CreateDbContext();
        var closedEv = await verifyDb.AlertEvents.SingleAsync(x => x.Id == eventId);
        Assert.Equal("Resolved", closedEv.Status);
        Assert.NotNull(closedEv.ResolvedAtUtc);
        Assert.True(await verifyDb.AuditLogs.AnyAsync(x => x.Action == "AlertEventAcknowledged"));
        Assert.True(await verifyDb.AuditLogs.AnyAsync(x => x.Action == "AlertRuleCreated"));
        Assert.True(await verifyDb.AuditLogs.AnyAsync(x => x.Action == "AlertRuleDeleted"));

        // 6. Thiếu DB -> 503 Service Unavailable
        using var offlineServer = new NetOpsApiTestServer(dbFactory: null);
        using var offlineViewer = offlineServer.CreateAuthenticatedClient("v-1", "viewer", "NetOpsViewer");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await offlineViewer.GetAsync("/api/alerts/rules")).StatusCode);
    }

    private static AlertMonitorService CreateMonitor(
        IDbContextFactory<NetOpsDbContext> dbFactory, AgentConnectionManager connections,
        RecordingDesktopHubContext hub, HttpMessageHandler handler, AlertingOptions options, TimeProvider time)
    {
        var opts = Options.Create(options);
        var notifier = new AlertNotificationService(hub, opts, NullLogger<AlertNotificationService>.Instance, new HttpClient(handler));
        return new AlertMonitorService(connections, notifier, opts, NullLogger<AlertMonitorService>.Instance, dbFactory, time);
    }

    private static AlertingOptions CreateOptions(int staleAfter, int startupGrace, int repeatCooldown) => new()
    {
        Enabled = true, StaleAfterSeconds = staleAfter, StartupGraceSeconds = startupGrace,
        RepeatCooldownSeconds = repeatCooldown, SeedDefaultRules = false,
        Telegram = new TelegramAlertOptions { BotToken = "TG_TOKEN", ChatId = "12345" },
        Discord = new DiscordAlertOptions { WebhookUrl = "https://discord.com/api/webhooks/1/abc" }
    };

    private static async Task<Guid> SeedRuleAsync(
        IDbContextFactory<NetOpsDbContext> factory, string name, string metricType, string op,
        double threshold, int forDurationSeconds, string severity)
    {
        var id = Guid.NewGuid();
        var now = DateTime.UtcNow;
        await using var db = await factory.CreateDbContextAsync();
        var rule = new AlertRuleEntity
        {
            Id = id, Name = name, MetricType = metricType, Operator = op, ThresholdValue = threshold,
            ForDurationSeconds = forDurationSeconds, Severity = severity, NotifyDesktop = true, NotifyExternal = true,
            IsEnabled = true, CreatedBy = "test", CreatedAtUtc = now, UpdatedAtUtc = now
        };
        db.AlertRules.Add(rule);
        await db.SaveChangesAsync();
        if (rule.ForDurationSeconds != forDurationSeconds)
        {
            rule.ForDurationSeconds = forDurationSeconds;
            await db.SaveChangesAsync();
        }
        return id;
    }

    private sealed class MutableTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _now = initialUtc;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }

    private sealed class RecordingDesktopHubContext : IHubContext<NetOpsHub>
    {
        public List<AlertNotificationDto> Messages { get; } = new();
        public IHubClients Clients => new RecordingClients(Messages);
        public IGroupManager Groups => throw new NotImplementedException();

        private sealed class RecordingClients(List<AlertNotificationDto> messages) : IHubClients
        {
            public IClientProxy All => throw new NotImplementedException();
            public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotImplementedException();
            public IClientProxy Client(string connectionId) => throw new NotImplementedException();
            public IClientProxy Clients(IReadOnlyList<string> connectionIds) => throw new NotImplementedException();
            public IClientProxy Group(string groupName)
            {
                Assert.Equal(AlertNotificationService.DesktopAlertGroup, groupName);
                return new RecordingProxy(messages);
            }
            public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => throw new NotImplementedException();
            public IClientProxy Groups(IReadOnlyList<string> groupNames) => throw new NotImplementedException();
            public IClientProxy User(string userId) => throw new NotImplementedException();
            public IClientProxy Users(IReadOnlyList<string> userIds) => throw new NotImplementedException();
        }

        private sealed class RecordingProxy(List<AlertNotificationDto> messages) : IClientProxy
        {
            public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
            {
                Assert.Equal("AlertNotification", method);
                messages.Add((AlertNotificationDto)args[0]!);
                return Task.CompletedTask;
            }
        }
    }

    private sealed class RecordingWebhookHandler : HttpMessageHandler
    {
        public List<string> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add($"{request.RequestUri}|{body}");
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class FailingWebhookHandler(string secretUrl) : HttpMessageHandler
    {
        public int Attempts { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Attempts++;
            if (request.RequestUri?.Host.Contains("telegram", StringComparison.OrdinalIgnoreCase) == true)
                throw new HttpRequestException($"Failed calling {secretUrl}");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }
    }

    private sealed class CollectingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = new();
        public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception) + (exception is null ? "" : $" | {exception}"));

        private sealed class NullScope : IDisposable { public static readonly NullScope Instance = new(); public void Dispose() { } }
    }
}

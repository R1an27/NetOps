using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using NetOps.Server.Data.Entities;
using NetOps.Server.Endpoints;
using NetOps.Server.Hubs;
using NetOps.Server.Services;
using NetOps.Shared;
using Xunit;

namespace NetOps.Server.Tests;

public class AlertingTests
{
    private const string WebhookSecret = "test-alertmanager-secret";

    [Fact]
    public void AgentMetricsExporterTracksTotalMemoryAndHeartbeatAgeWithStartupGrace()
    {
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 10, 1, 0, 0, TimeSpan.Zero));
        var connections = new AgentConnectionManager(NullLogger<AgentConnectionManager>.Instance, time);
        connections.SeedKnownAgents([TestInfrastructure.CreateAgentInfo("offline-boot", "Ubuntu 24.04", 8_000_000_000)]);

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Prometheus:BaseUrl"] = "http://127.0.0.1:19999"
        }).Build();

        using var exporter = new AgentMetricsExporter(connections, config, NullLogger<AgentMetricsExporter>.Instance, time);

        // t=0..10s: agent chưa kết nối vẫn trong StartupGrace (35s) -> chưa phát age > 30 gây bão restart
        time.Advance(TimeSpan.FromSeconds(10));
        Assert.Empty(exporter.ObserveHeartbeatAges());

        // win-01 đăng ký & gửi heartbeat -> phát total memory + age gần 0s
        connections.Register("c1", TestInfrastructure.CreateAgentInfo("win-01", "Windows 11", 16_000_000_000));
        connections.UpdateHeartbeat("win-01", "c1", new HeartbeatMessage { AgentId = "win-01", CpuUsagePercent = 91 });

        Assert.Single(exporter.ObserveMetrics<long>(c => c.Info.TotalMemoryBytes > 0 ? c.Info.TotalMemoryBytes : null),
            m => (string)m.Tags.ToArray()[0].Value! == "win-01" && m.Value == 16_000_000_000);
        Assert.Single(exporter.ObserveHeartbeatAges(), m => (string)m.Tags.ToArray()[0].Value! == "win-01" && m.Value == 0.0);

        // t=41s (ngừng heartbeat 31s): vượt Stale (30s) -> không phát total memory stale nữa, age = 31s cho rule Offline (>30)
        time.Advance(TimeSpan.FromSeconds(31));
        Assert.Empty(exporter.ObserveMetrics<long>(c => c.Info.TotalMemoryBytes > 0 ? c.Info.TotalMemoryBytes : null));

        var ages = exporter.ObserveHeartbeatAges().ToDictionary(m => (string)m.Tags.ToArray()[0].Value!, m => m.Value);
        Assert.Equal(31.0, ages["win-01"]);
        Assert.Equal(41.0, ages["offline-boot"]); // Hết StartupGrace 35s

        // Reconnect lại -> age về 0s
        connections.Register("c2", TestInfrastructure.CreateAgentInfo("win-01", "Windows 11", 16_000_000_000));
        Assert.Equal(0.0, exporter.ObserveHeartbeatAges().Single(m => (string)m.Tags.ToArray()[0].Value! == "win-01").Value);
    }

    [Fact]
    public async Task WebhookRequiresSecretDeduplicatesFiringPreservesAcknowledgedAndResolvesMixedBatches()
    {
        await using var sqlite = await TestInfrastructure.CreateSqliteDatabaseAsync();
        await TestInfrastructure.SeedAgentAsync(sqlite.Factory, "win-01", "WIN-01");
        await TestInfrastructure.SeedAgentAsync(sqlite.Factory, "lnx-01", "LNX-01", "Ubuntu 24.04");

        var hubRecorder = new RecordingDesktopHubContext();

        // 1. Khi chưa cấu hình WebhookSecret -> 503
        using (var unconfiguredServer = new NetOpsApiTestServer(sqlite.Factory))
        using (var unconfiguredClient = unconfiguredServer.CreateClient())
        {
            var resp = await PostWebhookAsync(unconfiguredClient, "any", new { status = "firing", alerts = Array.Empty<object>() });
            Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
        }

        using var server = new NetOpsApiTestServer(
            sqlite.Factory,
            new Dictionary<string, string?> { ["Alerting:WebhookSecret"] = WebhookSecret },
            services =>
            {
                services.RemoveAll<IHubContext<NetOpsHub>>();
                services.AddSingleton<IHubContext<NetOpsHub>>(hubRecorder);
            });

        using var rawClient = server.CreateClient();
        using var opClient = server.CreateAuthenticatedClient("op-1", "operator1", "NetOpsOperator");

        // 2. Sai secret -> 401
        var badAuth = await PostWebhookAsync(rawClient, "wrong-secret", new
        {
            status = "firing",
            alerts = new[] { BuildAlertPayload("firing", "HighCpuUsage", "win-01", "cpu_percent", "Warning", "85", "91.5", "CPU 91.5%") }
        });
        Assert.Equal(HttpStatusCode.Unauthorized, badAuth.StatusCode);

        // 3. Firing lần 1 -> tạo 1 event + đẩy SignalR "Fired"
        var fire1 = await PostWebhookAsync(rawClient, WebhookSecret, new
        {
            status = "firing",
            alerts = new[] { BuildAlertPayload("firing", "HighCpuUsage", "win-01", "cpu_percent", "Warning", "85", "91.5", "CPU 91.5%") }
        });
        Assert.Equal(HttpStatusCode.OK, fire1.StatusCode);
        Assert.Equal("Fired", Assert.Single(hubRecorder.Messages).EventType);

        // 4. Firing lặp lại -> không tạo bản ghi trùng, cập nhật MetricValue & không spam SignalR Desktop
        var fire2 = await PostWebhookAsync(rawClient, WebhookSecret, new
        {
            status = "firing",
            alerts = new[] { BuildAlertPayload("firing", "HighCpuUsage", "win-01", "cpu_percent", "Warning", "85", "94.0", "CPU 94.0%") }
        });
        Assert.Equal(HttpStatusCode.OK, fire2.StatusCode);
        Assert.Single(hubRecorder.Messages);

        Guid eventId;
        await using (var db = sqlite.Factory.CreateDbContext())
        {
            var ev = await db.AlertEvents.SingleAsync();
            eventId = ev.Id;
            Assert.Equal(94.0, ev.MetricValue);
            Assert.True(ev.FiredAtUtc.Year >= 2026);
        }

        // 5. Operator Acknowledge -> Status = Acknowledged (không silence Alertmanager); webhook firing tiếp KHÔNG ghi đè Status
        var ackResp = await opClient.PostAsync($"/api/alerts/events/{eventId}/acknowledge", null);
        Assert.Equal(HttpStatusCode.OK, ackResp.StatusCode);
        Assert.Equal("Acknowledged", (await ackResp.Content.ReadFromJsonAsync<AlertEventDto>())!.Status);
        Assert.Equal("Acknowledged", hubRecorder.Messages[1].EventType);

        var countBeforeDuplicate = hubRecorder.Messages.Count;
        await PostWebhookAsync(rawClient, WebhookSecret, new
        {
            status = "firing",
            alerts = new[] { BuildAlertPayload("firing", "HighCpuUsage", "win-01", "cpu_percent", "Warning", "85", "95.0", "CPU 95.0%") }
        });
        Assert.Equal(countBeforeDuplicate, hubRecorder.Messages.Count); // Giữ im lặng Desktop với event đã Acknowledged

        // 6. Mixed batch: resolved cho win-01 (từ Acknowledged -> Resolved!), firing cho lnx-01, và bỏ qua host không tồn tại
        var mixedResp = await PostWebhookAsync(rawClient, WebhookSecret, new
        {
            status = "firing",
            alerts = new[]
            {
                BuildAlertPayload("resolved", "HighCpuUsage", "win-01", "cpu_percent", "Warning", "85", "40.0", "CPU 40.0%"),
                BuildAlertPayload("firing", "AgentOffline", "lnx-01", "agent_offline", "Critical", "30", "32.0", "Offline 32s"),
                BuildAlertPayload("firing", "HighCpuUsage", "ghost-99", "cpu_percent", "Warning", "85", "99.0", "Unknown agent")
            }
        });
        Assert.Equal(HttpStatusCode.OK, mixedResp.StatusCode);

        // 7. Resolved gửi lặp/đến muộn sau khi win-01 đã Resolved -> bỏ qua, không ghi đè hoặc phát SignalR trùng
        var countAfterMixed = hubRecorder.Messages.Count;
        var lateResolved = await PostWebhookAsync(rawClient, WebhookSecret, new
        {
            status = "resolved",
            alerts = new[] { BuildAlertPayload("resolved", "HighCpuUsage", "win-01", "cpu_percent", "Warning", "85", "40.0", "Late resolved") }
        });
        Assert.Equal(HttpStatusCode.OK, lateResolved.StatusCode);
        Assert.Equal(countAfterMixed, hubRecorder.Messages.Count);

        await using var verifyDb = sqlite.Factory.CreateDbContext();
        var winEv = await verifyDb.AlertEvents.SingleAsync(x => x.AgentId == "win-01");
        Assert.Equal("Resolved", winEv.Status);
        Assert.NotNull(winEv.ResolvedAtUtc);
        var lnxEv = await verifyDb.AlertEvents.SingleAsync(x => x.AgentId == "lnx-01");
        Assert.Equal("Firing", lnxEv.Status);
        Assert.False(await verifyDb.AlertEvents.AnyAsync(x => x.AgentId == "ghost-99"));
        Assert.Equal("Resolved", hubRecorder.Messages[^2].EventType);
        Assert.Equal("Fired", hubRecorder.Messages[^1].EventType);

        // 8. Race đồng thời Acknowledge vs Resolved cho lnx-01: không bao giờ ghi đè Resolved thành Acknowledged
        var ackTask = opClient.PostAsync($"/api/alerts/events/{lnxEv.Id}/acknowledge", null);
        var resTask = PostWebhookAsync(rawClient, WebhookSecret, new
        {
            status = "resolved",
            alerts = new[] { BuildAlertPayload("resolved", "AgentOffline", "lnx-01", "agent_offline", "Critical", "30", "0", "Online") }
        });
        await Task.WhenAll(ackTask, resTask);

        Assert.Equal(HttpStatusCode.OK, (await resTask).StatusCode);
        Assert.True((await ackTask).StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict);
        await using var raceDb = sqlite.Factory.CreateDbContext();
        var lnxAfterRace = await raceDb.AlertEvents.SingleAsync(x => x.AgentId == "lnx-01");
        Assert.Equal("Resolved", lnxAfterRace.Status);
        Assert.NotNull(lnxAfterRace.ResolvedAtUtc);
    }

    [Fact]
    public async Task AlertEventsAndRulesApiEnforcesRbacAndHandlesUnavailableDependencies()
    {
        await using var sqlite = await TestInfrastructure.CreateSqliteDatabaseAsync();
        await TestInfrastructure.SeedAgentAsync(sqlite.Factory, "win-01", "WIN-01");
        var eventId = Guid.NewGuid();
        await using (var db = sqlite.Factory.CreateDbContext())
        {
            db.AlertEvents.Add(new AlertEventEntity
            {
                Id = eventId, AgentId = "win-01", MetricType = "cpu_percent", MetricValue = 90,
                ThresholdValue = 85, Status = "Resolved", Severity = "Warning", Summary = "Resolved CPU",
                FiredAtUtc = DateTime.UtcNow.AddMinutes(-5), ResolvedAtUtc = DateTime.UtcNow
            });
            db.AlertEvents.Add(new AlertEventEntity
            {
                Id = Guid.NewGuid(), AgentId = "win-01", MetricType = "ssh_bruteforce", MetricValue = 6,
                ThresholdValue = 5, Status = "Firing", Severity = "Critical", Summary = "SSH brute-force from 203.0.113.10",
                FiredAtUtc = DateTime.UtcNow.AddMinutes(-1)
            });
            await db.SaveChangesAsync();
        }

        const string promJson = """
        {
          "status": "success",
          "data": {
            "groups": [{
              "name": "netops-alerts",
              "rules": [{
                "name": "HighCpuUsage",
                "query": "system_cpu_utilization_percent > 85",
                "duration": 30,
                "labels": { "metric_type": "cpu_percent", "severity": "Warning" },
                "state": "inactive",
                "type": "alerting"
              }]
            }]
          }
        }
        """;

        using var server = new NetOpsApiTestServer(sqlite.Factory, configureExtraServices: services =>
        {
            services.AddSingleton<IHttpClientFactory>(new FakePrometheusHttpClientFactory(promJson));
        });

        using var anon = server.CreateClient();
        using var viewer = server.CreateAuthenticatedClient("v-1", "viewer", "NetOpsViewer");
        using var op = server.CreateAuthenticatedClient("op-1", "operator1", "NetOpsOperator");

        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/alerts/events")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"/api/alerts/events/{eventId}/acknowledge", null)).StatusCode);

        var rules = await viewer.GetFromJsonAsync<List<AlertRuleInfoDto>>("/api/alerts/rules");
        var cpuRule = Assert.Single(rules!);
        Assert.Equal("HighCpuUsage", cpuRule.Name);
        Assert.Equal(30, cpuRule.DurationSeconds);

        var events = await viewer.GetFromJsonAsync<PagedResultDto<AlertEventDto>>("/api/alerts/events?status=Resolved");
        Assert.Equal(1, events!.TotalCount);

        var sshEvents = await viewer.GetFromJsonAsync<PagedResultDto<AlertEventDto>>("/api/alerts/events?metricType=ssh_bruteforce");
        Assert.Equal(1, sshEvents!.TotalCount);
        var sshAlert = Assert.Single(sshEvents.Items);
        Assert.Equal("ssh_bruteforce", sshAlert.MetricType);
        Assert.Equal("SshBruteForce", sshAlert.RuleName);

        // Acknowledge trên event đã Resolved -> 409 Conflict
        Assert.Equal(HttpStatusCode.Conflict, (await op.PostAsync($"/api/alerts/events/{eventId}/acknowledge", null)).StatusCode);

        using var offlineServer = new NetOpsApiTestServer(dbFactory: null);
        using var offlineViewer = offlineServer.CreateAuthenticatedClient("v-1", "viewer", "NetOpsViewer");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await offlineViewer.GetAsync("/api/alerts/events")).StatusCode);
    }

    private static object BuildAlertPayload(
        string status, string alertName, string hostId, string metricType, string severity,
        string threshold, string value, string summary) => new
    {
        status,
        labels = new Dictionary<string, string>
        {
            ["alertname"] = alertName,
            ["host_id"] = hostId,
            ["metric_type"] = metricType,
            ["severity"] = severity,
            ["threshold"] = threshold
        },
        annotations = new Dictionary<string, string>
        {
            ["summary"] = summary,
            ["value"] = value
        },
        startsAt = "2026-12-10T00:00:00Z",
        endsAt = status == "resolved" ? "2026-12-10T00:02:00Z" : "0001-01-01T00:00:00Z"
    };

    private static Task<HttpResponseMessage> PostWebhookAsync(HttpClient client, string secret, object payload)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/alerts/webhook");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
        req.Content = JsonContent.Create(payload);
        return client.SendAsync(req);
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
                Assert.Equal(AlertEndpoints.DesktopAlertGroup, groupName);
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

    private sealed class FakePrometheusHttpClientFactory(string json) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(new StaticHandler(json)) { BaseAddress = new Uri("http://prometheus.test:9090") };

        private sealed class StaticHandler(string body) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}

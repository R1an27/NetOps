using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using NetOps.Server.Data;
using NetOps.Server.Data.Entities;
using NetOps.Server.Services;
using NetOps.Shared;
using Xunit;

namespace NetOps.Server.Tests;

public class NetOpsDatabaseTests
{
    [Fact]
    public async Task AllSevenCoreTablesPersistAndLinkCorrectly()
    {
        await using var sqlite = await TestInfrastructure.CreateSqliteDatabaseAsync();
        var now = new DateTime(2026, 11, 28, 1, 0, 0, DateTimeKind.Utc);

        var ruleId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var proposalId = Guid.NewGuid();

        await using (var db = sqlite.Factory.CreateDbContext())
        {
            db.Agents.Add(new AgentEntity
            {
                AgentId = "srv-linux-01",
                Hostname = "ubuntu-lab-01",
                IpAddress = "10.0.0.15",
                OsDescription = "Ubuntu 24.04.1 LTS",
                OsPlatform = "Linux",
                CpuCores = 4,
                TotalMemoryBytes = 8L * 1024 * 1024 * 1024,
                IsMonitoringOnly = false,
                FirstSeenUtc = now,
                LastSeenUtc = now,
                UpdatedAtUtc = now
            });

            db.AlertRules.Add(new AlertRuleEntity
            {
                Id = ruleId,
                Name = "Disk Free < 15%",
                AgentId = "srv-linux-01",
                MetricType = "disk_free_percent",
                Operator = "LessThan",
                ThresholdValue = 15,
                ForDurationSeconds = 60,
                Severity = "Critical",
                CreatedBy = "admin1",
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });

            db.AlertEvents.Add(new AlertEventEntity
            {
                Id = eventId,
                RuleId = ruleId,
                AgentId = "srv-linux-01",
                MetricType = "disk_free_percent",
                MetricValue = 9.5,
                ThresholdValue = 15,
                Status = "Firing",
                Severity = "Critical",
                Summary = "Disk free dropped to 9.5%",
                FiredAtUtc = now
            });

            db.DiskCleanupProposals.Add(new DiskCleanupProposalEntity
            {
                Id = proposalId,
                AgentId = "srv-linux-01",
                AlertEventId = eventId,
                Status = "PendingApproval",
                DiskFreeBytesBefore = 2_000_000_000,
                EstimatedReclaimBytes = 512_000_000,
                DryRunTargetsJson = """[{"path":"/var/log","reclaimBytes":512000000}]""",
                ProposedRunAtUtc = now.AddHours(1),
                CreatedAtUtc = now
            });

            db.CommandExecutions.Add(new CommandExecutionEntity
            {
                CommandId = "cmd-001",
                AgentId = "srv-linux-01",
                ExecutionChannel = "Agent",
                CommandText = "df -h",
                NormalizedCommand = "df -h",
                OsPlatform = "Linux",
                RequestedByUserId = "u-admin",
                RequestedByUsername = "admin1",
                Status = "Completed",
                ExitCode = 0,
                TimeoutSeconds = 60,
                OutputText = "/dev/sda1 40G 36G 4G 90% /",
                ErrorOutputText = string.Empty,
                OutputBytes = 28,
                IsOutputTruncated = false,
                CleanupProposalId = proposalId,
                CreatedAtUtc = now,
                StartedAtUtc = now,
                CompletedAtUtc = now.AddSeconds(1)
            });

            db.AuditLogs.Add(new AuditLogEntity
            {
                OccurredAtUtc = now,
                ActorUserId = "u-admin",
                ActorUsername = "admin1",
                ActorRole = "NetOpsAdmin",
                Action = "CleanupProposed",
                TargetType = "DiskCleanupProposal",
                TargetId = proposalId.ToString(),
                CorrelationId = "cmd-001",
                Outcome = "Succeeded",
                DetailsJson = """{"estimatedMb":488}"""
            });

            db.AgentLogEntries.Add(new AgentLogEntryEntity
            {
                AgentId = "srv-linux-01",
                Source = "/var/log/auth.log",
                Level = "Error",
                Message = "Failed password for invalid user admin from 203.0.113.55 port 52411 ssh2",
                SourceIp = "203.0.113.55",
                IsSshAuthFailure = true,
                OccurredAtUtc = now,
                IngestedAtUtc = now
            });

            await db.SaveChangesAsync();
        }

        await using var verifyDb = sqlite.Factory.CreateDbContext();
        var cmd = await verifyDb.CommandExecutions.Include(x => x.CleanupProposal).SingleAsync(x => x.CommandId == "cmd-001");
        Assert.Equal("srv-linux-01", cmd.AgentId);
        Assert.Equal(proposalId, cmd.CleanupProposal!.Id);
        Assert.Equal(eventId, cmd.CleanupProposal.AlertEventId);
        Assert.Equal(1, await verifyDb.AlertRules.CountAsync());
        Assert.Equal(1, await verifyDb.AuditLogs.CountAsync());
        var sshLog = await verifyDb.AgentLogEntries.SingleAsync();
        Assert.True(sshLog.IsSshAuthFailure);
        Assert.Equal("203.0.113.55", sshLog.SourceIp);
    }

    [Fact]
    public async Task AgentRegistryStoreUpsertsAndSeedsNewConnectionManager()
    {
        await using var sqlite = await TestInfrastructure.CreateSqliteDatabaseAsync();
        var store = new PostgresAgentRegistryStore(sqlite.Factory);

        var firstSeen = new DateTime(2026, 11, 28, 1, 0, 0, DateTimeKind.Utc);
        var initial = new RegisterAgentRequest
        {
            AgentId = "win-lab-01",
            Hostname = "LAB-PC-01",
            IpAddress = "192.168.10.20",
            OsDescription = "Microsoft Windows 11 Pro",
            CpuCores = 4,
            TotalMemoryBytes = 16L * 1024 * 1024 * 1024
        };
        await store.UpsertAsync(initial, firstSeen);

        await using (var db = sqlite.Factory.CreateDbContext())
        {
            var row = await db.Agents.SingleAsync(x => x.AgentId == "win-lab-01");
            row.IsMonitoringOnly = true;
            await db.SaveChangesAsync();
        }

        var secondSeen = firstSeen.AddMinutes(15);
        await store.UpsertAsync(new RegisterAgentRequest
        {
            AgentId = "win-lab-01",
            Hostname = "LAB-PC-01",
            IpAddress = "192.168.10.99",
            OsDescription = "Ubuntu 24.04 LTS",
            CpuCores = 8,
            TotalMemoryBytes = 32L * 1024 * 1024 * 1024
        }, secondSeen);

        await using (var db = sqlite.Factory.CreateDbContext())
        {
            var saved = await db.Agents.SingleAsync(x => x.AgentId == "win-lab-01");
            Assert.Equal(firstSeen, saved.FirstSeenUtc);
            Assert.Equal(secondSeen, saved.LastSeenUtc);
            Assert.True(saved.IsMonitoringOnly);
            Assert.Equal("Linux", saved.OsPlatform);
            Assert.Equal("192.168.10.99", saved.IpAddress);
            Assert.Equal(8, saved.CpuCores);
        }

        var restartedManager = new AgentConnectionManager(NullLogger<AgentConnectionManager>.Instance);
        var seeded = restartedManager.SeedKnownAgents(await store.GetAllKnownAgentsAsync());

        Assert.Equal(1, seeded);
        var agents = restartedManager.GetAgents();
        var summary = Assert.Single(agents);
        Assert.Equal("win-lab-01", summary.AgentId);
        Assert.Equal("192.168.10.99", summary.IpAddress);
        Assert.False(summary.IsOnline);
    }

    [Fact]
    public async Task AgentHubRegisterPersistsValidAgentAndRejectsSpoofedId()
    {
        await using var sqlite = await TestInfrastructure.CreateSqliteDatabaseAsync();
        using var baseServer = new AgentTestServer();
        using var factory = baseServer.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IAgentRegistryStore>();
                services.AddSingleton<IAgentRegistryStore>(new PostgresAgentRegistryStore(sqlite.Factory));
            });
        });

        const string agentId = "agent-db-test";
        await using var connection = new HubConnectionBuilder()
            .WithUrl("https://localhost/hubs/agents", options =>
            {
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.AccessTokenProvider = () => Task.FromResult<string?>(baseServer.IssueToken(agentId, true));
            }).Build();
        await connection.StartAsync();

        await Assert.ThrowsAsync<HubException>(() => connection.InvokeAsync<RegisterAgentResponse>("Register", new RegisterAgentRequest
        {
            AgentId = "agent-spoofed",
            Hostname = "spoof",
            OsDescription = "Linux",
            IpAddress = "10.0.0.2",
            CpuCores = 2,
            TotalMemoryBytes = 1024
        }));

        var store = factory.Services.GetRequiredService<IAgentRegistryStore>();
        Assert.Empty(await store.GetAllKnownAgentsAsync());

        var reply = await connection.InvokeAsync<RegisterAgentResponse>("Register", new RegisterAgentRequest
        {
            AgentId = agentId,
            Hostname = "db-host",
            OsDescription = "Ubuntu 24.04",
            IpAddress = "10.0.0.10",
            CpuCores = 2,
            TotalMemoryBytes = 2048
        });

        Assert.True(reply.Success);
        var persisted = Assert.Single(await store.GetAllKnownAgentsAsync());
        Assert.Equal(agentId, persisted.AgentId);
        Assert.Equal("db-host", persisted.Hostname);
    }

    [Fact]
    public async Task PostgreSqlMigrationsAndPersistenceWorkEndToEnd()
    {
        var pgConn = Environment.GetEnvironmentVariable("NETOPS_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(pgConn))
            return;

        var options = new DbContextOptionsBuilder<NetOpsDbContext>()
            .UseNpgsql(pgConn, n =>
            {
                n.MigrationsAssembly(typeof(NetOpsDbContext).Assembly.FullName);
                n.EnableRetryOnFailure(maxRetryCount: 5, maxRetryDelay: TimeSpan.FromSeconds(5), errorCodesToAdd: null);
            })
            .Options;

        var pgFactory = new TestDbContextFactory(options);
        var agentId = $"pg-it-{Guid.NewGuid():N}";
        var now = DateTime.UtcNow;
        var ruleId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var proposalId = Guid.NewGuid();
        var cmdId = $"cmd-{Guid.NewGuid():N}";

        await using (var db = new NetOpsDbContext(options))
        {
            await db.Database.MigrateAsync();
        }

        using var pgNotifier = new AlertNotificationService(
            new NullHubContext(),
            Microsoft.Extensions.Options.Options.Create(new AlertingOptions()),
            NullLogger<AlertNotificationService>.Instance);
        var monitor = new AlertMonitorService(
            new AgentConnectionManager(NullLogger<AgentConnectionManager>.Instance),
            pgNotifier,
            Microsoft.Extensions.Options.Options.Create(new AlertingOptions { SeedDefaultRules = true }),
            NullLogger<AlertMonitorService>.Instance,
            pgFactory);
        await monitor.EnsureDefaultRulesAsync();

        await using (var db = new NetOpsDbContext(options))
        {
            var tableNames = await db.Database
                .SqlQueryRaw<string>(
                    "SELECT table_name AS \"Value\" FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE'")
                .ToListAsync();

            foreach (var expected in new[]
            {
                "agents",
                "command_executions",
                "alert_rules",
                "alert_events",
                "disk_cleanup_proposals",
                "audit_logs",
                "agent_log_entries",
                "__EFMigrationsHistory"
            })
            {
                Assert.Contains(expected, tableNames);
            }

            db.Agents.Add(new AgentEntity
            {
                AgentId = agentId,
                Hostname = "pg-test-host",
                IpAddress = "10.1.0.5",
                OsDescription = "Ubuntu 24.04",
                OsPlatform = "Linux",
                CpuCores = 4,
                TotalMemoryBytes = 4096,
                FirstSeenUtc = now,
                LastSeenUtc = now,
                UpdatedAtUtc = now
            });
            db.AlertRules.Add(new AlertRuleEntity
            {
                Id = ruleId,
                Name = "PG Disk Rule",
                AgentId = agentId,
                MetricType = "disk_free_percent",
                ThresholdValue = 10,
                CreatedBy = "pg-tester",
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });
            db.AlertEvents.Add(new AlertEventEntity
            {
                Id = eventId,
                RuleId = ruleId,
                AgentId = agentId,
                MetricType = "disk_free_percent",
                MetricValue = 5,
                ThresholdValue = 10,
                Summary = "Disk below 10%",
                FiredAtUtc = now
            });
            db.DiskCleanupProposals.Add(new DiskCleanupProposalEntity
            {
                Id = proposalId,
                AgentId = agentId,
                AlertEventId = eventId,
                DiskFreeBytesBefore = 1024,
                EstimatedReclaimBytes = 512,
                DryRunTargetsJson = """[{"path":"/tmp","bytes":512}]""",
                ProposedRunAtUtc = now.AddMinutes(30),
                CreatedAtUtc = now
            });
            db.CommandExecutions.Add(new CommandExecutionEntity
            {
                CommandId = cmdId,
                AgentId = agentId,
                CommandText = "hostname",
                NormalizedCommand = "hostname",
                OsPlatform = "Linux",
                RequestedByUserId = "u1",
                RequestedByUsername = "tester",
                Status = "Completed",
                ExitCode = 0,
                OutputText = "pg-test-host",
                OutputBytes = 12,
                CleanupProposalId = proposalId,
                CreatedAtUtc = now
            });
            db.AuditLogs.Add(new AuditLogEntity
            {
                OccurredAtUtc = now,
                ActorUserId = "u1",
                ActorUsername = "tester",
                ActorRole = "NetOpsAdmin",
                Action = "PgIntegrationTest",
                TargetType = "Agent",
                TargetId = agentId,
                CorrelationId = cmdId,
                DetailsJson = """{"source":"integration"}"""
            });
            db.AgentLogEntries.Add(new AgentLogEntryEntity
            {
                AgentId = agentId,
                Source = "/var/log/auth.log",
                Level = "Error",
                Message = "Invalid user root from 198.51.100.12",
                SourceIp = "198.51.100.12",
                IsSshAuthFailure = true,
                OccurredAtUtc = now,
                IngestedAtUtc = now
            });

            await db.SaveChangesAsync();
        }

        await using var readDb = new NetOpsDbContext(options);
        Assert.True(await readDb.AlertRules.AnyAsync(x => x.MetricType == "agent_offline" && x.ForDurationSeconds == 0));

        var loadedCmd = await readDb.CommandExecutions.Include(x => x.CleanupProposal).SingleAsync(x => x.CommandId == cmdId);
        Assert.Equal(proposalId, loadedCmd.CleanupProposal!.Id);
        Assert.Contains("/tmp", loadedCmd.CleanupProposal.DryRunTargetsJson);

        // Kiểm thử nghiệp vụ CK04 & CK06 trực tiếp trên PostgreSQL 16 (ExecuteUpdateAsync, transaction + retry strategy, UTF-8 128KB, HTTP API).
        var cmdSvc = new CommandHistoryService(pgFactory);
        var opUser = TestInfrastructure.CreatePrincipal("u1", "pg-operator", "NetOpsOperator");
        var pgCmdId = $"pg-ck04-{Guid.NewGuid():N}";
        await cmdSvc.RecordSubmittedAsync(pgCmdId, agentId, "pg-conn", "df -h", 60, opUser, "NetOpsOperator", null, null);
        await cmdSvc.MarkDispatchedAsync(pgCmdId);
        cmdSvc.AppendOutputChunk(pgCmdId, agentId, string.Concat(Enumerable.Repeat("Tiếng Việt ", 15000)), false);
        await cmdSvc.CompleteFromAgentAsync(new CommandOutput { AgentId = agentId, CommandId = pgCmdId, OutputLine = "done", IsCompleted = true, ExitCode = 0 });

        var loadedPgCmd = await readDb.CommandExecutions.SingleAsync(x => x.CommandId == pgCmdId);
        Assert.Equal("Completed", loadedPgCmd.Status);
        Assert.True(loadedPgCmd.IsOutputTruncated);
        Assert.InRange(loadedPgCmd.OutputBytes, 1, CommandHistoryService.MaxOutputBytes);

        using var apiServer = new NetOpsApiTestServer(pgFactory);
        using var opClient = apiServer.CreateAuthenticatedClient("u1", "pg-operator", "NetOpsOperator");
        using var adminClient = apiServer.CreateAuthenticatedClient("pg-admin", "pg-admin", "NetOpsAdmin");

        var pgTop = await opClient.GetFromJsonAsync<List<TopCommandDto>>("/api/commands/top?os=Linux");
        Assert.Contains(pgTop!, t => t.NormalizedCommand == "df -h");

        var pgAuto = await opClient.GetFromJsonAsync<List<CommandSuggestionDto>>("/api/commands/autocomplete?os=Linux&q=df");
        Assert.Contains(pgAuto!, s => s.NormalizedCommand == "df -h");

        var createRuleResp = await adminClient.PostAsJsonAsync("/api/alerts/rules", new UpsertAlertRuleRequest
        {
            Name = "PG Zero Duration Offline", AgentId = agentId, MetricType = "agent_offline",
            Operator = "GreaterThan", ThresholdValue = 30, ForDurationSeconds = 0, Severity = "Critical",
            NotifyDesktop = true, NotifyExternal = false, IsEnabled = false
        });
        Assert.Equal(HttpStatusCode.Created, createRuleResp.StatusCode);
        var createdRule = await createRuleResp.Content.ReadFromJsonAsync<AlertRuleDto>();
        Assert.Equal(0, createdRule!.ForDurationSeconds);
        Assert.False(createdRule.IsEnabled);

        var ackResp = await adminClient.PostAsync($"/api/alerts/events/{eventId}/acknowledge", null);
        Assert.Equal(HttpStatusCode.OK, ackResp.StatusCode);
        var acked = await ackResp.Content.ReadFromJsonAsync<AlertEventDto>();
        Assert.Equal("Acknowledged", acked!.Status);
    }

    private sealed class NullHubContext : IHubContext<NetOps.Server.Hubs.NetOpsHub>
    {
        public IHubClients Clients => new NullClients();
        public IGroupManager Groups => throw new NotImplementedException();
        private sealed class NullClients : IHubClients, IClientProxy
        {
            public IClientProxy All => this;
            public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => this;
            public IClientProxy Client(string connectionId) => this;
            public IClientProxy Clients(IReadOnlyList<string> connectionIds) => this;
            public IClientProxy Group(string groupName) => this;
            public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => this;
            public IClientProxy Groups(IReadOnlyList<string> groupNames) => this;
            public IClientProxy User(string userId) => this;
            public IClientProxy Users(IReadOnlyList<string> userIds) => this;
            public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default) => Task.CompletedTask;
        }
    }
}

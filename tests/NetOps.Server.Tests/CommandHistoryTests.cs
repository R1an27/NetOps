using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using NetOps.Server.Data.Entities;
using NetOps.Server.Services;
using NetOps.Shared;
using Xunit;

namespace NetOps.Server.Tests;

public class CommandHistoryTests
{
    [Fact]
    public void NormalizeCommandAndTruncateUtf8PreserveQuotesAndMultiByteBoundaries()
    {
        Assert.Equal("Get-Process | Select-Object -First 5",
            CommandHistoryService.NormalizeCommand("  Get-Process  \r\n\t |  Select-Object   -First  5  "));
        Assert.Equal("echo \"hello world\" 'a b'",
            CommandHistoryService.NormalizeCommand("  echo   \"hello world\"  'a b'  "));

        var repeated = string.Concat(Enumerable.Repeat("Lỗi kết nối 🚀 — UTF8 kiểm tra. ", 3000));
        var truncated = CommandHistoryService.TruncateUtf8(
            repeated,
            CommandHistoryService.MaxOutputBytes,
            out var byteCount,
            out var wasTruncated);

        Assert.True(wasTruncated);
        Assert.InRange(byteCount, 1, CommandHistoryService.MaxOutputBytes);
        Assert.Equal(byteCount, Encoding.UTF8.GetByteCount(truncated));
        Assert.Equal(truncated, Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(truncated)));
    }

    [Fact]
    public async Task BufferedOutputInCommandRouteAvoidsPerChunkDbWritesAndPersistsStatusesAndAudit()
    {
        await using var sqlite = await TestInfrastructure.CreateSqliteDatabaseAsync();
        await TestInfrastructure.SeedAgentAsync(sqlite.Factory, "win-01", "WIN-01", "Microsoft Windows 11 Pro");

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new CommandHistoryService(cache, sqlite.Factory);
        var user = TestInfrastructure.CreatePrincipal("op-1", "operator1", "NetOpsOperator");
        var agent = TestInfrastructure.CreateAgentInfo("win-01", "Microsoft Windows 11 Pro");

        static CommandRoute RegisterRoute(MemoryCache c, string cmdId, string agentId = "win-01")
        {
            var r = new CommandRoute("desktop-1", agentId, "op-1");
            c.Set(CommandHistoryService.CacheKey(cmdId), r, TimeSpan.FromMinutes(2));
            return r;
        }

        var routeOk = RegisterRoute(cache, "cmd-ok");
        await service.RecordSubmittedAsync("cmd-ok", "win-01", "  hostname  ", 60, user, "NetOpsOperator", null, agent);
        await service.MarkDispatchedAsync("cmd-ok");

        routeOk.AppendOutput("LINE-1", isError: false);
        routeOk.AppendOutput("WARN-1", isError: true);

        await using (var dbBeforeComplete = sqlite.Factory.CreateDbContext())
        {
            var running = await dbBeforeComplete.CommandExecutions.SingleAsync(x => x.CommandId == "cmd-ok");
            Assert.Equal("Running", running.Status);
            Assert.Equal("  hostname  ", running.CommandText);
            Assert.Equal("hostname", running.NormalizedCommand);
            Assert.Equal(string.Empty, running.OutputText);
            Assert.Equal(0, running.OutputBytes);
            var audit = await dbBeforeComplete.AuditLogs.SingleAsync(x => x.CorrelationId == "cmd-ok");
            Assert.Equal("CommandSubmitted", audit.Action);
            Assert.Equal("NetOpsOperator", audit.ActorRole);
            using var doc = JsonDocument.Parse(audit.DetailsJson);
            Assert.Equal("hostname", doc.RootElement.GetProperty("normalizedCommand").GetString());
        }

        await service.FinishCommandAsync("cmd-ok", "win-01", status: null, 0, "[EXIT CODE: 0] - Hoàn thành", isError: false, route: routeOk);

        await using (var dbAfter = sqlite.Factory.CreateDbContext())
        {
            var completed = await dbAfter.CommandExecutions.SingleAsync(x => x.CommandId == "cmd-ok");
            Assert.Equal("Completed", completed.Status);
            Assert.Equal(0, completed.ExitCode);
            Assert.Contains("LINE-1", completed.OutputText);
            Assert.Contains("WARN-1", completed.ErrorOutputText);
            Assert.False(completed.IsOutputTruncated);
            Assert.NotNull(completed.CompletedAtUtc);
            Assert.Null(cache.Get<CommandRoute>(CommandHistoryService.CacheKey("cmd-ok")));
        }

        var routeBig = RegisterRoute(cache, "cmd-big");
        await service.RecordSubmittedAsync("cmd-big", "win-01", "cat big.log", 60, user, "NetOpsOperator", null, agent);
        var hugeChunk = new string('A', 70 * 1024);
        routeBig.AppendOutput(hugeChunk, isError: false);
        routeBig.AppendOutput(hugeChunk, isError: false);
        await service.FinishCommandAsync("cmd-big", "win-01", status: null, 1, "[EXIT CODE: 1] - Lỗi", isError: true, route: routeBig);

        RegisterRoute(cache, "cmd-timeout");
        await service.RecordSubmittedAsync("cmd-timeout", "win-01", "ping -t 1.1.1.1", 5, user, "NetOpsOperator", null, agent);
        await service.FinishCommandAsync("cmd-timeout", "win-01", status: null, -1, "[EXIT CODE: -1] - Timeout/Hủy lệnh", isError: true);

        var routeCancel = RegisterRoute(cache, "cmd-cancel");
        await service.RecordSubmittedAsync("cmd-cancel", "win-01", "Start-Sleep 60", 60, user, "NetOpsOperator", null, agent);
        routeCancel.MarkStopRequested();
        await service.FinishCommandAsync("cmd-cancel", "win-01", status: null, -2, "[EXIT CODE: -2] - Đã dừng khẩn cấp", isError: true, route: routeCancel);

        await using var verifyDb = sqlite.Factory.CreateDbContext();
        var big = await verifyDb.CommandExecutions.SingleAsync(x => x.CommandId == "cmd-big");
        Assert.Equal("Failed", big.Status);
        Assert.True(big.IsOutputTruncated);
        Assert.InRange(big.OutputBytes, 1, CommandHistoryService.MaxOutputBytes);
        Assert.Equal("TimedOut", (await verifyDb.CommandExecutions.SingleAsync(x => x.CommandId == "cmd-timeout")).Status);
        Assert.Equal("Cancelled", (await verifyDb.CommandExecutions.SingleAsync(x => x.CommandId == "cmd-cancel")).Status);
    }

    [Fact]
    public async Task OfflineFastReconnectAndStartupRecoveryHandleDanglingCommandsSafely()
    {
        await using var sqlite = await TestInfrastructure.CreateSqliteDatabaseAsync();
        await TestInfrastructure.SeedAgentAsync(sqlite.Factory, "lnx-01", "LNX-01", "Ubuntu 24.04 LTS");

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new CommandHistoryService(cache, sqlite.Factory);
        var user = TestInfrastructure.CreatePrincipal("op-1", "operator1", "NetOpsOperator");
        var agent = TestInfrastructure.CreateAgentInfo("lnx-01", "Ubuntu 24.04 LTS");

        await service.RecordSubmittedAsync("cmd-offline", "lnx-01", "uname -a", 60, user, "NetOpsOperator", null, agent);
        await service.FinishCommandAsync("cmd-offline", "lnx-01", "AgentOffline", -1, "[ERROR] Agent lnx-01 đang offline.", isError: true);

        var oldConn = new AgentConnection { AgentId = "lnx-01", ConnectionId = "conn-old", Info = agent };
        var oldRoute = new CommandRoute("desktop-1", "lnx-01", "op-1");
        cache.Set(CommandHistoryService.CacheKey("cmd-old-conn"), oldRoute, TimeSpan.FromMinutes(2));
        oldConn.ActiveCommandIds["cmd-old-conn"] = 0;

        await service.RecordSubmittedAsync("cmd-old-conn", "lnx-01", "tail -f /var/log/syslog", 60, user, "NetOpsOperator", null, agent);
        await service.MarkDispatchedAsync("cmd-old-conn");
        oldRoute.AppendOutput("partial line before drop", isError: false);

        var newConn = new AgentConnection { AgentId = "lnx-01", ConnectionId = "conn-new", Info = agent };
        newConn.ActiveCommandIds["cmd-new-conn"] = 0;
        await service.RecordSubmittedAsync("cmd-new-conn", "lnx-01", "df -h", 60, user, "NetOpsOperator", null, agent);

        // Kiểm chứng TTL hết hạn tự động flush output trong RAM sang TimedOut (không cần đọc cache mới kích hoạt).
        var ttlRoute = service.RegisterRoute("cmd-ttl", oldConn, "desktop-1", "op-1", TimeSpan.FromMilliseconds(80));
        await service.RecordSubmittedAsync("cmd-ttl", "lnx-01", "sleep 999", 1, user, "NetOpsOperator", null, agent);
        ttlRoute.AppendOutput("buffered before ttl", isError: false);
        for (var i = 0; i < 40; i++)
        {
            await Task.Delay(50);
            await using var pollDb = sqlite.Factory.CreateDbContext();
            if (await pollDb.CommandExecutions.AnyAsync(x => x.CommandId == "cmd-ttl" && x.Status == "TimedOut"))
                break;
        }

        await service.MarkConnectionDisconnectedAsync(oldConn);

        var restartedService = new CommandHistoryService(cache, sqlite.Factory);
        var recovered = await restartedService.RecoverInterruptedOnStartupAsync();
        Assert.Equal(1, recovered);

        await using var db = sqlite.Factory.CreateDbContext();
        var offline = await db.CommandExecutions.SingleAsync(x => x.CommandId == "cmd-offline");
        Assert.Equal("AgentOffline", offline.Status);
        Assert.Equal(-1, offline.ExitCode);

        var oldConnRow = await db.CommandExecutions.SingleAsync(x => x.CommandId == "cmd-old-conn");
        Assert.Equal("AgentOffline", oldConnRow.Status);
        Assert.Contains("partial line before drop", oldConnRow.OutputText);

        var ttlRow = await db.CommandExecutions.SingleAsync(x => x.CommandId == "cmd-ttl");
        Assert.Equal("TimedOut", ttlRow.Status);
        Assert.Contains("buffered before ttl", ttlRow.OutputText);
        Assert.DoesNotContain("cmd-ttl", oldConn.ActiveCommandIds.Keys);
        Assert.False(service.TryGetRoute("cmd-ttl", out _));

        var interrupted = await db.CommandExecutions.SingleAsync(x => x.CommandId == "cmd-new-conn");
        Assert.Equal("Interrupted", interrupted.Status);
        Assert.NotNull(interrupted.CompletedAtUtc);
    }

    [Fact]
    public async Task SpoofedAgentCannotOverwriteOtherAgentsCommandEvenWithoutCacheRoute()
    {
        await using var sqlite = await TestInfrastructure.CreateSqliteDatabaseAsync();
        await TestInfrastructure.SeedAgentAsync(sqlite.Factory, "win-01", "WIN-01", "Microsoft Windows 11 Pro");

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new CommandHistoryService(cache, sqlite.Factory);
        var user = TestInfrastructure.CreatePrincipal("op-1", "operator1", "NetOpsOperator");
        var agent = TestInfrastructure.CreateAgentInfo("win-01", "Microsoft Windows 11 Pro");

        var route = new CommandRoute("desktop-1", "win-01", "op-1");
        cache.Set(CommandHistoryService.CacheKey("cmd-protected"), route, TimeSpan.FromMinutes(2));
        await service.RecordSubmittedAsync("cmd-protected", "win-01", "whoami", 60, user, "NetOpsOperator", null, agent);
        route.AppendOutput("legit-line", isError: false);

        // Cache có route: spoofed agent bị chặn
        await service.FinishCommandAsync("cmd-protected", "evil-agent", status: null, 1, "spoofed-final", isError: true);

        await using (var dbMid = sqlite.Factory.CreateDbContext())
        {
            var current = await dbMid.CommandExecutions.SingleAsync(x => x.CommandId == "cmd-protected");
            Assert.Equal("Queued", current.Status);
            Assert.Null(current.CompletedAtUtc);
        }

        // Hoàn tất hợp lệ + thử ghi đè trùng lặp hoặc từ Agent khác: vẫn bị chặn bởi CompletedAtUtc
        await service.FinishCommandAsync("cmd-protected", "win-01", status: null, 0, "done", isError: false, route: route);
        await service.FinishCommandAsync("cmd-protected", "win-01", status: null, 9, "duplicate-complete", isError: true);
        await service.FinishCommandAsync("cmd-protected", "evil-agent", status: null, 9, "spoofed-after-evict", isError: true);

        await using var dbEnd = sqlite.Factory.CreateDbContext();
        var done = await dbEnd.CommandExecutions.SingleAsync(x => x.CommandId == "cmd-protected");
        Assert.Equal("Completed", done.Status);
        Assert.Equal(0, done.ExitCode);
        Assert.Contains("legit-line", done.OutputText);
        Assert.DoesNotContain("spoofed", done.OutputText);
        Assert.DoesNotContain("duplicate-complete", done.OutputText);
    }

    [Fact]
    public async Task CommandHistoryApiEnforcesRbacTopAutocompleteAnd503WithoutDb()
    {
        await using var sqlite = await TestInfrastructure.CreateSqliteDatabaseAsync();
        await SeedSampleHistoryAsync(sqlite.Factory);

        using var server = new NetOpsApiTestServer(sqlite.Factory);
        using var anonClient = server.CreateClient();
        using var viewerClient = server.CreateAuthenticatedClient("viewer-1", "viewer", "NetOpsViewer");
        using var op1Client = server.CreateAuthenticatedClient("op-1", "operator1", "NetOpsOperator");
        using var adminClient = server.CreateAuthenticatedClient("admin-1", "admin", "NetOpsAdmin");

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.GetAsync("/api/commands/history")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewerClient.GetAsync("/api/commands/history")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewerClient.GetAsync("/api/commands/top")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewerClient.GetAsync("/api/commands/autocomplete?q=get")).StatusCode);

        var op1History = await op1Client.GetFromJsonAsync<PagedResultDto<CommandExecutionDto>>(
            "/api/commands/history?requestedByUserId=op-2");
        Assert.NotNull(op1History);
        Assert.All(op1History!.Items, item =>
        {
            Assert.Equal("op-1", item.RequestedByUserId);
            Assert.Null(item.OutputText);
        });
        Assert.Equal(HttpStatusCode.Forbidden, (await op1Client.GetAsync("/api/commands/cmd-op2-win")).StatusCode);

        var op1Detail = await op1Client.GetFromJsonAsync<CommandExecutionDto>("/api/commands/cmd-op1-win-1");
        Assert.Equal("DESKTOP-01", op1Detail?.OutputText);

        var op1Auto = await op1Client.GetFromJsonAsync<List<TopCommandDto>>("/api/commands/autocomplete?os=Windows&q=who");
        Assert.Empty(op1Auto!);

        var adminHistory = await adminClient.GetFromJsonAsync<PagedResultDto<CommandExecutionDto>>("/api/commands/history");
        Assert.Equal(4, adminHistory?.TotalCount);

        var linuxTop = await adminClient.GetFromJsonAsync<List<TopCommandDto>>("/api/commands/top?os=Linux");
        var topLinux = Assert.Single(linuxTop!);
        Assert.Equal("df -h", topLinux.NormalizedCommand);

        var winSuggestions = await adminClient.GetFromJsonAsync<List<TopCommandDto>>(
            "/api/commands/autocomplete?os=Windows&q=get");
        Assert.Contains(winSuggestions!, s => s.NormalizedCommand == "Get-Service");

        using var offlineServer = new NetOpsApiTestServer(dbFactory: null);
        using var offlineAdmin = offlineServer.CreateAuthenticatedClient("admin-1", "admin", "NetOpsAdmin");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await offlineAdmin.GetAsync("/api/commands/history")).StatusCode);
    }

    private static async Task SeedSampleHistoryAsync(IDbContextFactory<NetOps.Server.Data.NetOpsDbContext> factory)
    {
        var now = new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);
        await TestInfrastructure.SeedAgentAsync(factory, "win-01", "WIN-LAB-01", "Microsoft Windows 11 Pro", seenUtc: now);
        await TestInfrastructure.SeedAgentAsync(factory, "lnx-01", "LNX-LAB-01", "Ubuntu 24.04 LTS", seenUtc: now);

        await using var db = await factory.CreateDbContextAsync();
        db.CommandExecutions.AddRange(
            new CommandExecutionEntity
            {
                CommandId = "cmd-op1-win-1", AgentId = "win-01", CommandText = "hostname", NormalizedCommand = "hostname",
                OsPlatform = "Windows", RequestedByUserId = "op-1", RequestedByUsername = "operator1",
                Status = "Completed", ExitCode = 0, OutputText = "DESKTOP-01", OutputBytes = 10,
                CreatedAtUtc = now.AddMinutes(-3), CompletedAtUtc = now.AddMinutes(-3)
            },
            new CommandExecutionEntity
            {
                CommandId = "cmd-op1-win-2", AgentId = "win-01", CommandText = "Get-Service", NormalizedCommand = "Get-Service",
                OsPlatform = "Windows", RequestedByUserId = "op-1", RequestedByUsername = "operator1",
                Status = "Completed", ExitCode = 0, OutputText = "Running...", OutputBytes = 10,
                CreatedAtUtc = now.AddMinutes(-2), CompletedAtUtc = now.AddMinutes(-2)
            },
            new CommandExecutionEntity
            {
                CommandId = "cmd-op1-lnx-1", AgentId = "lnx-01", CommandText = "df -h", NormalizedCommand = "df -h",
                OsPlatform = "Linux", RequestedByUserId = "op-1", RequestedByUsername = "operator1",
                Status = "Completed", ExitCode = 0, OutputText = "/dev/sda1 50%", OutputBytes = 13,
                CreatedAtUtc = now.AddMinutes(-1), CompletedAtUtc = now.AddMinutes(-1)
            },
            new CommandExecutionEntity
            {
                CommandId = "cmd-op2-win", AgentId = "win-01", CommandText = "whoami", NormalizedCommand = "whoami",
                OsPlatform = "Windows", RequestedByUserId = "op-2", RequestedByUsername = "operator2",
                Status = "Completed", ExitCode = 0, OutputText = "lab\\operator2", OutputBytes = 13,
                CreatedAtUtc = now, CompletedAtUtc = now
            });

        await db.SaveChangesAsync();
    }
}

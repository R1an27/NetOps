using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NetOps.Server.Data.Entities;
using NetOps.Server.Services;
using NetOps.Shared;
using Xunit;

namespace NetOps.Server.Tests;

public class CommandHistoryTests
{
    [Fact]
    public void NormalizeCommandAndTruncateUtf8PreserveMultiByteBoundaries()
    {
        var normalized = CommandHistoryService.NormalizeCommand("  Get-Process  \r\n\t |  Select-Object   -First  5  ");
        Assert.Equal("Get-Process | Select-Object -First 5", normalized);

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
    public async Task BufferedOutputAvoidsPerChunkDbWritesAndPersistsStatusesAndAudit()
    {
        await using var sqlite = await TestInfrastructure.CreateSqliteDatabaseAsync();
        await TestInfrastructure.SeedAgentAsync(sqlite.Factory, "win-01", "WIN-01", "Microsoft Windows 11 Pro");

        var service = new CommandHistoryService(sqlite.Factory);
        var user = TestInfrastructure.CreatePrincipal("op-1", "operator1", "NetOpsOperator");
        var agent = TestInfrastructure.CreateAgentInfo("win-01", "Microsoft Windows 11 Pro");

        await service.RecordSubmittedAsync("cmd-ok", "win-01", "conn-1", "  hostname  ", 60, user, "NetOpsOperator", null, agent);
        await service.MarkDispatchedAsync("cmd-ok");

        service.AppendOutputChunk("cmd-ok", "win-01", "LINE-1", isError: false);
        service.AppendOutputChunk("cmd-ok", "win-01", "WARN-1", isError: true);

        await using (var dbBeforeComplete = sqlite.Factory.CreateDbContext())
        {
            var running = await dbBeforeComplete.CommandExecutions.SingleAsync(x => x.CommandId == "cmd-ok");
            Assert.Equal("Running", running.Status);
            Assert.Equal("  hostname  ".Trim(), running.CommandText);
            Assert.Equal("hostname", running.NormalizedCommand);
            Assert.Equal(string.Empty, running.OutputText);
            Assert.Equal(0, running.OutputBytes);
            var audit = await dbBeforeComplete.AuditLogs.SingleAsync(x => x.CorrelationId == "cmd-ok");
            Assert.Equal("CommandSubmitted", audit.Action);
            Assert.Equal("NetOpsOperator", audit.ActorRole);
            using var doc = JsonDocument.Parse(audit.DetailsJson);
            Assert.Equal("hostname", doc.RootElement.GetProperty("normalizedCommand").GetString());
        }

        await service.CompleteFromAgentAsync(new CommandOutput
        {
            AgentId = "win-01",
            CommandId = "cmd-ok",
            OutputLine = "[EXIT CODE: 0] - Hoàn thành",
            IsError = false,
            IsCompleted = true,
            ExitCode = 0
        });

        await using (var dbAfter = sqlite.Factory.CreateDbContext())
        {
            var completed = await dbAfter.CommandExecutions.SingleAsync(x => x.CommandId == "cmd-ok");
            Assert.Equal("Completed", completed.Status);
            Assert.Equal(0, completed.ExitCode);
            Assert.Contains("LINE-1", completed.OutputText);
            Assert.Contains("WARN-1", completed.ErrorOutputText);
            Assert.False(completed.IsOutputTruncated);
            Assert.NotNull(completed.CompletedAtUtc);
        }

        await service.RecordSubmittedAsync("cmd-big", "win-01", "conn-1", "cat big.log", 60, user, "NetOpsOperator", null, agent);
        var hugeChunk = new string('A', 70 * 1024);
        service.AppendOutputChunk("cmd-big", "win-01", hugeChunk, isError: false);
        service.AppendOutputChunk("cmd-big", "win-01", hugeChunk, isError: false);
        await service.CompleteFromAgentAsync(new CommandOutput
        {
            AgentId = "win-01", CommandId = "cmd-big", OutputLine = "[EXIT CODE: 1] - Lỗi",
            IsError = true, IsCompleted = true, ExitCode = 1
        });

        await service.RecordSubmittedAsync("cmd-timeout", "win-01", "conn-1", "ping -t 1.1.1.1", 5, user, "NetOpsOperator", null, agent);
        await service.CompleteFromAgentAsync(new CommandOutput
        {
            AgentId = "win-01", CommandId = "cmd-timeout", OutputLine = "[EXIT CODE: -1] - Timeout/Hủy lệnh",
            IsError = true, IsCompleted = true, ExitCode = -1
        });

        await service.RecordSubmittedAsync("cmd-cancel", "win-01", "conn-1", "Start-Sleep 60", 60, user, "NetOpsOperator", null, agent);
        service.MarkStopRequested("cmd-cancel");
        await service.CompleteFromAgentAsync(new CommandOutput
        {
            AgentId = "win-01", CommandId = "cmd-cancel", OutputLine = "[EXIT CODE: -2] - Đã dừng khẩn cấp",
            IsError = true, IsCompleted = true, ExitCode = -2
        });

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

        var service = new CommandHistoryService(sqlite.Factory);
        var user = TestInfrastructure.CreatePrincipal("op-1", "operator1", "NetOpsOperator");
        var agent = TestInfrastructure.CreateAgentInfo("lnx-01", "Ubuntu 24.04 LTS");

        await service.RecordSubmittedAsync("cmd-offline", "lnx-01", "conn-old", "uname -a", 60, user, "NetOpsOperator", null, agent);
        await service.FinishWithErrorAsync("cmd-offline", "lnx-01", "AgentOffline", -1, "[ERROR] Agent lnx-01 đang offline.");

        await service.RecordSubmittedAsync("cmd-old-conn", "lnx-01", "conn-old", "tail -f /var/log/syslog", 60, user, "NetOpsOperator", null, agent);
        await service.MarkDispatchedAsync("cmd-old-conn");
        service.AppendOutputChunk("cmd-old-conn", "lnx-01", "partial line before drop", isError: false);

        // Agent reconnect nhanh bằng ConnectionId mới trước khi kết nối cũ đóng -> lệnh của kết nối mới KHÔNG bị đóng nhầm.
        await service.RecordSubmittedAsync("cmd-new-conn", "lnx-01", "conn-new", "df -h", 60, user, "NetOpsOperator", null, agent);
        await service.MarkConnectionDisconnectedAsync("lnx-01", "conn-old");

        // Mô phỏng Server restart (mất buffer RAM) -> RecoverInterruptedOnStartupAsync đóng lệnh còn kẹt Queued/Running.
        var restartedService = new CommandHistoryService(sqlite.Factory);
        var recovered = await restartedService.RecoverInterruptedOnStartupAsync();
        Assert.Equal(1, recovered);

        await using var db = sqlite.Factory.CreateDbContext();
        var offline = await db.CommandExecutions.SingleAsync(x => x.CommandId == "cmd-offline");
        Assert.Equal("AgentOffline", offline.Status);
        Assert.Equal(-1, offline.ExitCode);

        var oldConn = await db.CommandExecutions.SingleAsync(x => x.CommandId == "cmd-old-conn");
        Assert.Equal("AgentOffline", oldConn.Status);
        Assert.Contains("partial line before drop", oldConn.OutputText);

        var interrupted = await db.CommandExecutions.SingleAsync(x => x.CommandId == "cmd-new-conn");
        Assert.Equal("Interrupted", interrupted.Status);
        Assert.NotNull(interrupted.CompletedAtUtc);
    }

    [Fact]
    public async Task SpoofedAgentCannotAppendOrOverwriteOtherAgentsCommand()
    {
        await using var sqlite = await TestInfrastructure.CreateSqliteDatabaseAsync();
        await TestInfrastructure.SeedAgentAsync(sqlite.Factory, "win-01", "WIN-01", "Microsoft Windows 11 Pro");

        var service = new CommandHistoryService(sqlite.Factory);
        var user = TestInfrastructure.CreatePrincipal("op-1", "operator1", "NetOpsOperator");
        var agent = TestInfrastructure.CreateAgentInfo("win-01", "Microsoft Windows 11 Pro");

        await service.RecordSubmittedAsync("cmd-protected", "win-01", "conn-1", "whoami", 60, user, "NetOpsOperator", null, agent);
        service.AppendOutputChunk("cmd-protected", "win-01", "legit-line", isError: false);

        // Agent giả mạo (dù đã hết CommandRoute) không thể ghi chunk hay complete lệnh của Agent win-01.
        service.AppendOutputChunk("cmd-protected", "evil-agent", "spoofed-chunk", isError: false);
        await service.CompleteFromAgentAsync(new CommandOutput
        {
            AgentId = "evil-agent", CommandId = "cmd-protected", OutputLine = "spoofed-final", IsCompleted = true, ExitCode = 1
        });

        await using (var dbMid = sqlite.Factory.CreateDbContext())
        {
            var current = await dbMid.CommandExecutions.SingleAsync(x => x.CommandId == "cmd-protected");
            Assert.Equal("Queued", current.Status);
            Assert.Null(current.CompletedAtUtc);
        }

        // Hoàn tất hợp lệ bởi win-01 -> thử complete lần 2 không thể ghi đè.
        await service.CompleteFromAgentAsync(new CommandOutput
        {
            AgentId = "win-01", CommandId = "cmd-protected", OutputLine = "done", IsCompleted = true, ExitCode = 0
        });
        await service.CompleteFromAgentAsync(new CommandOutput
        {
            AgentId = "win-01", CommandId = "cmd-protected", OutputLine = "overwrite-attempt", IsCompleted = true, ExitCode = 9
        });

        await using var dbEnd = sqlite.Factory.CreateDbContext();
        var done = await dbEnd.CommandExecutions.SingleAsync(x => x.CommandId == "cmd-protected");
        Assert.Equal("Completed", done.Status);
        Assert.Equal(0, done.ExitCode);
        Assert.Contains("legit-line", done.OutputText);
        Assert.DoesNotContain("spoofed", done.OutputText);
        Assert.DoesNotContain("overwrite-attempt", done.OutputText);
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

        // 1. Chưa đăng nhập -> 401; Viewer không thuộc RunCommands -> 403
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.GetAsync("/api/commands/history")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewerClient.GetAsync("/api/commands/history")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewerClient.GetAsync("/api/commands/top")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewerClient.GetAsync("/api/commands/autocomplete?q=get")).StatusCode);

        // 2. Operator1 chỉ xem được lệnh của chính mình (history, detail, autocomplete)
        var op1History = await op1Client.GetFromJsonAsync<PagedResultDto<CommandExecutionSummaryDto>>(
            "/api/commands/history?requestedByUserId=op-2");
        Assert.NotNull(op1History);
        Assert.All(op1History!.Items, item => Assert.Equal("op-1", item.RequestedByUserId));

        Assert.Equal(HttpStatusCode.Forbidden, (await op1Client.GetAsync("/api/commands/cmd-op2-win")).StatusCode);

        var op1Detail = await op1Client.GetFromJsonAsync<CommandExecutionDetailDto>("/api/commands/cmd-op1-win-1");
        Assert.Equal("DESKTOP-01", op1Detail?.OutputText);

        var op1Auto = await op1Client.GetFromJsonAsync<List<CommandSuggestionDto>>("/api/commands/autocomplete?os=Windows&q=who");
        Assert.Empty(op1Auto!); // Không lộ lệnh "whoami" của op-2!

        // 3. Admin xem toàn bộ, lọc Top & Autocomplete theo OS
        var adminHistory = await adminClient.GetFromJsonAsync<PagedResultDto<CommandExecutionSummaryDto>>("/api/commands/history");
        Assert.Equal(4, adminHistory?.TotalCount);

        var linuxTop = await adminClient.GetFromJsonAsync<List<TopCommandDto>>("/api/commands/top?os=Linux");
        var topLinux = Assert.Single(linuxTop!);
        Assert.Equal("df -h", topLinux.NormalizedCommand);

        var winSuggestions = await adminClient.GetFromJsonAsync<List<CommandSuggestionDto>>(
            "/api/commands/autocomplete?os=Windows&q=get");
        Assert.Contains(winSuggestions!, s => s.NormalizedCommand == "Get-Service");

        // 4. Khi chưa cấu hình DB, EndpointFilter trả 503 thay vì 500 DI exception
        using var offlineServer = new NetOpsApiTestServer(dbFactory: null);
        using var offlineAdmin = offlineServer.CreateAuthenticatedClient("admin-1", "admin", "NetOpsAdmin");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await offlineAdmin.GetAsync("/api/commands/history")).StatusCode);
    }

    private static async Task SeedSampleHistoryAsync(Microsoft.EntityFrameworkCore.IDbContextFactory<NetOps.Server.Data.NetOpsDbContext> factory)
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

using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NetOps.Agent;
using NetOps.Agent.Services;
using NetOps.Shared;

const string DefaultHubUrl = "https://api.r1antech.online/hubs/agents";
const string DefaultTokenUrl = "https://auth.r1antech.online/realms/netops/protocol/openid-connect/token";



// Dùng lúc cấp quyền lần đầu. Lệnh này chỉ in ID của máy rồi thoát, chưa mở kết nối mạng.
if (args is ["--show-id"])
{
    Console.WriteLine(SystemInfoService.GetAgentId());
    return;
}

var builder = Host.CreateApplicationBuilder(args);

// [BỔ SUNG - CK03] Đăng ký chạy dưới dạng Windows Service (tự bật cùng Windows, hỗ trợ SCM Start/Stop)
builder.Services.AddWindowsService(options =>
{
    options.ServiceName = "NetOpsAgent";
});

// Giữ tương thích khi chạy dưới dạng systemd service trên Linux
builder.Services.AddSystemd();

builder.Services.AddSingleton<CommandExecutor>();
// [BỔ SUNG - CK07] Đăng ký dịch vụ quét và dọn rác ổ cứng an toàn theo Whitelist
builder.Services.AddSingleton<DiskCleanupService>();
// [BỔ SUNG - CK09] Đăng ký dịch vụ gom log WARN/ERROR và phát hiện SSH auth failure
builder.Services.AddSingleton<LogCollectorService>();

builder.Services.AddHostedService(sp => new AgentWorkerService(
    sp.GetRequiredService<CommandExecutor>(),
    sp.GetRequiredService<DiskCleanupService>(),
    sp.GetRequiredService<LogCollectorService>(),
    sp.GetRequiredService<ILogger<AgentWorkerService>>(),
    args,
    DefaultHubUrl,
    DefaultTokenUrl));

var host = builder.Build();
await host.RunAsync();

public sealed class AgentWorkerService(
    CommandExecutor commandExecutor,
    DiskCleanupService diskCleanupService,
    LogCollectorService logCollectorService,
    ILogger<AgentWorkerService> logger,
    string[] args,
    string defaultHubUrl,
    string defaultTokenUrl) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var cliHubUrl = args.FirstOrDefault(arg => !string.IsNullOrWhiteSpace(arg) && !arg.StartsWith("--"));
        var envHubUrl = Environment.GetEnvironmentVariable("NETOPS_HUB_URL");
        var hubUrl = !string.IsNullOrWhiteSpace(cliHubUrl)
            ? cliHubUrl
            : !string.IsNullOrWhiteSpace(envHubUrl)
                ? envHubUrl
                : defaultHubUrl;

        if (!Uri.TryCreate(hubUrl, UriKind.Absolute, out var hubUri) || !CanSendCredentialsTo(hubUri))
        {
            logger.LogError("Hub URL phai dung HTTPS; HTTP chi duoc dung tren localhost.");
            return;
        }

        var tokenUrl = Environment.GetEnvironmentVariable("NETOPS_TOKEN_URL");
        if (tokenUrl is null && hubUri.Authority == new Uri(defaultHubUrl).Authority)
            tokenUrl = defaultTokenUrl;

        if (!Uri.TryCreate(tokenUrl, UriKind.Absolute, out var tokenUri) || !CanSendCredentialsTo(tokenUri))
        {
            logger.LogError("Hãy đặt NETOPS_TOKEN_URL tới endpoint cấp token của Keycloak. Dùng HTTPS, hoặc HTTP trên localhost.");
            return;
        }

        var info = SystemInfoService.GetRegistrationInfo();
        var secretPath = Path.Combine(SystemInfoService.GetDataDirectory(), "client-secret.txt");
        if (!File.Exists(secretPath))
        {
            logger.LogError("Hãy cấp Client ID {AgentId} trong Keycloak và lưu secret của máy vào {SecretPath}.",
                info.AgentId, secretPath);
            return;
        }

        logger.LogInformation("Agent {Hostname} (ID: {AgentId}) khoi dong dich vu nen.", info.Hostname, info.AgentId);

        using var keycloak = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        await using var connection = new HubConnectionBuilder()
            .WithUrl(hubUri, HttpTransportType.WebSockets, options =>
            {
                options.AccessTokenProvider = () =>
                    AgentTokenClient.RequestAsync(keycloak, tokenUri, info.AgentId, secretPath, stoppingToken);
            })
            .Build();

        var commandLock = new SemaphoreSlim(1, 1);

        // Lắng nghe lệnh thực thi từ Server
        connection.On<CommandRequest>("ReceiveCommand", cmdReq =>
        {
            logger.LogInformation("Nhan lenh {CommandId}: {CommandText}", cmdReq.CommandId, cmdReq.CommandText);
            _ = ExecuteAssignedCommandAsync(commandExecutor, commandLock, connection, cmdReq, info.AgentId, stoppingToken);
        });

        // [BỔ SUNG - CK03] Lắng nghe tín hiệu dừng khẩn cấp (nút Stop) để ngắt ngay lệnh đang treo
        connection.On<CancelCommandRequest>("CancelCommand", cancelReq =>
        {
            logger.LogWarning("Nhan yeu cau dung khan cap lenh {CommandId}: {Reason}",
                cancelReq.CommandId, cancelReq.Reason);
            commandExecutor.TryCancelCommand(cancelReq.CommandId);
        });
        // [BỔ SUNG - CK07] Lắng nghe yêu cầu quét xem trước (Dry-run) từ Server (chỉ đo dung lượng, chưa xóa dữ liệu)
        connection.On<DiskCleanupScanRequest>("ScanDiskCleanup", scanReq =>
        {
            logger.LogInformation("Nhan yeu cau quet Dry-run o cung (ScanId: {ScanId})", scanReq.ScanId);
            _ = Task.Run(async () =>
            {
                try
                {
                    var result = await Task.Run(() => diskCleanupService.ScanDryRun(info.AgentId, scanReq, stoppingToken), stoppingToken);
                    await connection.InvokeAsync("SubmitDiskCleanupScanResult", result, stoppingToken);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Loi gui ket qua quet Dry-run {ScanId}", scanReq.ScanId);
                }
            }, stoppingToken);
        });

        // [BỔ SUNG - CK07] Lắng nghe lệnh dọn dẹp thực tế sau khi Admin đã phê duyệt (HITL)
        // Sử dụng chung commandLock để tránh xung đột tài nguyên nếu Agent đang thực thi một lệnh shell khác
        connection.On<DiskCleanupExecuteRequest>("ExecuteDiskCleanup", execReq =>
        {
            logger.LogWarning("Nhan lenh don dep o cung da duoc phe duyet (ExecutionId: {ExecutionId})", execReq.ExecutionId);
            _ = Task.Run(async () =>
            {
                await commandLock.WaitAsync(stoppingToken);
                try
                {
                    var result = await Task.Run(() => diskCleanupService.ExecuteApprovedCleanup(info.AgentId, execReq, stoppingToken), stoppingToken);
                    await connection.InvokeAsync("SubmitDiskCleanupExecuteResult", result, stoppingToken);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Loi gui ket qua thuc thi don dep {ExecutionId}", execReq.ExecutionId);
                }
                finally
                {
                    commandLock.Release();
                }
            }, stoppingToken);
        });
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await connection.StartAsync(stoppingToken);
                var reply = await connection.InvokeAsync<RegisterAgentResponse>("Register", info, stoppingToken);
                if (!reply.Success)
                    throw new InvalidOperationException(reply.Message);

                logger.LogInformation("Server phan hoi: {Message}", reply.Message);

                var logTick = 0;
                using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
                while (await timer.WaitForNextTickAsync(stoppingToken))
                {
                    var currentCpu = MetricsExportService.GetCpuUsagePercent();
                    var currentRamBytes = MetricsExportService.GetMemoryUsedBytes();
                    var currentDiskFreeBytes = MetricsExportService.GetSystemDriveFreeBytes();
                    var (netRxKbps, netTxKbps) = MetricsExportService.GetNetworkThroughputKbps();

                    await connection.InvokeAsync("Heartbeat", new HeartbeatMessage
                    {
                        AgentId = info.AgentId,
                        TimestampUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                        CpuUsagePercent = currentCpu,
                        MemoryUsedBytes = currentRamBytes,
                        DiskFreeBytes = currentDiskFreeBytes,
                        NetworkRxKbps = netRxKbps,
                        NetworkTxKbps = netTxKbps
                    }, stoppingToken);

                    var ramMb = currentRamBytes / (1024 * 1024);
                    var diskGb = Math.Round((double)currentDiskFreeBytes / (1024 * 1024 * 1024), 1);
                    logger.LogInformation("Heartbeat: CPU {Cpu:F1}% | RAM {Ram} MB | Disk {Disk:F1} GB | Net RX (DL): {Rx:F1} KB/s, TX (UL): {Tx:F1} KB/s",
                        currentCpu, ramMb, diskGb, netRxKbps, netTxKbps);

                    if (++logTick >= 3)
                    {
                        logTick = 0;
                        try
                        {
                            var logs = await logCollectorService.CollectAsync(stoppingToken);
                            if (logs.Count > 0)
                            {
                                await connection.InvokeAsync("SubmitAgentLogs", new SubmitAgentLogsRequest
                                {
                                    AgentId = info.AgentId,
                                    Entries = logs
                                }, stoppingToken);
                                logger.LogInformation("Da gui {Count} dong log CK09 len Server.", logs.Count);
                            }
                        }
                        catch (Exception logEx) when (logEx is not OperationCanceledException)
                        {
                            logger.LogWarning(logEx, "Khong gui duoc batch log CK09.");
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning("Ket noi bi gian doan: {Message}. Thu lai sau 5 giay.", ex.Message);
            }
            finally
            {
                await connection.StopAsync();
            }

            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }
    }

    private static bool CanSendCredentialsTo(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback);

    private static async Task ExecuteAssignedCommandAsync(
        CommandExecutor executor,
        SemaphoreSlim commandLock,
        HubConnection connection,
        CommandRequest command,
        string agentId,
        CancellationToken shutdownToken)
    {
        var lockAcquired = false;
        try
        {
            await commandLock.WaitAsync(shutdownToken);
            lockAcquired = true;

            await executor.ExecuteCommandAsync(
                command,
                output => connection.InvokeAsync("SendCommandOutput", output, shutdownToken),
                agentId,
                shutdownToken);
        }
        catch (OperationCanceledException) when (shutdownToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Loi khi gui ket qua lenh {command.CommandId}: {ex.Message}");
        }
        finally
        {
            if (lockAcquired)
                commandLock.Release();
        }
    }
}
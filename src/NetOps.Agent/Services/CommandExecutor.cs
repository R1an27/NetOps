using System.Diagnostics;
using Microsoft.Extensions.Logging;
using NetOps.Shared;

namespace NetOps.Agent.Services
{
    /// <summary>
    /// Chịu trách nhiệm thực thi lệnh cục bộ trên máy Agent (Windows/Linux)
    /// </summary>
    public class CommandExecutor
    {
        private readonly ILogger<CommandExecutor> _logger;

        // [BỔ SUNG - CK03] Theo dõi tiến trình lệnh đang chạy để hỗ trợ dừng khẩn cấp (nút Stop)
        private readonly object _activeCommandLock = new();
        private string? _activeCommandId;
        private CancellationTokenSource? _activeCommandCts;
        private bool _cancelledByStopButton;

        public CommandExecutor(ILogger<CommandExecutor> logger)
        {
            _logger = logger;
        }

        // [BỔ SUNG - CK03] Kích hoạt ngắt lệnh đang chạy khi nhận tín hiệu Stop từ Server/Desktop
        public bool TryCancelCommand(string? commandId)
        {
            lock (_activeCommandLock)
            {
                if (_activeCommandCts is null || _activeCommandCts.IsCancellationRequested)
                    return false;

                if (!string.IsNullOrWhiteSpace(commandId)
                    && !string.Equals(_activeCommandId, commandId, StringComparison.Ordinal))
                {
                    return false;
                }

                _cancelledByStopButton = true;
                _activeCommandCts.Cancel();
                return true;
            }
        }

        public async Task ExecuteCommandAsync(
            CommandRequest request,
            Func<CommandOutput, Task> sendOutputAsync,
            string agentId,
            CancellationToken shutdownToken = default)
        {
            // [BỔ SUNG - CK03] Token hủy riêng cho thao tác bấm nút Stop dừng khẩn cấp từ Desktop
            using var manualCancelCts = new CancellationTokenSource();

            // 1. Gắn chung cả 3 điều kiện hủy vào 1 token: hết thời gian (Timeout), Agent đang tắt (Ctrl+C / Service Stop), HOẶC bấm nút Stop.
            // Nhờ đó khi dừng Agent hoặc bấm Stop giữa chừng, tiến trình con cũng bị dọn sạch ngay thay vì chạy ngầm mồ côi.
            var timeoutSeconds = request.TimeoutSeconds > 0 ? request.TimeoutSeconds : 60;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(shutdownToken, manualCancelCts.Token);
            cts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
            var token = cts.Token;

            lock (_activeCommandLock)
            {
                _activeCommandId = request.CommandId;
                _activeCommandCts = manualCancelCts;
                _cancelledByStopButton = false;
            }

            // 2. Chọn Shell dựa trên nền tảng và yêu cầu
            var psi = new ProcessStartInfo
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Environment.CurrentDirectory
            };

            if (OperatingSystem.IsWindows())
            {
                psi.FileName = "powershell.exe";
                // Dùng -NonInteractive và -NoProfile để script chạy ngầm ổn định, không bị treo chờ input
                psi.ArgumentList.Add("-NoProfile");
                psi.ArgumentList.Add("-NonInteractive");
                psi.ArgumentList.Add("-Command");
                psi.ArgumentList.Add(request.CommandText);
            }
            else
            {
                // Mặc định cho Linux/MacOS hoặc yêu cầu Bash
                psi.FileName = "/bin/bash";
                psi.ArgumentList.Add("-c");
                psi.ArgumentList.Add(request.CommandText);
            }

            using var process = new Process { StartInfo = psi };
            Task? readOutTask = null;
            Task? readErrTask = null;

            try
            {
                process.Start();
                _logger.LogInformation("Bắt đầu chạy lệnh {CommandId}, PID: {PID}", request.CommandId, process.Id);

                // 3. Đọc Real-time StdOut và StdErr song song
                readOutTask = StreamOutputAsync(process.StandardOutput, request.CommandId, agentId, false, sendOutputAsync, token);
                readErrTask = StreamOutputAsync(process.StandardError, request.CommandId, agentId, true, sendOutputAsync, token);

                // Đợi Process chạy xong HOẶC bị Timeout / bấm Stop (bị hủy bởi token)
                await process.WaitForExitAsync(token);
                await Task.WhenAll(readOutTask, readErrTask);

                // Báo cáo lệnh hoàn tất
                await SendCommandStatusAsync(sendOutputAsync, agentId, request.CommandId, process.ExitCode, "Hoàn thành");
            }
            catch (OperationCanceledException)
            {
                bool stoppedByOperator;
                lock (_activeCommandLock)
                {
                    stoppedByOperator = _cancelledByStopButton;
                }

                _logger.LogWarning(
                    stoppedByOperator
                        ? "Lệnh {CommandId} bị dừng khẩn cấp bởi quản trị viên. Tiến hành dọn dẹp Process Tree."
                        : "Lệnh {CommandId} bị Timeout hoặc hủy. Tiến hành dọn dẹp Process Tree.",
                    request.CommandId);

                // CƠ CHẾ KILL TOÀN BỘ PROCESS TREE (Tránh treo ngầm)
                // true = Kill cả tiến trình cha lẫn các tiến trình con do nó sinh ra
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                }
                catch (InvalidOperationException)
                {
                    // Tiến trình vừa tự thoát ngay trước khi gọi Kill
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    // Tiến trình hoặc tiến trình con đang thoát dở
                }

                await AwaitReaderCleanupAsync(readOutTask);
                await AwaitReaderCleanupAsync(readErrTask);

                // Nếu bị hủy vì Agent đang tắt thì dừng luôn, không cố gửi mạng lên kết nối đang đóng.
                if (!shutdownToken.IsCancellationRequested)
                {
                    var statusMessage = stoppedByOperator
                        ? "Đã dừng khẩn cấp bởi quản trị viên (Đã dọn dẹp Process Tree)"
                        : "Timeout/Hủy lệnh (Đã dọn dẹp Process Tree)";
                    var exitCode = stoppedByOperator ? -2 : -1;

                    await SendCommandStatusAsync(sendOutputAsync, agentId, request.CommandId, exitCode, statusMessage);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi khi chạy lệnh {CommandId}", request.CommandId);
                await SendCommandStatusAsync(sendOutputAsync, agentId, request.CommandId, -1, $"Lỗi hệ thống: {ex.Message}");
            }
            finally
            {
                lock (_activeCommandLock)
                {
                    if (string.Equals(_activeCommandId, request.CommandId, StringComparison.Ordinal))
                    {
                        _activeCommandId = null;
                        _activeCommandCts = null;
                        _cancelledByStopButton = false;
                    }
                }
            }
        }

        private static async Task AwaitReaderCleanupAsync(Task? readerTask)
        {
            if (readerTask is null)
                return;

            try
            {
                await readerTask;
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch (IOException)
            {
            }
        }

        // Đọc từng dòng kết quả và đẩy về Server ngay lập tức
        private static async Task StreamOutputAsync(
            StreamReader reader,
            string commandId,
            string agentId,
            bool isError,
            Func<CommandOutput, Task> sendOutputAsync,
            CancellationToken token)
        {
            while (await reader.ReadLineAsync(token) is { } line)
            {
                var output = new CommandOutput
                {
                    AgentId = agentId,
                    CommandId = commandId,
                    OutputLine = line,
                    IsError = isError
                };
                await sendOutputAsync(output);
            }
        }

        private static async Task SendCommandStatusAsync(
            Func<CommandOutput, Task> sendOutputAsync,
            string agentId,
            string commandId,
            int exitCode,
            string status)
        {
            var output = new CommandOutput
            {
                AgentId = agentId,
                CommandId = commandId,
                OutputLine = $"[EXIT CODE: {exitCode}] - {status}",
                IsError = exitCode != 0,
                IsCompleted = true,
                ExitCode = exitCode
            };
            await sendOutputAsync(output);
        }
    }
}
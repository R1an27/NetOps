using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using NetOps.Shared;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace NetOps.Server.Services.Agentless;

/// <summary>
/// [CK11] Dịch vụ SSH Agentless: chạy lệnh trực tiếp vào máy chưa cài Agent qua SSH.NET.
/// Bắt buộc kiểm tra Host Key SHA-256 (chống MITM), có timeout, cắt output an toàn và không bao giờ log mật khẩu.
/// </summary>
public class SshCommandService
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10); // Tối đa 10 giây cho bước bắt tay TCP/SSH
    private readonly ILogger<SshCommandService> _logger;

    public SshCommandService(ILogger<SshCommandService> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Bước 1 (TOFU): Mở bắt tay SSH tới host:port chỉ để lấy thuật toán & vân tay SHA-256 của Host Key,
    /// sau đó chủ động từ chối (e.CanTrust = false) ngay lập tức mà KHÔNG gửi mật khẩu thật.
    /// </summary>
    public Task<SshProbeHostKeyResponse> ProbeHostKeyAsync(string host, int port, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();

            string? capturedAlgorithm = null;
            string? capturedFingerprint = null;

            // Dùng NoneAuthenticationMethod để chỉ thực hiện bước trao đổi khóa SSH, không gửi credential
            var connInfo = new Renci.SshNet.ConnectionInfo(host, port, "probe", new NoneAuthenticationMethod("probe"))
            {
                Timeout = ConnectTimeout
            };

            using var client = new SshClient(connInfo);

            // Sự kiện HostKeyReceived kích hoạt ngay khi máy chủ SSH gửi Public Host Key trong pha bắt tay
            client.HostKeyReceived += (_, e) =>
            {
                capturedAlgorithm = e.HostKeyName;                      // vd: "ssh-ed25519"
                capturedFingerprint = ComputeOpenSshSha256(e.HostKey);  // Tính mã "SHA256:..." chuẩn OpenSSH
                e.CanTrust = false;                                     // Chủ động ngắt ngay vì chỉ đang dò khóa
            };

            try
            {
                client.Connect();
            }
            catch (SshConnectionException) when (!string.IsNullOrWhiteSpace(capturedFingerprint))
            {
                // Ngoại lệ này là mong đợi vì ta cố tình đặt e.CanTrust = false sau khi đã đọc được Host Key
            }

            if (string.IsNullOrWhiteSpace(capturedFingerprint))
                throw new InvalidOperationException($"Không lấy được SSH Host Key từ {host}:{port}.");

            _logger.LogInformation("Đã lấy SSH Host Key từ {Host}:{Port} ({Alg} {Fp}).",
                host, port, capturedAlgorithm, capturedFingerprint);

            return new SshProbeHostKeyResponse(
                host,
                port,
                capturedAlgorithm ?? "unknown",
                capturedFingerprint);
        }, ct);
    }

    /// <summary>
    /// Bước 2: Kết nối SSH có đối chiếu chặt ExpectedHostKeyFingerprint, thực thi lệnh và trả stdout/stderr/exitCode.
    /// </summary>
    public Task<SshExecuteCommandResponse> ExecuteCommandAsync(
        SshExecuteCommandRequest request,
        string commandId,
        CancellationToken ct)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();

            // Chuẩn hóa fingerprint kỳ vọng; cấm bỏ trống để tránh kết nối mù không kiểm tra khóa
            var expectedFp = NormalizeFingerprint(request.ExpectedHostKeyFingerprint);
            if (string.IsNullOrWhiteSpace(expectedFp))
                throw new InvalidOperationException("Bắt buộc phải có ExpectedHostKeyFingerprint để chống giả mạo máy chủ (MITM).");

            var timeoutSeconds = Math.Clamp(request.TimeoutSeconds, 1, 300);
            var stopwatch = Stopwatch.StartNew();

            // Tạo danh sách phương thức xác thực (Password hoặc Private Key PEM) trong phạm vi using để tự dọn RAM
            var authMethods = new List<AuthenticationMethod>();
            MemoryStream? keyStream = null;
            PrivateKeyFile? keyFile = null;

            try
            {
                if (!string.IsNullOrWhiteSpace(request.PrivateKeyPem))
                {
                    // Nạp khóa bí mật từ chuỗi PEM trong bộ nhớ (không ghi ra file tạm trên đĩa)
                    keyStream = new MemoryStream(Encoding.UTF8.GetBytes(request.PrivateKeyPem));
                    keyFile = string.IsNullOrEmpty(request.PrivateKeyPassphrase)
                        ? new PrivateKeyFile(keyStream)
                        : new PrivateKeyFile(keyStream, request.PrivateKeyPassphrase);
                    authMethods.Add(new PrivateKeyAuthenticationMethod(request.Username, keyFile));
                }

                if (!string.IsNullOrEmpty(request.Password))
                {
                    authMethods.Add(new PasswordAuthenticationMethod(request.Username, request.Password));
                }

                if (authMethods.Count == 0)
                    throw new InvalidOperationException("Vui lòng cung cấp Password hoặc Private Key PEM.");

                var connInfo = new Renci.SshNet.ConnectionInfo(request.Host, request.Port, request.Username, authMethods.ToArray())
                {
                    Timeout = ConnectTimeout
                };

                string? actualFp = null;
                bool hostKeyMismatch = false;

                using var client = new SshClient(connInfo);

                // Đối chiếu dấu vân tay SHA-256 trong pha bắt tay SSH
                client.HostKeyReceived += (_, e) =>
                {
                    actualFp = ComputeOpenSshSha256(e.HostKey);
                    var expectedBytes = Encoding.UTF8.GetBytes(expectedFp);
                    var actualBytes = Encoding.UTF8.GetBytes(actualFp);

                    // Dùng FixedTimeEquals so sánh chuỗi cố định thời gian, chỉ tin cậy khi khớp 100%
                    var matched = expectedBytes.Length == actualBytes.Length
                        && CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);

                    e.CanTrust = matched;
                    hostKeyMismatch = !matched;
                };

                try
                {
                    client.Connect();
                }
                catch (SshConnectionException) when (hostKeyMismatch)
                {
                    // Báo lỗi rõ ràng cho Admin khi máy đích đổi khóa hoặc bị MITM
                    throw new InvalidOperationException(
                        $"Host Key không khớp! Kỳ vọng '{expectedFp}', máy chủ trả về '{actualFp}'. Đã từ chối kết nối.");
                }

                using var cmd = client.CreateCommand(request.CommandText);
                cmd.CommandTimeout = TimeSpan.FromSeconds(timeoutSeconds);

                // Nếu HTTP request bị hủy (Desktop bấm đóng/cancel), chủ động ngắt phiên SSH để giải phóng tài nguyên
                using var cancelReg = ct.Register(() =>
                {
                    try { if (client.IsConnected) client.Disconnect(); }
                    catch { /* Bỏ qua lỗi khi đóng khẩn cấp */ }
                });

                bool timedOut = false;
                string rawStdout;
                string rawStderr;
                int exitCode;

                try
                {
                    // Chạy lệnh đồng bộ trên thread pool, có giới hạn bởi cmd.CommandTimeout
                    rawStdout = cmd.Execute();
                    rawStderr = cmd.Error ?? string.Empty;
                    exitCode = cmd.ExitStatus ?? 0;
                }
                catch (SshOperationTimeoutException)
                {
                    // Hết thời gian chờ -> thu hồi phần output đã đọc được (nếu có) và đánh dấu TimedOut
                    timedOut = true;
                    rawStdout = cmd.Result ?? string.Empty;
                    rawStderr = string.IsNullOrWhiteSpace(cmd.Error)
                        ? $"Lệnh SSH vượt quá giới hạn thời gian ({timeoutSeconds} giây)."
                        : cmd.Error;
                    exitCode = -1;
                }
                finally
                {
                    if (client.IsConnected)
                        client.Disconnect();
                }

                stopwatch.Stop();

                // Tái sử dụng hàm cắt UTF-8 chuẩn 128 KB của CK04 để tránh tràn RAM / payload quá lớn
                var stdout = CommandHistoryService.TruncateUtf8(
                    rawStdout, CommandHistoryService.MaxOutputBytes, out _, out var outTrunc);
                var stderr = CommandHistoryService.TruncateUtf8(
                    rawStderr, CommandHistoryService.MaxOutputBytes, out _, out var errTrunc);

                // Log không bao giờ chứa password hay private key
                _logger.LogInformation(
                    "SSH Agentless {CommandId} tới {User}@{Host}:{Port} kết thúc (Exit={ExitCode}, TimedOut={TimedOut}, {Ms}ms).",
                    commandId, request.Username, request.Host, request.Port, exitCode, timedOut, stopwatch.ElapsedMilliseconds);

                return new SshExecuteCommandResponse(
                    CommandId: commandId,
                    Host: request.Host,
                    Port: request.Port,
                    HostKeyFingerprint: actualFp ?? expectedFp,
                    ExitCode: exitCode,
                    StandardOutput: stdout,
                    StandardError: stderr,
                    IsOutputTruncated: outTrunc || errTrunc,
                    TimedOut: timedOut,
                    DurationMs: stopwatch.ElapsedMilliseconds);
            }
            finally
            {
                // Giải phóng ngay đối tượng giữ Private Key trong RAM sau khi chạy xong
                keyFile?.Dispose();
                keyStream?.Dispose();
            }
        }, ct);
    }

    /// <summary>
    /// Tính dấu vân tay SHA-256 đúng định dạng của OpenSSH ("SHA256:&lt;base64-không-dấu-=&gt;"),
    /// giống hệt kết quả lệnh `ssh-keygen -lf` hoặc `ssh -v`.
    /// </summary>
    private static string ComputeOpenSshSha256(byte[] hostKey)
    {
        var hash = SHA256.HashData(hostKey);
        return $"SHA256:{Convert.ToBase64String(hash).TrimEnd('=')}";
    }

    private static string NormalizeFingerprint(string? fp)
    {
        if (string.IsNullOrWhiteSpace(fp))
            return string.Empty;

        var trimmed = fp.Trim();
        // Nếu người dùng dán phần base64 quên chữ "SHA256:" phía trước thì tự bổ sung cho chuẩn
        return trimmed.StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase)
            ? $"SHA256:{trimmed["SHA256:".Length..].Trim().TrimEnd('=')}"
            : $"SHA256:{trimmed.TrimEnd('=')}";
    }
}

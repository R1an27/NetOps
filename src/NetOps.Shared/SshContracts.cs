namespace NetOps.Shared;

/// <summary>
/// [CK11] Yêu cầu Server bắt tay SSH (chưa gửi mật khẩu) để lấy dấu vân tay Host Key SHA-256 của máy đích.
/// </summary>
public sealed record SshProbeHostKeyRequest(
    string Host,         // Địa chỉ IP hoặc tên miền máy Linux/Windows mở cổng SSH (vd: 192.168.1.50)
    int Port = 22);      // Cổng SSH, mặc định là 22

/// <summary>
/// [CK11] Kết quả Host Key trả về cho Admin xem và bấm xác nhận tin cậy (cơ chế TOFU - Trust On First Use).
/// </summary>
public sealed record SshProbeHostKeyResponse(
    string Host,
    int Port,
    string HostKeyAlgorithm,    // Thuật toán khóa máy chủ (vd: ssh-ed25519, ssh-rsa)
    string FingerprintSha256);  // Chuỗi vân tay chuẩn OpenSSH dạng "SHA256:xxxx..."

/// <summary>
/// [CK11] Yêu cầu thực thi 1 câu lệnh qua SSH Agentless.
/// Lưu ý bảo mật: Password và PrivateKeyPem chỉ nằm trong RAM của 1 request, tuyệt đối không lưu DB hay ghi log.
/// </summary>
public sealed record SshExecuteCommandRequest(
    string Host,
    int Port,
    string Username,
    string? Password,                     // Dùng khi xác thực bằng mật khẩu (null nếu dùng Private Key)
    string? PrivateKeyPem,                // Nội dung khóa bí mật PEM/OpenSSH (null nếu dùng Password)
    string? PrivateKeyPassphrase,         // Mật khẩu mở khóa file Private Key (nếu key có đặt passphrase)
    string ExpectedHostKeyFingerprint,    // BẮT BUỘC: dấu vân tay SHA256:... đã được Admin xác nhận để chống MITM
    string CommandText,                   // Nội dung câu lệnh shell cần chạy trên máy đích
    int TimeoutSeconds = 30);             // Thời gian tối đa chờ lệnh chạy xong (mặc định 30 giây, tối đa 300 giây)

/// <summary>
/// [CK11] Kết quả thực thi lệnh SSH trả về cho giao diện Desktop hiển thị.
/// </summary>
public sealed record SshExecuteCommandResponse(
    string CommandId,             // Mã định danh duy nhất cho lần chạy (dùng làm CorrelationId trong audit_logs)
    string Host,
    int Port,
    string HostKeyFingerprint,    // Dấu vân tay thực tế đã khớp thành công
    int ExitCode,                 // Mã thoát của tiến trình (0 = thành công, khác 0 = lỗi, -1 = timeout)
    string StandardOutput,        // Luồng kết quả chuẩn (STDOUT), đã cắt tối đa 128 KB UTF-8
    string StandardError,         // Luồng báo lỗi chuẩn (STDERR), đã cắt tối đa 128 KB UTF-8
    bool IsOutputTruncated,       // Cờ báo output có bị cắt bớt do vượt quá 128 KB hay không
    bool TimedOut,                // Cờ báo lệnh bị ngắt do vượt quá TimeoutSeconds
    long DurationMs);             // Tổng thời gian thực thi (mili-giây)

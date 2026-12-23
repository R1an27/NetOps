using NetOps.Shared;

namespace NetOps.Desktop;

/// <summary>
/// [CK11] Cửa sổ quản trị máy chưa cài Agent thông qua SSH Agentless (bắt buộc xác minh Host Key SHA-256).
/// </summary>
public sealed class SshAgentlessForm : AntdUI.Window
{
    private readonly SshApiClient _sshClient;

    // Các ô nhập thông tin kết nối SSH
    private readonly AntdUI.Input txtHost;
    private readonly AntdUI.InputNumber nudPort;
    private readonly AntdUI.Input txtUsername;
    private readonly AntdUI.Input txtPassword;
    private readonly AntdUI.Button btnLoadKey;
    private readonly AntdUI.Input txtHostKeyFp;
    private readonly AntdUI.Button btnProbeHostKey;

    // Các ô nhập lệnh & xem kết quả
    private readonly AntdUI.Input txtCommand;
    private readonly AntdUI.InputNumber nudTimeout;
    private readonly AntdUI.Button btnRun;
    private readonly AntdUI.Input txtOutput;
    private readonly AntdUI.Label lblStatus;

    private string? _loadedPrivateKeyPem;          // Giữ nội dung file Private Key tạm trong RAM (xóa ngay khi đóng form)
    private CancellationTokenSource? _activeCts;   // Dùng để hủy request khi người dùng đóng cửa sổ

    public SshAgentlessForm(SshApiClient sshClient)
    {
        _sshClient = sshClient;

        Text = "NetOps — SSH Agentless (Host Key Verification)";
        Size = new Size(920, 680);
        MinimumSize = new Size(820, 600);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.FromArgb(243, 246, 250);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(18)
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 50F));   // Header
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 130F));  // Khung thông tin kết nối & Host Key
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 110F));  // Khung nhập lệnh & nút Chạy
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));   // Khung kết quả Terminal
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));   // Thanh trạng thái

        var header = new AntdUI.PageHeader
        {
            Dock = DockStyle.Fill,
            Text = "SSH Agentless",
            SubText = "Quản trị máy chưa cài Agent · Bắt buộc xác minh Host Key SHA-256 · Có CommandGuard & AuditLog",
            BackColor = Color.FromArgb(16, 28, 48),
            ForeColor = Color.White,
            ColorScheme = AntdUI.TAMode.Dark,
            ShowButton = true
        };

        // --- Khung 1: Thông tin kết nối + Host Key ---
        var connGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 3, Padding = new Padding(0, 8, 0, 4) };
        connGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38F));
        connGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100F));
        connGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32F));
        connGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30F));
        connGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));
        connGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));
        connGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));

        txtHost = new AntdUI.Input { Dock = DockStyle.Fill, PlaceholderText = "Host / IP máy đích (vd: 192.168.1.50)", Radius = 6 };
        nudPort = new AntdUI.InputNumber { Dock = DockStyle.Fill, Minimum = 1, Maximum = 65535, Value = 22, Radius = 6 };
        txtUsername = new AntdUI.Input { Dock = DockStyle.Fill, PlaceholderText = "Username (vd: ubuntu)", Radius = 6 };
        txtPassword = new AntdUI.Input { Dock = DockStyle.Fill, PlaceholderText = "Password (hoặc chọn file Key)", UseSystemPasswordChar = true, Radius = 6 };

        // Nút nạp file Private Key (.pem / id_ed25519) thay cho mật khẩu
        btnLoadKey = new AntdUI.Button { Dock = DockStyle.Fill, Text = "Chọn Private Key...", Radius = 6, Cursor = Cursors.Hand };
        btnLoadKey.Click += btnLoadKey_Click;

        // Ô chứa dấu vân tay SHA256:... đã được Admin xác minh
        txtHostKeyFp = new AntdUI.Input
        {
            Dock = DockStyle.Fill,
            PlaceholderText = "Expected Host Key (SHA256:...) — bấm nút bên phải để lấy & xác minh",
            Radius = 6
        };
        btnProbeHostKey = new AntdUI.Button
        {
            Dock = DockStyle.Fill,
            Text = "Lấy & Xác minh Host Key",
            Radius = 6,
            Type = AntdUI.TTypeMini.Warn,
            Cursor = Cursors.Hand
        };
        btnProbeHostKey.Click += async (_, _) => await ProbeHostKeyAsync();

        connGrid.Controls.Add(txtHost, 0, 0);
        connGrid.Controls.Add(nudPort, 1, 0);
        connGrid.Controls.Add(txtUsername, 2, 0);
        connGrid.Controls.Add(txtPassword, 3, 0);

        connGrid.Controls.Add(txtHostKeyFp, 0, 1);
        connGrid.SetColumnSpan(txtHostKeyFp, 3);
        connGrid.Controls.Add(btnProbeHostKey, 3, 1);

        var lblKeyHint = new AntdUI.Label
        {
            Dock = DockStyle.Fill,
            Text = "Mẹo bảo mật: Luôn đối chiếu SHA-256 Host Key với máy chủ thật (lệnh: ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub).",
            ForeColor = Color.FromArgb(100, 116, 139),
            Font = new Font("Segoe UI", 8.5F)
        };
        connGrid.Controls.Add(lblKeyHint, 0, 2);
        connGrid.SetColumnSpan(lblKeyHint, 3);
        connGrid.Controls.Add(btnLoadKey, 3, 2);

        // --- Khung 2: Nhập lệnh + Timeout + Nút chạy ---
        var cmdGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Padding = new Padding(0, 6, 0, 6) };
        cmdGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        cmdGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110F));
        cmdGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150F));
        cmdGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        txtCommand = new AntdUI.Input
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            Font = new Font("Consolas", 10F),
            PlaceholderText = "Nhập lệnh cần chạy qua SSH (vd: uname -a && uptime)...",
            Radius = 6
        };
        nudTimeout = new AntdUI.InputNumber
        {
            Dock = DockStyle.Top,
            Height = 38,
            Minimum = 1,
            Maximum = 300,
            Value = 30,
            SuffixText = "s",
            Radius = 6
        };
        btnRun = new AntdUI.Button
        {
            Dock = DockStyle.Top,
            Height = 38,
            Text = "Chạy lệnh SSH",
            Type = AntdUI.TTypeMini.Primary,
            Radius = 6,
            Cursor = Cursors.Hand
        };
        btnRun.Click += async (_, _) => await ExecuteSshCommandAsync();

        cmdGrid.Controls.Add(txtCommand, 0, 0);
        cmdGrid.Controls.Add(nudTimeout, 1, 0);
        cmdGrid.Controls.Add(btnRun, 2, 0);

        // --- Khung 3: Màn hình Terminal xem STDOUT / STDERR ---
        txtOutput = new AntdUI.Input
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            AutoScroll = true,
            ColorScheme = AntdUI.TAMode.Dark,
            BackColor = Color.FromArgb(11, 20, 35),
            ForeColor = Color.FromArgb(212, 226, 246),
            Font = new Font("Consolas", 10F),
            Radius = 8
        };

        lblStatus = new AntdUI.Label
        {
            Dock = DockStyle.Fill,
            Text = "Sẵn sàng. Bước 1: Nhập Host/Port và bấm 'Lấy & Xác minh Host Key'.",
            ForeColor = Color.FromArgb(71, 85, 105),
            Font = new Font("Segoe UI", 9F)
        };

        root.Controls.Add(header, 0, 0);
        root.Controls.Add(connGrid, 0, 1);
        root.Controls.Add(cmdGrid, 0, 2);
        root.Controls.Add(txtOutput, 0, 3);
        root.Controls.Add(lblStatus, 0, 4);
        Controls.Add(root);
    }

    // Chọn file Private Key từ máy quản trị viên (chỉ nạp vào RAM, không lưu ra cấu hình)
    private void btnLoadKey_Click(object? sender, EventArgs e)
    {
        using var ofd = new OpenFileDialog
        {
            Title = "Chọn file SSH Private Key",
            Filter = "SSH Private Keys (*.pem;*.key;id_*)|*.pem;*.key;id_*|All files (*.*)|*.*"
        };

        if (ofd.ShowDialog(this) == DialogResult.OK)
        {
            _loadedPrivateKeyPem = File.ReadAllText(ofd.FileName);
            btnLoadKey.Text = $"Key: {Path.GetFileName(ofd.FileName)}";
            SetStatus($"Đã nạp Private Key '{Path.GetFileName(ofd.FileName)}' vào bộ nhớ tạm.");
        }
    }

    // Bước 1: Gọi Server lấy Host Key SHA-256 và yêu cầu Admin xác nhận (TOFU)
    private async Task ProbeHostKeyAsync()
    {
        var host = txtHost.Text.Trim();
        var port = (int)nudPort.Value;
        if (string.IsNullOrWhiteSpace(host))
        {
            SetStatus("Vui lòng nhập Host/IP trước khi lấy Host Key.", error: true);
            return;
        }

        btnProbeHostKey.Loading = true;
        SetStatus($"Đang kết nối lấy Host Key SHA-256 từ {host}:{port}...");

        _activeCts?.Cancel();
        _activeCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        try
        {
            var res = await _sshClient.ProbeHostKeyAsync(host, port, _activeCts.Token);
            if (!res.IsSuccess || res.Data is null)
            {
                SetStatus(res.ErrorMessage ?? "Không lấy được Host Key.", error: true);
                return;
            }

            // Hiện hộp thoại bắt buộc con người xác nhận dấu vân tay khóa (chống MITM)
            var confirm = MessageBox.Show(
                this,
                $"Máy chủ: {res.Data.Host}:{res.Data.Port}\n" +
                $"Thuật toán: {res.Data.HostKeyAlgorithm}\n" +
                $"SHA-256 Fingerprint:\n{res.Data.FingerprintSha256}\n\n" +
                "Bạn có chắc chắn tin cậy Host Key này không?",
                "Xác minh SSH Host Key (TOFU)",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);

            if (confirm == DialogResult.Yes)
            {
                txtHostKeyFp.Text = res.Data.FingerprintSha256;
                SetStatus($"Đã xác nhận tin cậy Host Key của {host}:{port}. Bạn có thể chạy lệnh SSH.");
            }
            else
            {
                SetStatus("Bạn đã từ chối Host Key. Không cho phép kết nối SSH.", error: true);
            }
        }
        finally
        {
            btnProbeHostKey.Loading = false;
        }
    }

    // Bước 2: Gửi lệnh chạy qua SSH Agentless (kèm Host Key đã xác nhận)
    private async Task ExecuteSshCommandAsync()
    {
        if (string.IsNullOrWhiteSpace(txtHost.Text)
            || string.IsNullOrWhiteSpace(txtUsername.Text)
            || string.IsNullOrWhiteSpace(txtHostKeyFp.Text)
            || string.IsNullOrWhiteSpace(txtCommand.Text))
        {
            SetStatus("Vui lòng nhập đủ Host, Username, Host Key SHA-256 và Lệnh cần chạy.", error: true);
            return;
        }

        btnRun.Loading = true;
        btnRun.Enabled = false;
        txtOutput.Text = string.Empty;
        SetStatus("Đang thực thi lệnh qua SSH...");

        var timeout = (int)nudTimeout.Value;
        _activeCts?.Cancel();
        _activeCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeout + 15));

        try
        {
            var req = new SshExecuteCommandRequest(
                Host: txtHost.Text.Trim(),
                Port: (int)nudPort.Value,
                Username: txtUsername.Text.Trim(),
                Password: string.IsNullOrEmpty(txtPassword.Text) ? null : txtPassword.Text,
                PrivateKeyPem: _loadedPrivateKeyPem,
                PrivateKeyPassphrase: null,
                ExpectedHostKeyFingerprint: txtHostKeyFp.Text.Trim(),
                CommandText: txtCommand.Text,
                TimeoutSeconds: timeout);

            var res = await _sshClient.ExecuteCommandAsync(req, _activeCts.Token);
            if (!res.IsSuccess || res.Data is null)
            {
                txtOutput.Text = $"[ERROR] {res.ErrorMessage}";
                SetStatus(res.ErrorMessage ?? "Chạy lệnh SSH thất bại.", error: true);
                return;
            }

            // Hiển thị rõ STDOUT và STDERR riêng biệt trên khung Terminal
            var data = res.Data;
            var sb = new System.Text.StringBuilder();
            if (!string.IsNullOrEmpty(data.StandardOutput))
                sb.AppendLine(data.StandardOutput.TrimEnd());
            if (!string.IsNullOrEmpty(data.StandardError))
            {
                sb.AppendLine("--- STDERR ---");
                sb.AppendLine(data.StandardError.TrimEnd());
            }
            if (data.IsOutputTruncated)
                sb.AppendLine("[Lưu ý: Output đã được cắt ở giới hạn 128 KB UTF-8]");

            txtOutput.Text = sb.Length > 0 ? sb.ToString() : "(Lệnh hoàn tất, không có output trả về)";
            SetStatus(
                $"Hoàn tất ({data.CommandId}) · Exit {data.ExitCode} · {data.DurationMs} ms{(data.TimedOut ? " · TIMED OUT" : "")}",
                error: data.ExitCode != 0 || data.TimedOut);
        }
        finally
        {
            btnRun.Loading = false;
            btnRun.Enabled = true;
        }
    }

    private void SetStatus(string text, bool error = false)
    {
        lblStatus.Text = text;
        lblStatus.ForeColor = error ? Color.FromArgb(185, 28, 28) : Color.FromArgb(71, 85, 105);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        // Xóa sạch thông tin nhạy cảm khỏi bộ nhớ ngay khi đóng cửa sổ
        _loadedPrivateKeyPem = null;
        txtPassword.Text = string.Empty;
        _activeCts?.Cancel();
        _activeCts?.Dispose();
    }
}

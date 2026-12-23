namespace NetOps.Desktop;

partial class Form1
{
    private AntdUI.Button btnOpenSshAgentlessCk11 = null!;
    private SshApiClient? _sshApiClientCk11;

    // [CK11] Gọi hàm này trong constructor Form1() NGAY SAU InitializeOperationsCenterUi_Ck10();
    private void InitializeSshAgentlessUi_Ck11()
    {
        _sshApiClientCk11 = new SshApiClient(ServerBaseUrl, GetValidAccessTokenAsync);

        btnOpenSshAgentlessCk11 = new AntdUI.Button
        {
            Name = "btnOpenSshAgentlessCk11",
            Text = "SSH Agentless",
            Dock = DockStyle.Fill,
            Margin = new Padding(ScaleCk10(6), 0, 0, 0),
            Radius = 7,
            Cursor = Cursors.Hand,
            BorderWidth = 1F,
            DefaultBack = Color.FromArgb(241, 245, 249),
            DefaultBorderColor = Color.FromArgb(203, 213, 225),
            ForeColor = Color.FromArgb(15, 23, 42),
            BackHover = Color.FromArgb(226, 232, 240),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Enabled = false
        };
        btnOpenSshAgentlessCk11.Click += btnOpenSshAgentlessCk11_Click;

        // Gắn thêm 1 cột vào thanh barLayout nằm trong pnlOpsCenterBarCk10 (không sửa Form1.Designer.cs)
        if (pnlOpsCenterBarCk10.Controls.Count > 0 && pnlOpsCenterBarCk10.Controls[0] is TableLayoutPanel barLayout)
        {
            barLayout.ColumnCount = 5;
            barLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScaleFCk10(135F)));
            barLayout.Controls.Add(btnOpenSshAgentlessCk11, 4, 0);
        }
    }

    // [CK11] Gọi hàm này trong Form1 mỗi khi cập nhật trạng thái đăng nhập / Logout / hết phiên
    private void UpdateSshAgentlessButtonState_Ck11()
    {
        if (btnOpenSshAgentlessCk11 is null || btnOpenSshAgentlessCk11.IsDisposed)
            return;

        // Chỉ cho phép Admin / Operator mở SSH Agentless (Viewer tự động bị khóa nút)
        var perms = NetOpsRoleHelper.ResolvePermissions(_accessToken);
        btnOpenSshAgentlessCk11.Enabled = !string.IsNullOrWhiteSpace(_accessToken) && perms.CanRunCommands;
    }

    private void btnOpenSshAgentlessCk11_Click(object? sender, EventArgs e)
    {
        if (_sshApiClientCk11 is null)
            return;

        using var form = new SshAgentlessForm(_sshApiClientCk11);
        form.ShowDialog(this);
    }

    // [CK11] Giải phóng HttpClient bên trong SshApiClient khi đóng Form1
    private void DisposeSshAgentlessResources_Ck11()
    {
        _sshApiClientCk11?.Dispose();
        _sshApiClientCk11 = null;
    }
}

// === [CK12] START ===
// File: Form1.PasswordReset.cs
// Vai trò: Dựng nút "Quên MK?" trên thanh kết nối của Form1 và mở hộp thoại ForgotPasswordForm (CK12).
//          Hai hàm BuildForgotPasswordUrl_Ck12 và OpenForgotPasswordInBrowser_Ck12 được để dạng stub an toàn
//          để bạn tự nối logic theo hướng dẫn Bước 4 trong docs/huong-dan-ck12-quen-mat-khau-gmail-smtp-keycloak.md.

using System.Diagnostics;

namespace NetOps.Desktop;

partial class Form1
{
    // [CK12] Nút mở hộp thoại Quên mật khẩu trên connectionPanel và tooltip giải thích
    private AntdUI.Button btnForgotPasswordCk12 = null!; // [CK12]
    private ToolTip? _passwordResetTooltipCk12; // [CK12]

    // [CK12] Hàm hỗ trợ scale kích thước theo DPI màn hình (chuẩn 96 DPI)
    private int ScaleCk12(int px) => (int)Math.Round(px * (DeviceDpi / 96F)); // [CK12]
    private float ScaleFCk12(float px) => px * (DeviceDpi / 96F); // [CK12]

    // [CK12] Thêm nút "Quên MK?" vào cạnh nút Logout trên connectionLayout (không sửa Form1.Designer.cs)
    private void InitializePasswordResetUi_Ck12()
    {
        btnForgotPasswordCk12 = new AntdUI.Button
        {
            Name = "btnForgotPasswordCk12",
            Text = "Quên MK?",
            Radius = 7,
            Cursor = Cursors.Hand,
            Font = new Font("Segoe UI", 8.75F, FontStyle.Bold),
            BorderWidth = 1F,
            DefaultBack = Color.FromArgb(239, 246, 255),
            DefaultBorderColor = Color.FromArgb(191, 219, 254),
            ForeColor = Color.FromArgb(29, 78, 216),
            BackHover = Color.FromArgb(219, 234, 254),
            Dock = DockStyle.Fill,
            Margin = new Padding(ScaleCk12(6), 0, 0, 0),
            Enabled = true
        };
        btnForgotPasswordCk12.Click += btnForgotPasswordCk12_Click;

        _passwordResetTooltipCk12 = new ToolTip();
        _passwordResetTooltipCk12.SetToolTip(
            btnForgotPasswordCk12,
            "Khôi phục mật khẩu tài khoản NetOps qua email Keycloak (CK12)");

        connectionLayout.SuspendLayout();
        try
        {
            // [CK12] Scale đồng bộ độ rộng connectionPanel & cột Logout theo DPI để không bị cắt chữ api.r1antech.online / Connected
            headingLayout.ColumnStyles[1].Width = ScaleFCk12(540F);
            if (connectionLayout.ColumnStyles.Count > 2)
                connectionLayout.ColumnStyles[2].Width = ScaleFCk12(92F);
            connectionLayout.ColumnCount = 4;
            connectionLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScaleFCk12(104F)));
            connectionLayout.Controls.Add(btnForgotPasswordCk12, 3, 0);
            connectionLayout.SetRowSpan(btnForgotPasswordCk12, 2);
        }
        finally
        {
            connectionLayout.ResumeLayout(false);
        }

        UpdatePasswordResetButtonState_Ck12(); // [CK12] Đồng bộ trạng thái bật/tắt nút theo phiên đăng nhập
    }

    // [CK12] Vô hiệu hóa nút "Quên MK?" khi đã đăng nhập thành công; bật lại khi chưa đăng nhập / đã Logout / hết phiên
    private void UpdatePasswordResetButtonState_Ck12()
    {
        if (btnForgotPasswordCk12 is null || btnForgotPasswordCk12.IsDisposed)
            return;

        btnForgotPasswordCk12.Enabled = string.IsNullOrWhiteSpace(_accessToken);
    }

    // [CK12] Mở hộp thoại ForgotPasswordForm và điều hướng sang SignInAsync nếu người dùng chọn đăng nhập OIDC
    private async void btnForgotPasswordCk12_Click(object? sender, EventArgs e)
    {
        var isSignedIn = !string.IsNullOrWhiteSpace(_accessToken);
        using var dialog = new ForgotPasswordForm(KeycloakAuthority, KeycloakClientId, isSignedIn)
        {
            BuildResetUrlHandler = BuildForgotPasswordUrl_Ck12,
            OpenResetUrlHandler = OpenForgotPasswordInBrowser_Ck12
        };

        var result = dialog.ShowDialog(this);
        if (result == DialogResult.Retry
            && dialog.RequestedOidcSignIn
            && string.IsNullOrWhiteSpace(_accessToken))
        {
            await SignInAsync();
        }
    }

    // [CK12] Giải phóng ToolTip khi đóng Form1
    private void DisposePasswordResetResources_Ck12()
    {
        _passwordResetTooltipCk12?.Dispose();
        _passwordResetTooltipCk12 = null;
    }

    // === [CK12] START ===
    // Tạo URL dẫn thẳng tới luồng đặt lại mật khẩu của Keycloak 26 cho đúng client_id
    internal static string BuildForgotPasswordUrl_Ck12(string authority, string clientId)
    {
        if (string.IsNullOrWhiteSpace(authority) || string.IsNullOrWhiteSpace(clientId))
            return string.Empty;

        var normalizedAuthority = authority.Trim().TrimEnd('/');
        var encodedClientId = Uri.EscapeDataString(clientId.Trim());
        return $"{normalizedAuthority}/login-actions/reset-credentials?client_id={encodedClientId}";
    }

    // Kiểm tra URL http/https hợp lệ rồi mở bằng trình duyệt mặc định của Windows
    private void OpenForgotPasswordInBrowser_Ck12(string resetUrl)
    {
        if (!Uri.TryCreate(resetUrl, UriKind.Absolute, out var targetUri)
            || (targetUri.Scheme != Uri.UriSchemeHttp && targetUri.Scheme != Uri.UriSchemeHttps))
        {
            SetStatus("Đường dẫn khôi phục mật khẩu không hợp lệ.", true);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(targetUri.AbsoluteUri)
            {
                UseShellExecute = true
            });
            SetStatus("Đã mở trang Quên mật khẩu Keycloak trên trình duyệt.");
        }
        catch (Exception ex)
        {
            SetStatus($"Không thể mở trình duyệt cho trang Quên mật khẩu: {ex.Message}", true);
        }
    }
    // === [CK12] END ===
}
// === [CK12] END ===

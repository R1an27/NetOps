// === [CK12] START ===
// File: ForgotPasswordForm.cs
// Vai trò: Hộp thoại AntdUI hướng dẫn và hỗ trợ khôi phục mật khẩu qua Keycloak + Gmail SMTP (CK12).
//          Cho phép xem Authority hiện tại, kiểm tra URL khôi phục, copy link hoặc mở thẳng trình duyệt.

using System.ComponentModel; // [CK12]

namespace NetOps.Desktop;

/// <summary>
/// [CK12] Cửa sổ hỗ trợ Quên mật khẩu qua Keycloak (Gmail SMTP).
/// </summary>
public class ForgotPasswordForm : AntdUI.Window
{
    // [CK12] Thông tin ngữ cảnh được truyền từ Form1
    public string KeycloakAuthority { get; } // [CK12]
    public string ClientId { get; } // [CK12]
    public bool IsSignedIn { get; } // [CK12]

    // [CK12] Delegate nối sang logic ở Form1.PasswordReset.cs (Bước 4)
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] // [CK12]
    public Func<string, string, string>? BuildResetUrlHandler { get; set; } // [CK12]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] // [CK12]
    public Action<string>? OpenResetUrlHandler { get; set; } // [CK12]

    // [CK12] Cờ báo về Form1 nếu người dùng chọn mở lại luồng đăng nhập OIDC chuẩn
    public bool RequestedOidcSignIn { get; private set; } // [CK12]

    // [CK12] Các control giao diện AntdUI
    private AntdUI.PageHeader titleBar = null!; // [CK12]
    private AntdUI.Panel pnlAuthorityCardCk12 = null!; // [CK12]
    private AntdUI.Label lblAuthorityCaptionCk12 = null!; // [CK12]
    private AntdUI.Label lblAuthorityValueCk12 = null!; // [CK12]
    private AntdUI.Badge badgeSessionStateCk12 = null!; // [CK12]

    private AntdUI.Panel pnlStepsCardCk12 = null!; // [CK12]
    private AntdUI.Label lblStepsTitleCk12 = null!; // [CK12]
    private AntdUI.Label lblStep1Ck12 = null!; // [CK12]
    private AntdUI.Label lblStep2Ck12 = null!; // [CK12]
    private AntdUI.Label lblStep3Ck12 = null!; // [CK12]

    private AntdUI.Panel pnlUrlCardCk12 = null!; // [CK12]
    private AntdUI.Label lblResetUrlCaptionCk12 = null!; // [CK12]
    private AntdUI.Input txtResetUrlPreviewCk12 = null!; // [CK12]
    private AntdUI.Button btnCopyResetUrlCk12 = null!; // [CK12]

    private AntdUI.Label lblDialogStatusCk12 = null!; // [CK12]
    private TableLayoutPanel pnlFooterCk12 = null!; // [CK12]
    private AntdUI.Button btnCloseCk12 = null!; // [CK12]
    private AntdUI.Button btnOpenOidcSignInCk12 = null!; // [CK12]
    private AntdUI.Button btnOpenResetPageCk12 = null!; // [CK12]

    // [CK12] Đường dẫn đang hiển thị trên hộp thoại (rỗng nếu Bước 4 chưa được nối logic)
    private string _computedResetUrlCk12 = string.Empty; // [CK12]

    // [CK12] Hàm scale theo DPI màn hình (chuẩn 96 DPI) để không bị cắt chữ ở 125%/150%
    private int S(int px) => (int)Math.Round(px * (DeviceDpi / 96F)); // [CK12]
    private float SF(float px) => px * (DeviceDpi / 96F); // [CK12]

    // [CK12] Khởi tạo cửa sổ Quên mật khẩu
    public ForgotPasswordForm(string keycloakAuthority, string clientId, bool isSignedIn)
    {
        KeycloakAuthority = keycloakAuthority ?? string.Empty;
        ClientId = clientId ?? string.Empty;
        IsSignedIn = isSignedIn;

        InitializeFormProperties_Ck12();
        BuildLayout_Ck12();
        WireEvents_Ck12();
    }

    // [CK12] Cập nhật xem trước URL ngay khi form hiển thị (sau khi Form1 đã gán xong handler)
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        RefreshResetUrlPreview_Ck12();
    }

    // [CK12] Thiết lập thuộc tính cửa sổ nhất quán với Form1 & CommandOutputCompareForm
    private void InitializeFormProperties_Ck12()
    {
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoHandDpi = false;
        DisableTheme = true;
        FormBorderStyle = FormBorderStyle.None;
        Name = "ForgotPasswordForm";
        Text = "NetOps | Khôi phục mật khẩu";
        ClientSize = new Size(S(640), S(540));
        MinimumSize = new Size(S(580), S(500));
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        Font = new Font("Segoe UI", 9.5F);
        BackColor = Color.FromArgb(243, 246, 250);
        ForeColor = Color.FromArgb(21, 35, 57);
    }

    // [CK12] Dựng toàn bộ bố cục: TitleBar -> Thẻ Authority -> Thẻ 3 bước -> Preview URL -> Status -> Footer
    private void BuildLayout_Ck12()
    {
        var shellLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.FromArgb(243, 246, 250)
        };
        shellLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(54F)));
        shellLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        titleBar = new AntdUI.PageHeader
        {
            Name = "titleBar",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Text = "Khôi phục mật khẩu",
            SubText = "/  Keycloak · Gmail SMTP (CK12)",
            Font = new Font("Segoe UI", 13F, FontStyle.Bold),
            SubFont = new Font("Segoe UI", 9F),
            BackColor = Color.FromArgb(16, 28, 48),
            ForeColor = Color.FromArgb(241, 245, 249),
            ColorScheme = AntdUI.TAMode.Dark,
            ShowIcon = true,
            IconSvg = "<svg viewBox=\"0 0 24 24\" xmlns=\"http://www.w3.org/2000/svg\"><rect width=\"24\" height=\"24\" rx=\"6\" fill=\"#2563EB\"/><path d=\"M12 6a4 4 0 0 0-4 4v2H7a1 1 0 0 0-1 1v5a1 1 0 0 0 1 1h10a1 1 0 0 0 1-1v-5a1 1 0 0 0-1-1h-1v-2a4 4 0 0 0-4-4zm-2 4a2 2 0 1 1 4 0v2h-4v-2z\" fill=\"#FFFFFF\"/></svg>",
            IconRatio = 0.65F,
            ShowButton = true,
            UseForeColorDrawIcons = true,
            MinimizeBox = false,
            CloseSize = S(44),
            Padding = new Padding(S(20), 0, 0, 0)
        };

        var bodyLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Margin = new Padding(0),
            Padding = new Padding(S(20), S(16), S(20), S(16)),
            BackColor = Color.FromArgb(243, 246, 250)
        };
        bodyLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(94F)));  // [CK12] Thẻ Authority & Session
        bodyLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));      // [CK12] Thẻ 3 bước hướng dẫn
        bodyLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(92F)));  // [CK12] Thẻ Preview URL + Copy
        bodyLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(28F)));  // [CK12] Dòng trạng thái
        bodyLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(44F)));  // [CK12] Thanh nút hành động

        bodyLayout.Controls.Add(BuildAuthorityCard_Ck12(), 0, 0);
        bodyLayout.Controls.Add(BuildStepsCard_Ck12(), 0, 1);
        bodyLayout.Controls.Add(BuildUrlPreviewCard_Ck12(), 0, 2);
        bodyLayout.Controls.Add(BuildStatusLabel_Ck12(), 0, 3);
        bodyLayout.Controls.Add(BuildFooterBar_Ck12(), 0, 4);

        shellLayout.Controls.Add(titleBar, 0, 0);
        shellLayout.Controls.Add(bodyLayout, 0, 1);
        Controls.Add(shellLayout);
    }

    // [CK12] Thẻ hiển thị địa chỉ Keycloak Realm & trạng thái phiên hiện tại
    private Control BuildAuthorityCard_Ck12()
    {
        pnlAuthorityCardCk12 = new AntdUI.Panel
        {
            Name = "pnlAuthorityCardCk12",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, S(10)),
            Padding = new Padding(S(14), S(10), S(14), S(10)),
            Back = Color.White,
            Radius = 10,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(220, 228, 238)
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(18F)));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(24F)));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        lblAuthorityCaptionCk12 = new AntdUI.Label
        {
            Name = "lblAuthorityCaptionCk12",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Text = "KEYCLOAK AUTHORITY (REALM NETOPS)",
            Font = new Font("Segoe UI", 8F, FontStyle.Bold),
            ForeColor = Color.FromArgb(100, 116, 139),
            TextMultiLine = false
        };

        lblAuthorityValueCk12 = new AntdUI.Label
        {
            Name = "lblAuthorityValueCk12",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Text = string.IsNullOrWhiteSpace(KeycloakAuthority) ? "(Chưa cấu hình Authority)" : KeycloakAuthority,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(21, 35, 57),
            TextMultiLine = false,
            AutoEllipsis = true,
            ShowTooltip = true
        };

        badgeSessionStateCk12 = new AntdUI.Badge
        {
            Name = "badgeSessionStateCk12",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 8.75F),
            Gap = 6,
            DotRatio = 0.25F,
            State = IsSignedIn ? AntdUI.TState.Warn : AntdUI.TState.Default,
            ForeColor = IsSignedIn ? Color.FromArgb(180, 83, 9) : Color.FromArgb(71, 85, 105),
            Text = IsSignedIn
                ? "Đang đăng nhập — hãy bấm Logout nếu muốn thử đăng nhập lại bằng mật khẩu mới"
                : "Chưa đăng nhập — sẵn sàng đặt lại mật khẩu qua email Keycloak"
        };

        layout.Controls.Add(lblAuthorityCaptionCk12, 0, 0);
        layout.Controls.Add(lblAuthorityValueCk12, 0, 1);
        layout.Controls.Add(badgeSessionStateCk12, 0, 2);
        pnlAuthorityCardCk12.Controls.Add(layout);
        return pnlAuthorityCardCk12;
    }

    // [CK12] Thẻ hướng dẫn nhanh 3 bước cho người dùng cuối
    private Control BuildStepsCard_Ck12()
    {
        pnlStepsCardCk12 = new AntdUI.Panel
        {
            Name = "pnlStepsCardCk12",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, S(10)),
            Padding = new Padding(S(14), S(12), S(14), S(10)),
            Back = Color.White,
            Radius = 10,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(220, 228, 238)
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(28F)));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 33.33F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 33.33F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 33.34F));

        lblStepsTitleCk12 = new AntdUI.Label
        {
            Name = "lblStepsTitleCk12",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Text = "Quy trình đặt lại mật khẩu qua Gmail SMTP",
            Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(21, 35, 57),
            TextMultiLine = false,
            PrefixSvg = "<svg viewBox=\"0 0 24 24\" xmlns=\"http://www.w3.org/2000/svg\"><path fill-rule=\"evenodd\" d=\"M4 4h16a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2zm0 3.2V18h16V7.2l-8 5-8-5zm8 3L19.2 6H4.8L12 10.2z\"/></svg>",
            PrefixColor = Color.FromArgb(37, 99, 235),
            IconGap = 8
        };

        lblStep1Ck12 = CreateStepLabel_Ck12(
            "lblStep1Ck12",
            "1. Bấm \"Mở trang Quên mật khẩu\" bên dưới (hoặc bấm \"Forgot Password?\" ngay trên trang đăng nhập Keycloak).");
        lblStep2Ck12 = CreateStepLabel_Ck12(
            "lblStep2Ck12",
            "2. Nhập Username hoặc Email đã đăng ký → mở hộp thư Gmail để bấm liên kết đặt lại (có hiệu lực 5 phút).");
        lblStep3Ck12 = CreateStepLabel_Ck12(
            "lblStep3Ck12",
            "3. Tạo mật khẩu mới trên trình duyệt → quay lại NetOps Desktop và bấm \"Sign In\" / \"Connect\".");

        layout.Controls.Add(lblStepsTitleCk12, 0, 0);
        layout.Controls.Add(lblStep1Ck12, 0, 1);
        layout.Controls.Add(lblStep2Ck12, 0, 2);
        layout.Controls.Add(lblStep3Ck12, 0, 3);
        pnlStepsCardCk12.Controls.Add(layout);
        return pnlStepsCardCk12;
    }

    // [CK12] Helper tạo nhãn mô tả từng bước hỗ trợ xuống dòng đầy đủ
    private AntdUI.Label CreateStepLabel_Ck12(string name, string text)
    {
        return new AntdUI.Label
        {
            Name = name,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, S(2), 0, S(2)),
            Text = text,
            Font = new Font("Segoe UI", 9.25F),
            ForeColor = Color.FromArgb(51, 65, 85),
            TextMultiLine = true,
            TextAlign = ContentAlignment.MiddleLeft
        };
    }

    // [CK12] Thẻ xem trước URL reset-credentials và nút Copy link
    private Control BuildUrlPreviewCard_Ck12()
    {
        pnlUrlCardCk12 = new AntdUI.Panel
        {
            Name = "pnlUrlCardCk12",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, S(8)),
            Padding = new Padding(S(14), S(10), S(14), S(10)),
            Back = Color.White,
            Radius = 10,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(220, 228, 238)
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(106F)));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(20F)));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        lblResetUrlCaptionCk12 = new AntdUI.Label
        {
            Name = "lblResetUrlCaptionCk12",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Text = "ĐƯỜNG DẪN KHÔI PHỤC KEYCLOAK (PREVIEW)",
            Font = new Font("Segoe UI", 8F, FontStyle.Bold),
            ForeColor = Color.FromArgb(100, 116, 139),
            TextMultiLine = false
        };

        txtResetUrlPreviewCk12 = new AntdUI.Input
        {
            Name = "txtResetUrlPreviewCk12",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, S(2), S(8), 0),
            ReadOnly = true,
            Radius = 7,
            Font = new Font("Consolas", 9F),
            BorderColor = Color.FromArgb(207, 216, 229),
            BackColor = Color.FromArgb(248, 250, 252),
            PlaceholderText = "Chưa nối logic tạo URL — hoàn thiện ở Bước 4 (Form1.PasswordReset.cs)"
        };

        btnCopyResetUrlCk12 = new AntdUI.Button
        {
            Name = "btnCopyResetUrlCk12",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, S(2), 0, 0),
            Text = "Copy link",
            Radius = 7,
            Cursor = Cursors.Hand,
            Font = new Font("Segoe UI", 9F),
            BorderWidth = 1F,
            DefaultBack = Color.FromArgb(248, 250, 252),
            DefaultBorderColor = Color.FromArgb(207, 216, 229),
            ForeColor = Color.FromArgb(51, 65, 85),
            BackHover = Color.FromArgb(239, 244, 252)
        };

        layout.Controls.Add(lblResetUrlCaptionCk12, 0, 0);
        layout.SetColumnSpan(lblResetUrlCaptionCk12, 2);
        layout.Controls.Add(txtResetUrlPreviewCk12, 0, 1);
        layout.Controls.Add(btnCopyResetUrlCk12, 1, 1);
        pnlUrlCardCk12.Controls.Add(layout);
        return pnlUrlCardCk12;
    }

    // [CK12] Thanh trạng thái báo phản hồi thao tác hoặc nhắc TODO Bước 4
    private Control BuildStatusLabel_Ck12()
    {
        lblDialogStatusCk12 = new AntdUI.Label
        {
            Name = "lblDialogStatusCk12",
            Dock = DockStyle.Fill,
            Margin = new Padding(S(2), 0, S(2), S(4)),
            Text = "Sẵn sàng. Kiểm tra cấu hình Keycloak SMTP trước khi thử đặt lại mật khẩu.",
            Font = new Font("Segoe UI", 8.75F),
            ForeColor = Color.FromArgb(97, 115, 139),
            TextMultiLine = false,
            AutoEllipsis = true,
            ShowTooltip = true
        };
        return lblDialogStatusCk12;
    }

    // [CK12] Hàng nút hành động cuối hộp thoại
    private Control BuildFooterBar_Ck12()
    {
        pnlFooterCk12 = new TableLayoutPanel
        {
            Name = "pnlFooterCk12",
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
            Margin = new Padding(0),
            BackColor = Color.FromArgb(243, 246, 250)
        };
        pnlFooterCk12.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        pnlFooterCk12.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(92F)));
        pnlFooterCk12.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(162F)));
        pnlFooterCk12.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(186F)));
        pnlFooterCk12.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        btnCloseCk12 = new AntdUI.Button
        {
            Name = "btnCloseCk12",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, S(8), 0),
            Text = "Đóng",
            Radius = 7,
            Cursor = Cursors.Hand,
            Font = new Font("Segoe UI", 9F),
            BorderWidth = 1F,
            DefaultBack = Color.White,
            DefaultBorderColor = Color.FromArgb(207, 216, 229),
            ForeColor = Color.FromArgb(51, 65, 85),
            BackHover = Color.FromArgb(248, 250, 252)
        };

        btnOpenOidcSignInCk12 = new AntdUI.Button
        {
            Name = "btnOpenOidcSignInCk12",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, S(8), 0),
            Text = "Mở đăng nhập OIDC",
            Radius = 7,
            Cursor = Cursors.Hand,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            BorderWidth = 1F,
            DefaultBack = Color.FromArgb(239, 246, 255),
            DefaultBorderColor = Color.FromArgb(191, 219, 254),
            ForeColor = Color.FromArgb(29, 78, 216),
            BackHover = Color.FromArgb(219, 234, 254),
            Enabled = !IsSignedIn
        };

        btnOpenResetPageCk12 = new AntdUI.Button
        {
            Name = "btnOpenResetPageCk12",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Text = "Mở trang Quên mật khẩu",
            Type = AntdUI.TTypeMini.Primary,
            Radius = 7,
            Cursor = Cursors.Hand,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold)
        };

        pnlFooterCk12.Controls.Add(btnCloseCk12, 1, 0);
        pnlFooterCk12.Controls.Add(btnOpenOidcSignInCk12, 2, 0);
        pnlFooterCk12.Controls.Add(btnOpenResetPageCk12, 3, 0);
        return pnlFooterCk12;
    }

    // [CK12] Gắn sự kiện cho các nút trên hộp thoại
    private void WireEvents_Ck12()
    {
        btnCloseCk12.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        btnOpenOidcSignInCk12.Click += (_, _) =>
        {
            RequestedOidcSignIn = true;
            DialogResult = DialogResult.Retry;
            Close();
        };

        btnCopyResetUrlCk12.Click += (_, _) => CopyResetUrlToClipboard_Ck12();
        btnOpenResetPageCk12.Click += (_, _) => ExecuteOpenResetPage_Ck12();
    }

    // [CK12] Gọi BuildResetUrlHandler để hiển thị URL lên ô preview (an toàn nếu còn là stub rỗng)
    private void RefreshResetUrlPreview_Ck12()
    {
        try
        {
            _computedResetUrlCk12 = BuildResetUrlHandler?.Invoke(KeycloakAuthority, ClientId)?.Trim() ?? string.Empty;
        }
        catch (Exception ex)
        {
            _computedResetUrlCk12 = string.Empty;
            SetDialogStatus_Ck12($"Không tạo được URL khôi phục: {ex.Message}", isError: true);
            return;
        }

        if (string.IsNullOrWhiteSpace(_computedResetUrlCk12))
        {
            txtResetUrlPreviewCk12.Text = string.Empty;
            SetDialogStatus_Ck12("Lưu ý: Hàm BuildForgotPasswordUrl_Ck12 đang là stub — nối logic ở Bước 4 để bật link trực tiếp.");
        }
        else
        {
            txtResetUrlPreviewCk12.Text = _computedResetUrlCk12;
            SetDialogStatus_Ck12("Đã sẵn sàng URL khôi phục mật khẩu Keycloak.");
        }
    }

    // [CK12] Sao chép URL khôi phục vào Clipboard một cách an toàn
    private void CopyResetUrlToClipboard_Ck12()
    {
        RefreshResetUrlPreview_Ck12();
        if (string.IsNullOrWhiteSpace(_computedResetUrlCk12))
        {
            SetDialogStatus_Ck12("Chưa có URL để sao chép — hãy hoàn thiện BuildForgotPasswordUrl_Ck12 ở Bước 4.", isError: true);
            return;
        }

        try
        {
            Clipboard.SetText(_computedResetUrlCk12);
            SetDialogStatus_Ck12("Đã sao chép đường dẫn khôi phục mật khẩu vào Clipboard.");
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            SetDialogStatus_Ck12("Clipboard đang bận, vui lòng bấm Copy link lại.", isError: true);
        }
    }

    // [CK12] Gọi handler mở trình duyệt hoặc báo hướng dẫn nếu người dùng chưa làm Bước 4
    private void ExecuteOpenResetPage_Ck12()
    {
        RefreshResetUrlPreview_Ck12();
        if (string.IsNullOrWhiteSpace(_computedResetUrlCk12))
        {
            SetDialogStatus_Ck12("Chưa tạo được URL — hoàn thiện Bước 4 trong Form1.PasswordReset.cs hoặc bấm 'Mở đăng nhập OIDC'.", isError: true);
            return;
        }

        try
        {
            if (OpenResetUrlHandler is null)
            {
                SetDialogStatus_Ck12("Chưa gắn OpenResetUrlHandler — kiểm tra Form1.PasswordReset.cs.", isError: true);
                return;
            }

            OpenResetUrlHandler(_computedResetUrlCk12);
            SetDialogStatus_Ck12("Đã gửi yêu cầu mở trang Quên mật khẩu trên trình duyệt.");
        }
        catch (Exception ex)
        {
            SetDialogStatus_Ck12($"Không mở được trình duyệt: {ex.Message}", isError: true);
        }
    }

    // [CK12] Cập nhật thông báo trạng thái cuối hộp thoại
    private void SetDialogStatus_Ck12(string message, bool isError = false)
    {
        lblDialogStatusCk12.Text = message;
        lblDialogStatusCk12.ForeColor = isError
            ? Color.FromArgb(185, 28, 28)
            : Color.FromArgb(97, 115, 139);
    }
}
// === [CK12] END ===

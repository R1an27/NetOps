// === [CK10] START ===
// File: Form1.OperationsCenter.cs
// Vai trò: Dựng thanh truy cập nhanh "Trung tâm điều khiển (CK10)" trên Form1 (không sửa Form1.Designer.cs),
//          quản lý vòng đời cửa sổ modeless OperationsCenterForm và giữ 2 hàm stub "// TODO [CK10]" cho Role + SignalR.
using Microsoft.AspNetCore.SignalR.Client;
using NetOps.Shared; // [CK10]
namespace NetOps.Desktop;

partial class Form1
{
    // [CK10] Thanh điều khiển trên Form1 (đặt vào Row 1 của contentLayout)
    private AntdUI.Panel pnlOpsCenterBarCk10 = null!; // [CK10]
    private AntdUI.Label lblOpsBarTitleCk10 = null!; // [CK10]
    private AntdUI.Badge badgeAlertCounterCk10 = null!; // [CK10]
    private AntdUI.Badge badgeCurrentRoleCk10 = null!; // [CK10]
    private AntdUI.Button btnOpenOpsCenterCk10 = null!; // [CK10]

    // [CK10] Tham chiếu cửa sổ modeless đang mở để nhận SignalR AlertNotification đồng bộ
    private OperationsCenterForm? _opsCenterFormCk10; // [CK10]
    private int _unreadAlertCountCk10; // [CK10]

    // [CK10] Hàm hỗ trợ scale kích thước theo DPI màn hình (chuẩn 96 DPI)
    private int ScaleCk10(int px) => (int)Math.Round(px * (DeviceDpi / 96F)); // [CK10]
    private float ScaleFCk10(float px) => px * (DeviceDpi / 96F); // [CK10]

    // [CK10] Dựng thanh Operations Center bar giữa headingLayout và bodyLayout (không chạm Form1.Designer.cs)
    private void InitializeOperationsCenterUi_Ck10()
    {
        pnlOpsCenterBarCk10 = new AntdUI.Panel
        {
            Name = "pnlOpsCenterBarCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, ScaleCk10(8), 0, ScaleCk10(6)),
            Padding = new Padding(ScaleCk10(14), ScaleCk10(5), ScaleCk10(10), ScaleCk10(5)),
            Back = Color.White,
            Radius = 9,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(220, 228, 238)
        };

        var barLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        barLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        barLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScaleFCk10(155F)));
        barLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScaleFCk10(175F)));
        barLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScaleFCk10(265F)));
        barLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        lblOpsBarTitleCk10 = new AntdUI.Label
        {
            Name = "lblOpsBarTitleCk10",
            Text = "TRUNG TÂM ĐIỀU KHIỂN (CK10) · Cảnh báo · Duyệt dọn Disk · Logs (Đợt 2)",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            ForeColor = Color.FromArgb(51, 65, 85),
            TextMultiLine = false,
            AutoEllipsis = true
        };

        badgeAlertCounterCk10 = new AntdUI.Badge
        {
            Name = "badgeAlertCounterCk10",
            Text = "0 cảnh báo mới",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 8.75F, FontStyle.Bold),
            ForeColor = Color.FromArgb(100, 116, 139),
            State = AntdUI.TState.Default,
            Gap = 5,
            DotRatio = 0.25F
        };

        badgeCurrentRoleCk10 = new AntdUI.Badge
        {
            Name = "badgeCurrentRoleCk10",
            Text = "Role: Chưa xác định",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 8.75F, FontStyle.Bold),
            ForeColor = Color.FromArgb(100, 116, 139),
            State = AntdUI.TState.Default,
            Gap = 5,
            DotRatio = 0.25F
        };

        btnOpenOpsCenterCk10 = new AntdUI.Button
        {
            Name = "btnOpenOpsCenterCk10",
            Text = "Mở Trung tâm Điều khiển",
            Dock = DockStyle.Fill,
            Margin = new Padding(ScaleCk10(6), 0, 0, 0),
            Radius = 7,
            Cursor = Cursors.Hand,
            Type = AntdUI.TTypeMini.Primary,
            BackColor = Color.FromArgb(37, 99, 235),
            BackHover = Color.FromArgb(29, 78, 216),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Enabled = false,
            AccessibleName = "Open Alerts, Disk Cleanup and Logs Operations Center"
        };
        btnOpenOpsCenterCk10.Click += btnOpenOpsCenterCk10_Click;

        barLayout.Controls.Add(lblOpsBarTitleCk10, 0, 0);
        barLayout.Controls.Add(badgeAlertCounterCk10, 1, 0);
        barLayout.Controls.Add(badgeCurrentRoleCk10, 2, 0);
        barLayout.Controls.Add(btnOpenOpsCenterCk10, 3, 0);
        pnlOpsCenterBarCk10.Controls.Add(barLayout);

        contentLayout.SuspendLayout();
        try
        {
            contentLayout.RowStyles[1].Height = ScaleFCk10(52F);
            contentLayout.Controls.Add(pnlOpsCenterBarCk10, 0, 1);
        }
        finally
        {
            contentLayout.ResumeLayout(false);
        }

        UpdateOperationsCenterConnectionState_Ck10(false);
    }

    // [CK10] Đồng bộ trạng thái bật/tắt nút mở Trung tâm điều khiển theo kết nối SignalR
    private void UpdateOperationsCenterConnectionState_Ck10(bool connected)
    {
        if (btnOpenOpsCenterCk10 is not null && !btnOpenOpsCenterCk10.IsDisposed)
            btnOpenOpsCenterCk10.Enabled = connected;

        if (!connected)
        {
            UpdateUnreadAlertBadge_Ck10(0);

            if (string.IsNullOrWhiteSpace(_accessToken)
                && _opsCenterFormCk10 is not null
                && !_opsCenterFormCk10.IsDisposed)
            {
                _opsCenterFormCk10.Close();
            }
        }
    }

    // [CK10] Cập nhật badge số cảnh báo realtime chưa đọc trên Form1
    private void UpdateUnreadAlertBadge_Ck10(int unreadCount)
    {
        _unreadAlertCountCk10 = Math.Max(0, unreadCount);
        if (badgeAlertCounterCk10 is not null && !badgeAlertCounterCk10.IsDisposed)
        {
            badgeAlertCounterCk10.Text = _unreadAlertCountCk10 == 0
                ? "0 cảnh báo mới"
                : $"{_unreadAlertCountCk10} cảnh báo mới";
            badgeAlertCounterCk10.State = _unreadAlertCountCk10 > 0
                ? AntdUI.TState.Error
                : AntdUI.TState.Default;
        }
    }

    // [CK10] Mở hoặc đưa cửa sổ OperationsCenterForm lên trước (modeless để giữ luồng SignalR realtime)
    private void btnOpenOpsCenterCk10_Click(object? sender, EventArgs e)
    {
        UpdateUnreadAlertBadge_Ck10(0);

        if (_opsCenterFormCk10 is null || _opsCenterFormCk10.IsDisposed)
        {
            _opsCenterFormCk10 = new OperationsCenterForm(
                _hubConnection,
                GetValidAccessTokenAsync,
                () => _accessToken,
                () => _agents,
                ServerBaseUrl);
            _opsCenterFormCk10.FormClosed += (_, _) => _opsCenterFormCk10 = null;
            _opsCenterFormCk10.Show(this);
            return;
        }

        if (_opsCenterFormCk10.WindowState == FormWindowState.Minimized)
            _opsCenterFormCk10.WindowState = FormWindowState.Normal;

        _opsCenterFormCk10.Activate();
    }

    // [CK10] Đóng cửa sổ con khi tắt Form1
    private void DisposeOperationsCenterResources_Ck10()
    {
        if (_opsCenterFormCk10 is not null && !_opsCenterFormCk10.IsDisposed)
        {
            _opsCenterFormCk10.Close();
            _opsCenterFormCk10.Dispose();
        }
        _opsCenterFormCk10 = null;
    }

    // [CK10] Bước 1: Đọc Role từ _accessToken bằng NetOpsRoleHelper và cập nhật badge + cửa sổ con
    private void RefreshUserRoleUi_Ck10()
    {
        var perm = NetOpsRoleHelper.ResolvePermissions(_accessToken);

        if (badgeCurrentRoleCk10 is not null && !badgeCurrentRoleCk10.IsDisposed)
        {
            badgeCurrentRoleCk10.Text = $"Role: {perm.DisplayRoleName}";
            badgeCurrentRoleCk10.State = perm.IsAdmin
                ? AntdUI.TState.Success
                : perm.CanRunCommands
                    ? AntdUI.TState.Processing
                    : perm.CanReadMetrics
                        ? AntdUI.TState.Warn
                        : AntdUI.TState.Default;
        }

        _opsCenterFormCk10?.ApplyRolePermissions_Ck10();
    }

    // [CK10] Bước 3: Đăng ký nhận thông báo cảnh báo realtime từ group netops-alerts
    private void RegisterAlertSignalR_Ck10()
    {
        _hubConnection.On<AlertNotificationDto>("AlertNotification", ReceiveAlertNotificationAsync_Ck10);
    }

    // [CK10] Đẩy sự kiện SignalR từ luồng nền về UI thread an toàn qua RunOnUiAsync
    private Task ReceiveAlertNotificationAsync_Ck10(AlertNotificationDto notification)
    {
        return RunOnUiAsync(() =>
        {
            if (_opsCenterFormCk10 is { IsDisposed: false })
            {
                _opsCenterFormCk10.HandleRealtimeAlertNotification_Ck10(notification);
            }
            else if (string.Equals(notification.EventType, "Fired", StringComparison.OrdinalIgnoreCase))
            {
                UpdateUnreadAlertBadge_Ck10(_unreadAlertCountCk10 + 1);
            }

            var alert = notification.Alert;
            SetStatus(
                $"[{notification.EventType}] {alert.RuleName ?? alert.MetricType} trên {alert.AgentId}: {alert.Summary}",
                string.Equals(notification.EventType, "Fired", StringComparison.OrdinalIgnoreCase));
        });
    }
}
// === [CK10] END ===

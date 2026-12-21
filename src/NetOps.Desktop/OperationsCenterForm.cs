    // === [CK10] START ===
// File: OperationsCenterForm.cs
// Vai trò: Trung tâm điều khiển Cảnh báo (CK06), Duyệt dọn Disk HITL (CK08/CK07) và Logs & SSH (CK09).
// Lưu ý: File này đã dựng sẵn toàn bộ giao diện (UI) bằng AntdUI đồng bộ DPI + các hàm stub đánh dấu "// TODO [CK10]"
//        để bạn tự nối từng bước logic (Phân quyền Role JWT, REST API Client, SignalR realtime, thao tác HITL).

using System.ComponentModel;
using Microsoft.AspNetCore.SignalR.Client;
using NetOps.Shared;

namespace NetOps.Desktop;

/// <summary>
/// [CK10] 3 phân hệ điều hướng trong Trung tâm điều khiển (Alerts, DiskCleanup & Logs/SSH).
/// </summary>
public enum OperationsSectionCk10
{
    Alerts,
    DiskCleanup,
    Logs
}

/// <summary>
/// [CK10] Cửa sổ Trung tâm điều khiển Cảnh báo, Duyệt dọn Disk & Logs/SSH.
/// </summary>
public partial class OperationsCenterForm : AntdUI.Window
{
    // [CK10] Ngữ cảnh được truyền từ Form1 (nullable để có thể mở kiểm tra UI độc lập)
    private readonly HubConnection? _hubConnectionCk10; // [CK10]
    private readonly Func<CancellationToken, Task<string?>>? _getValidTokenAsyncCk10; // [CK10]
    private readonly Func<string?>? _getCurrentAccessTokenCk10; // [CK10]
    private readonly Func<IReadOnlyList<AgentSummary>>? _getKnownAgentsCk10; // [CK10]
    private readonly string? _serverBaseUrlCk10; // [CK10]

    // [CK10] Biến trạng thái UI (sẽ dùng khi nối logic ở Bước 1-4)
    private OperationsSectionCk10 _activeSectionCk10 = OperationsSectionCk10.Alerts; // [CK10]
    private AlertEventDto? _selectedAlertCk10; // [CK10]
    private DiskCleanupProposalDto? _selectedProposalCk10; // [CK10]
    private int _alertsCurrentPageCk10 = 1; // [CK10]
    private int _alertsTotalPagesCk10 = 1; // [CK10]
    private int _unreadRealtimeAlertsCk10; // [CK10]
    private bool _canRunOperationsCk10; // [CK10]
    private const int AlertsPageSizeCk10 = 20; // [CK10]

    // [CK10] Bộ gọi REST API, CancellationToken và cache dữ liệu cho Bước 2-4
    private OperationsCenterApiClient? _apiClientCk10; // [CK10]
    private CancellationTokenSource? _alertsLoadCtsCk10; // [CK10]
    private CancellationTokenSource? _diskLoadCtsCk10; // [CK10]
    private List<AlertEventDto> _alertEventsCk10 = new(); // [CK10]
    private List<AlertRuleInfoDto> _alertRulesCk10 = new(); // [CK10]
    private List<DiskCleanupProposalDto> _diskProposalsCk10 = new(); // [CK10]
    private bool _acknowledgingAlertCk10; // [CK10]
    private bool _diskActionRunningCk10; // [CK10]
    private int? _totalFiringAlertsCk10; // [CK10]
    private int? _totalAckAlertsCk10; // [CK10]
    private bool _suppressDiskFilterReloadCk10; // [CK10]
    private List<AgentSummary> _dryRunAgentsCk10 = new(); // [CK10]
    private readonly Dictionary<Guid, string> _proposalSummaryCacheCk10 = new(); // [CK10]
    private readonly Dictionary<Guid, HashSet<string>> _proposalApprovedTargetsCacheCk10 = new(); // [CK10]

    // [CK10] Header & khung điều hướng chính (Sidebar trái + Nội dung phải + Footer)
    private AntdUI.PageHeader titleBarCk10 = null!; // [CK10]
    private AntdUI.Panel pnlNavSidebarCk10 = null!; // [CK10]
    private AntdUI.Label lblNavHeadingCk10 = null!; // [CK10]
    private AntdUI.Button btnNavAlertsCk10 = null!; // [CK10]
    private AntdUI.Badge badgeNavAlertDotCk10 = null!; // [CK10]
    private AntdUI.Button btnNavDiskCleanupCk10 = null!; // [CK10]
    private AntdUI.Button btnNavLogsCk10 = null!; // [CK10]
    private AntdUI.Panel pnlRoleCardCk10 = null!; // [CK10]
    private AntdUI.Label lblSidebarRoleTitleCk10 = null!; // [CK10]
    private AntdUI.Badge badgeSidebarRoleCk10 = null!; // [CK10]
    private AntdUI.Label lblSidebarRoleDescCk10 = null!; // [CK10]
    private Panel pnlSectionHostCk10 = null!; // [CK10]

    // [CK10] Màn hình 1: Quản lý Cảnh báo (Alerts - nối CK06)
    private Panel pnlAlertsSectionCk10 = null!; // [CK10]
    private AntdUI.Panel pnlAlertsBannerCk10 = null!; // [CK10]
    private AntdUI.Badge badgeAlertsRealtimeCk10 = null!; // [CK10]
    private AntdUI.Label lblAlertsRoleHintCk10 = null!; // [CK10]
    private TableLayoutPanel pnlAlertsKpiRowCk10 = null!; // [CK10]
    private AntdUI.Label lblKpiFiringCountCk10 = null!; // [CK10]
    private AntdUI.Label lblKpiAckCountCk10 = null!; // [CK10]
    private AntdUI.Label lblKpiRulesCountCk10 = null!; // [CK10]
    private AntdUI.Panel pnlAlertsFilterCk10 = null!; // [CK10]
    private AntdUI.Input txtAlertAgentFilterCk10 = null!; // [CK10]
    private AntdUI.Select selAlertStatusFilterCk10 = null!; // [CK10]
    private AntdUI.Select selAlertSeverityFilterCk10 = null!; // [CK10]
    private AntdUI.Select selAlertMetricFilterCk10 = null!; // [CK10]
    private AntdUI.Button btnRefreshAlertsCk10 = null!; // [CK10]
    private AntdUI.Panel pnlAlertEventsCardCk10 = null!; // [CK10]
    private AntdUI.Label lblAlertEventsSummaryCk10 = null!; // [CK10]
    private AntdUI.Button btnAcknowledgeAlertCk10 = null!; // [CK10]
    private AntdUI.Button btnAlertsPrevPageCk10 = null!; // [CK10]
    private AntdUI.Label lblAlertsPageInfoCk10 = null!; // [CK10]
    private AntdUI.Button btnAlertsNextPageCk10 = null!; // [CK10]
    private AntdUI.Table tblAlertEventsCk10 = null!; // [CK10]
    private TableLayoutPanel pnlAlertBottomGridCk10 = null!; // [CK10]
    private AntdUI.Panel pnlAlertDetailCardCk10 = null!; // [CK10]
    private AntdUI.Label lblAlertDetailTitleCk10 = null!; // [CK10]
    private TextBox txtAlertDetailCk10 = null!; // [CK10]
    private AntdUI.Panel pnlAlertRulesCardCk10 = null!; // [CK10]
    private AntdUI.Label lblAlertRulesSummaryCk10 = null!; // [CK10]
    private AntdUI.Table tblAlertRulesCk10 = null!; // [CK10]

    // [CK10] Màn hình 2: Duyệt lịch dọn Disk (Disk Cleanup HITL - nối CK08 & CK07)
    private Panel pnlDiskSectionCk10 = null!; // [CK10]
    private TableLayoutPanel pnlDiskLayoutCk10 = null!; // [CK10]
    private AntdUI.Panel pnlDiskBannerCk10 = null!; // [CK10]
    private AntdUI.Label lblDiskPermissionBannerCk10 = null!; // [CK10]
    private AntdUI.Panel pnlDiskFilterCk10 = null!; // [CK10]
    private AntdUI.Input txtDiskAgentFilterCk10 = null!; // [CK10]
    private AntdUI.Select selDiskStatusFilterCk10 = null!; // [CK10]
    private AntdUI.Button btnRefreshProposalsCk10 = null!; // [CK10]
    private AntdUI.Select selDryRunAgentCk10 = null!; // [CK10]
    private AntdUI.Badge badgeDryRunAgentStatusCk10 = null!; // [CK10]
    private AntdUI.Button btnNewDryRunScanCk10 = null!; // [CK10]
    private AntdUI.Panel pnlProposalsCardCk10 = null!; // [CK10]
    private AntdUI.Label lblProposalsSummaryCk10 = null!; // [CK10]
    private AntdUI.Table tblDiskProposalsCk10 = null!; // [CK10]
    private AntdUI.Panel pnlProposalDetailCardCk10 = null!; // [CK10]
    private AntdUI.Label lblDiskFreeBeforeValCk10 = null!; // [CK10]
    private AntdUI.Label lblDiskEstReclaimValCk10 = null!; // [CK10]
    private AntdUI.Label lblDiskActualReclaimValCk10 = null!; // [CK10]
    private CheckedListBox clbProposalTargetsCk10 = null!; // [CK10]
    private AntdUI.Label lblDiskScheduleNoteCk10 = null!; // [CK10]
    private AntdUI.Label lblProposalMetaCk10 = null!; // [CK10]
    private AntdUI.Input txtRejectReasonCk10 = null!; // [CK10]
    private AntdUI.Button btnApproveProposalCk10 = null!; // [CK10]
    private AntdUI.Button btnRejectProposalCk10 = null!; // [CK10]

    // [CK10] Màn hình 3: Logs tập trung & SSH Brute-force (CK09 - dựng trong OperationsCenterForm.Logs.cs)
    private Panel pnlLogsSectionCk10 = null!; // [CK10]

    // [CK10] Thanh trạng thái & nút đóng cửa sổ
    private TableLayoutPanel pnlOpsFooterCk10 = null!; // [CK10]
    private AntdUI.Label lblOpsStatusCk10 = null!; // [CK10]
    private AntdUI.Button btnCloseOpsCenterCk10 = null!; // [CK10]

    // [CK10] Hàm hỗ trợ scale kích thước theo DPI màn hình (chuẩn 96 DPI)
    private int S(int px) => (int)Math.Round(px * (DeviceDpi / 96F)); // [CK10]
    private float SF(float px) => px * (DeviceDpi / 96F); // [CK10]

    public OperationsCenterForm(
        HubConnection? hubConnection = null,
        Func<CancellationToken, Task<string?>>? getValidTokenAsync = null,
        Func<string?>? getCurrentAccessToken = null,
        Func<IReadOnlyList<AgentSummary>>? getKnownAgents = null,
        string? serverBaseUrl = null)
    {
        _hubConnectionCk10 = hubConnection;
        _getValidTokenAsyncCk10 = getValidTokenAsync;
        _getCurrentAccessTokenCk10 = getCurrentAccessToken;
        _getKnownAgentsCk10 = getKnownAgents;
        _serverBaseUrlCk10 = serverBaseUrl;

        InitializeFormProperties_Ck10();
        BuildLayout_Ck10();
        ConfigureTables_Ck10();
        WireUiEvents_Ck10();
        UpdateActionButtonsState_Ck10();
    }

    // [CK10] Đọc và cho phép Form1 biết cửa sổ đang mở
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public OperationsSectionCk10 ActiveSectionCk10 => _activeSectionCk10; // [CK10]

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        InitializeApiClient_Ck10();
        PopulateKnownAgentsForDryRun_Ck10();
        ApplyRolePermissions_Ck10();
        SwitchSection_Ck10(_activeSectionCk10);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        DisposeApiClient_Ck10();
        base.OnFormClosed(e);
    }

    // [CK10] Thuộc tính Form đồng bộ với Form1, CommandOutputCompareForm & ForgotPasswordForm
    private void InitializeFormProperties_Ck10()
    {
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoHandDpi = false;
        DisableTheme = true;
        FormBorderStyle = FormBorderStyle.None;
        Name = "OperationsCenterForm";
        Text = "NetOps | Trung tâm điều khiển (CK10)";
        ClientSize = new Size(S(1220), S(760));
        MinimumSize = new Size(S(1020), S(650));
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        Font = new Font("Segoe UI", 9.5F);
        BackColor = Color.FromArgb(243, 246, 250);
        ForeColor = Color.FromArgb(21, 35, 57);
    }

    // [CK10] Dựng bố cục tổng thể: PageHeader (#101C30) + Body (Sidebar 3 mục | Host nội dung) + Footer
    private void BuildLayout_Ck10()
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

        titleBarCk10 = new AntdUI.PageHeader
        {
            Name = "titleBarCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Text = "NetOps",
            SubText = "/  Operations Center · Cảnh báo, Duyệt dọn Disk & Logs (CK10)",
            Font = new Font("Segoe UI", 13F, FontStyle.Bold),
            SubFont = new Font("Segoe UI", 9F),
            BackColor = Color.FromArgb(16, 28, 48),
            ForeColor = Color.FromArgb(241, 245, 249),
            ColorScheme = AntdUI.TAMode.Dark,
            ShowIcon = true,
            IconSvg = "<svg viewBox=\"0 0 32 32\" xmlns=\"http://www.w3.org/2000/svg\"><rect width=\"32\" height=\"32\" rx=\"9\" fill=\"#2563EB\"/><path d=\"M16 6 6 24h20L16 6zm0 6.5 4.8 8.5h-9.6L16 12.5z\" fill=\"#FFFFFF\"/></svg>",
            IconRatio = 0.65F,
            ShowButton = true,
            UseForeColorDrawIcons = true,
            MinimizeBox = false,
            Padding = new Padding(S(20), 0, 0, 0)
        };

        var workspaceRoot = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0),
            Padding = new Padding(S(16), S(14), S(16), S(12)),
            BackColor = Color.FromArgb(243, 246, 250)
        };
        workspaceRoot.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        workspaceRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(40F)));

        var mainSplitLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, S(8)),
            BackColor = Color.Transparent
        };
        mainSplitLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(226F)));
        mainSplitLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(14F)));
        mainSplitLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        mainSplitLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        pnlSectionHostCk10 = new Panel
        {
            Name = "pnlSectionHostCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            BackColor = Color.Transparent
        };

        pnlAlertsSectionCk10 = BuildAlertsSection_Ck10();
        pnlDiskSectionCk10 = BuildDiskSection_Ck10();
        pnlLogsSectionCk10 = BuildLogsSection_Ck10P2(); // [CK10-P2]

        pnlSectionHostCk10.Controls.Add(pnlLogsSectionCk10);
        pnlSectionHostCk10.Controls.Add(pnlDiskSectionCk10);
        pnlSectionHostCk10.Controls.Add(pnlAlertsSectionCk10);

        mainSplitLayout.Controls.Add(BuildSidebar_Ck10(), 0, 0);
        mainSplitLayout.Controls.Add(pnlSectionHostCk10, 2, 0);

        workspaceRoot.Controls.Add(mainSplitLayout, 0, 0);
        workspaceRoot.Controls.Add(BuildFooterBar_Ck10(), 0, 1);

        shellLayout.Controls.Add(titleBarCk10, 0, 0);
        shellLayout.Controls.Add(workspaceRoot, 0, 1);
        Controls.Add(shellLayout);
    }

    // [CK10] Thanh điều hướng 3 phân hệ bên trái & thẻ hiển thị phân quyền hiện tại
    private Control BuildSidebar_Ck10()
    {
        pnlNavSidebarCk10 = new AntdUI.Panel
        {
            Name = "pnlNavSidebarCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Padding = new Padding(S(12), S(14), S(12), S(12)),
            Back = Color.White,
            Radius = 10,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(220, 228, 238)
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 7,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(24F)));  // Heading
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(42F)));  // Nav 1: Alerts
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(26F)));  // Alert realtime badge
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(42F)));  // Nav 2: Disk Cleanup
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(42F)));  // Nav 3: Logs (Đợt 2)
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));      // Spacer
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(116F))); // Role Card

        lblNavHeadingCk10 = new AntdUI.Label
        {
            Name = "lblNavHeadingCk10",
            Text = "ĐIỀU HƯỚNG (CK10)",
            Dock = DockStyle.Fill,
            Margin = new Padding(S(4), 0, 0, S(4)),
            Font = new Font("Segoe UI", 8F, FontStyle.Bold),
            ForeColor = Color.FromArgb(100, 116, 139),
            TextMultiLine = false
        };

        btnNavAlertsCk10 = CreateNavButton_Ck10("btnNavAlertsCk10", "1. Cảnh báo (Alerts)");
        btnNavDiskCleanupCk10 = CreateNavButton_Ck10("btnNavDiskCleanupCk10", "2. Duyệt dọn Disk");
        btnNavLogsCk10 = CreateNavButton_Ck10("btnNavLogsCk10", "3. Logs && SSH"); // [CK10-P2]

        badgeNavAlertDotCk10 = new AntdUI.Badge
        {
            Name = "badgeNavAlertDotCk10",
            Text = "0 cảnh báo mới",
            Dock = DockStyle.Fill,
            Margin = new Padding(S(8), 0, 0, S(4)),
            Font = new Font("Segoe UI", 8.25F),
            ForeColor = Color.FromArgb(100, 116, 139),
            State = AntdUI.TState.Default,
            Gap = 5,
            DotRatio = 0.25F
        };

        pnlRoleCardCk10 = new AntdUI.Panel
        {
            Name = "pnlRoleCardCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Padding = new Padding(S(10), S(8), S(10), S(8)),
            Back = Color.FromArgb(248, 250, 253),
            Radius = 8,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(220, 228, 238)
        };

        var roleLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(0),
            BackColor = Color.FromArgb(248, 250, 253)
        };
        roleLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(18F)));
        roleLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(22F)));
        roleLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        lblSidebarRoleTitleCk10 = new AntdUI.Label
        {
            Name = "lblSidebarRoleTitleCk10",
            Text = "PHÂN QUYỀN HIỆN TẠI",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 7.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(100, 116, 139),
            TextMultiLine = false
        };

        badgeSidebarRoleCk10 = new AntdUI.Badge
        {
            Name = "badgeSidebarRoleCk10",
            Text = "Chưa đọc Role",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(21, 35, 57),
            State = AntdUI.TState.Default,
            Gap = 5,
            DotRatio = 0.25F
        };

        lblSidebarRoleDescCk10 = new AntdUI.Label
        {
            Name = "lblSidebarRoleDescCk10",
            Text = "Đang kiểm tra phân quyền tài khoản...",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, S(2), 0, 0),
            Font = new Font("Segoe UI", 8F),
            ForeColor = Color.FromArgb(95, 112, 135),
            TextMultiLine = true
        };

        roleLayout.Controls.Add(lblSidebarRoleTitleCk10, 0, 0);
        roleLayout.Controls.Add(badgeSidebarRoleCk10, 0, 1);
        roleLayout.Controls.Add(lblSidebarRoleDescCk10, 0, 2);
        pnlRoleCardCk10.Controls.Add(roleLayout);

        layout.Controls.Add(lblNavHeadingCk10, 0, 0);
        layout.Controls.Add(btnNavAlertsCk10, 0, 1);
        layout.Controls.Add(badgeNavAlertDotCk10, 0, 2);
        layout.Controls.Add(btnNavDiskCleanupCk10, 0, 3);
        layout.Controls.Add(btnNavLogsCk10, 0, 4);
        layout.Controls.Add(pnlRoleCardCk10, 0, 6);

        pnlNavSidebarCk10.Controls.Add(layout);
        return pnlNavSidebarCk10;
    }

    // [CK10] Tạo nút điều hướng sidebar theo mẫu AgentsForm
    private AntdUI.Button CreateNavButton_Ck10(string name, string text) => new()
    {
        Name = name,
        Text = text,
        Dock = DockStyle.Fill,
        Margin = new Padding(0, S(2), 0, S(4)),
        Radius = 7,
        Cursor = Cursors.Hand,
        BorderWidth = 1F,
        DefaultBack = Color.White,
        DefaultBorderColor = Color.FromArgb(220, 228, 238),
        ForeColor = Color.FromArgb(90, 108, 132),
        BackHover = Color.FromArgb(246, 248, 252),
        Font = new Font("Segoe UI", 9F, FontStyle.Bold),
        TextAlign = ContentAlignment.MiddleLeft
    };

    // [CK10] Màn hình 1: Quản lý Cảnh báo (Alerts · nối CK06)
    private Panel BuildAlertsSection_Ck10()
    {
        var section = new Panel
        {
            Name = "pnlAlertsSectionCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            BackColor = Color.Transparent
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Margin = new Padding(0),
            BackColor = Color.Transparent
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(38F)));  // Banner realtime & quyền
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(74F)));  // 3 thẻ KPI
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(52F)));  // Thanh bộ lọc
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 58F));       // Bảng sự kiện cảnh báo
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 42F));       // Chi tiết sự kiện + Bảng rules Prometheus

        // 1. Banner realtime + phân quyền
        pnlAlertsBannerCk10 = new AntdUI.Panel
        {
            Name = "pnlAlertsBannerCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, S(6)),
            Padding = new Padding(S(12), S(4), S(12), S(4)),
            Back = Color.White,
            Radius = 8,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(220, 228, 238)
        };
        var bannerLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        bannerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(260F)));
        bannerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        bannerLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        badgeAlertsRealtimeCk10 = new AntdUI.Badge
        {
            Name = "badgeAlertsRealtimeCk10",
            Text = "SignalR: Nhóm netops-alerts",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(51, 65, 85),
            State = AntdUI.TState.Default,
            Gap = 5,
            DotRatio = 0.25F
        };

        lblAlertsRoleHintCk10 = new AntdUI.Label
        {
            Name = "lblAlertsRoleHintCk10",
            Text = "Chế độ ReadMetrics xem sự kiện & rule; chỉ Admin/Operator (RunCommands) được bấm Acknowledge.",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 8.5F),
            ForeColor = Color.FromArgb(95, 112, 135),
            TextAlign = ContentAlignment.MiddleRight,
            TextMultiLine = false,
            AutoEllipsis = true
        };

        bannerLayout.Controls.Add(badgeAlertsRealtimeCk10, 0, 0);
        bannerLayout.Controls.Add(lblAlertsRoleHintCk10, 1, 0);
        pnlAlertsBannerCk10.Controls.Add(bannerLayout);

        // 2. Hàng 3 thẻ KPI
        pnlAlertsKpiRowCk10 = new TableLayoutPanel
        {
            Name = "pnlAlertsKpiRowCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, S(8)),
            ColumnCount = 5,
            RowCount = 1,
            BackColor = Color.Transparent
        };
        pnlAlertsKpiRowCk10.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
        pnlAlertsKpiRowCk10.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(10F)));
        pnlAlertsKpiRowCk10.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
        pnlAlertsKpiRowCk10.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(10F)));
        pnlAlertsKpiRowCk10.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34F));
        pnlAlertsKpiRowCk10.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        pnlAlertsKpiRowCk10.Controls.Add(
            CreateKpiCard_Ck10("ĐANG BÁO ĐỘNG (FIRING)", "0", Color.FromArgb(220, 38, 38), out lblKpiFiringCountCk10), 0, 0);
        pnlAlertsKpiRowCk10.Controls.Add(
            CreateKpiCard_Ck10("ĐÃ TIẾP NHẬN (ACKNOWLEDGED)", "0", Color.FromArgb(217, 119, 6), out lblKpiAckCountCk10), 2, 0);
        pnlAlertsKpiRowCk10.Controls.Add(
            CreateKpiCard_Ck10("ALERT RULES (PROMETHEUS YAML)", "0", Color.FromArgb(37, 99, 235), out lblKpiRulesCountCk10), 4, 0);

        // 3. Thanh lọc sự kiện
        pnlAlertsFilterCk10 = new AntdUI.Panel
        {
            Name = "pnlAlertsFilterCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, S(8)),
            Padding = new Padding(S(10), S(6), S(10), S(6)),
            Back = Color.White,
            Radius = 10,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(220, 228, 238)
        };
        var filterLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 5,
            RowCount = 1,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        filterLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        filterLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(145F)));
        filterLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(130F)));
        filterLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(158F)));
        filterLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(106F)));
        filterLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        txtAlertAgentFilterCk10 = new AntdUI.Input
        {
            Name = "txtAlertAgentFilterCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, S(8), 0),
            Radius = 7,
            BorderColor = Color.FromArgb(207, 216, 229),
            BorderActive = Color.FromArgb(37, 99, 235),
            PlaceholderText = "Lọc theo Agent ID (để trống = tất cả)...",
            PlaceholderColor = Color.FromArgb(121, 135, 155),
            AllowClear = true
        };

        selAlertStatusFilterCk10 = new AntdUI.Select
        {
            Name = "selAlertStatusFilterCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, S(8), 0),
            Radius = 7,
            ListAutoWidth = false,
            Text = "All"
        };
        selAlertStatusFilterCk10.Items.AddRange(new object[] { "All", "Firing", "Acknowledged", "Resolved" });
        selAlertStatusFilterCk10.SelectedIndex = 0;

        selAlertSeverityFilterCk10 = new AntdUI.Select
        {
            Name = "selAlertSeverityFilterCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, S(8), 0),
            Radius = 7,
            ListAutoWidth = false,
            Text = "All"
        };
        selAlertSeverityFilterCk10.Items.AddRange(new object[] { "All", "Critical", "Warning", "Info" });
        selAlertSeverityFilterCk10.SelectedIndex = 0;

        selAlertMetricFilterCk10 = new AntdUI.Select
        {
            Name = "selAlertMetricFilterCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, S(8), 0),
            Radius = 7,
            ListAutoWidth = false,
            Text = "All"
        };
        selAlertMetricFilterCk10.Items.AddRange(new object[]
        {
            "All", "cpu_percent", "memory_percent", "disk_free_gb", "agent_offline", "ssh_bruteforce"
        });
        selAlertMetricFilterCk10.SelectedIndex = 0;

        btnRefreshAlertsCk10 = new AntdUI.Button
        {
            Name = "btnRefreshAlertsCk10",
            Text = "Tải lại",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Radius = 7,
            Cursor = Cursors.Hand,
            Type = AntdUI.TTypeMini.Primary,
            BackColor = Color.FromArgb(37, 99, 235),
            BackHover = Color.FromArgb(29, 78, 216),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold)
        };

        filterLayout.Controls.Add(txtAlertAgentFilterCk10, 0, 0);
        filterLayout.Controls.Add(selAlertStatusFilterCk10, 1, 0);
        filterLayout.Controls.Add(selAlertSeverityFilterCk10, 2, 0);
        filterLayout.Controls.Add(selAlertMetricFilterCk10, 3, 0);
        filterLayout.Controls.Add(btnRefreshAlertsCk10, 4, 0);
        pnlAlertsFilterCk10.Controls.Add(filterLayout);

        // 4. Card bảng sự kiện cảnh báo
        pnlAlertEventsCardCk10 = new AntdUI.Panel
        {
            Name = "pnlAlertEventsCardCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, S(8)),
            Padding = new Padding(S(14), S(10), S(14), S(10)),
            Back = Color.White,
            Radius = 10,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(220, 228, 238)
        };
        var eventsCardLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        eventsCardLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(34F)));
        eventsCardLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var eventsToolbar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 5,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, S(6)),
            BackColor = Color.White
        };
        eventsToolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        eventsToolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(192F)));
        eventsToolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(74F)));
        eventsToolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(92F)));
        eventsToolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(72F)));
        eventsToolbar.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        lblAlertEventsSummaryCk10 = new AntdUI.Label
        {
            Name = "lblAlertEventsSummaryCk10",
            Text = "Sự kiện cảnh báo (0 bản ghi)",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(21, 35, 57),
            TextMultiLine = false
        };

        btnAcknowledgeAlertCk10 = new AntdUI.Button
        {
            Name = "btnAcknowledgeAlertCk10",
            Text = "Xác nhận (Acknowledge)",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, S(10), 0),
            Radius = 6,
            Cursor = Cursors.Hand,
            BorderWidth = 1F,
            DefaultBack = Color.FromArgb(254, 243, 199),
            DefaultBorderColor = Color.FromArgb(253, 230, 138),
            ForeColor = Color.FromArgb(180, 83, 9),
            BackHover = Color.FromArgb(253, 230, 138),
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            Enabled = false
        };

        btnAlertsPrevPageCk10 = CreatePagerButton_Ck10("btnAlertsPrevPageCk10", "‹ Trước");
        lblAlertsPageInfoCk10 = new AntdUI.Label
        {
            Name = "lblAlertsPageInfoCk10",
            Text = "Trang 1 / 1",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 8.5F),
            ForeColor = Color.FromArgb(100, 116, 139),
            TextAlign = ContentAlignment.MiddleCenter,
            TextMultiLine = false
        };
        btnAlertsNextPageCk10 = CreatePagerButton_Ck10("btnAlertsNextPageCk10", "Sau ›");

        eventsToolbar.Controls.Add(lblAlertEventsSummaryCk10, 0, 0);
        eventsToolbar.Controls.Add(btnAcknowledgeAlertCk10, 1, 0);
        eventsToolbar.Controls.Add(btnAlertsPrevPageCk10, 2, 0);
        eventsToolbar.Controls.Add(lblAlertsPageInfoCk10, 3, 0);
        eventsToolbar.Controls.Add(btnAlertsNextPageCk10, 4, 0);

        tblAlertEventsCk10 = new AntdUI.Table
        {
            Name = "tblAlertEventsCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            EmptyText = "Chưa có sự kiện cảnh báo nào. Kết nối Server và bấm Tải lại."
        };

        eventsCardLayout.Controls.Add(eventsToolbar, 0, 0);
        eventsCardLayout.Controls.Add(tblAlertEventsCk10, 0, 1);
        pnlAlertEventsCardCk10.Controls.Add(eventsCardLayout);

        // 5. Hàng dưới: Trái = Chi tiết sự kiện đang chọn | Phải = Bảng Rule Prometheus (chỉ đọc)
        pnlAlertBottomGridCk10 = new TableLayoutPanel
        {
            Name = "pnlAlertBottomGridCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            ColumnCount = 3,
            RowCount = 1,
            BackColor = Color.Transparent
        };
        pnlAlertBottomGridCk10.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42F));
        pnlAlertBottomGridCk10.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(10F)));
        pnlAlertBottomGridCk10.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58F));
        pnlAlertBottomGridCk10.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        pnlAlertDetailCardCk10 = new AntdUI.Panel
        {
            Name = "pnlAlertDetailCardCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Padding = new Padding(S(12), S(10), S(12), S(10)),
            Back = Color.White,
            Radius = 10,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(220, 228, 238)
        };
        var detailLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        detailLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(26F)));
        detailLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        lblAlertDetailTitleCk10 = new AntdUI.Label
        {
            Name = "lblAlertDetailTitleCk10",
            Text = "Chi tiết sự kiện đang chọn",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(21, 35, 57),
            TextMultiLine = false
        };

        var detailBoxHost = new Panel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, S(4), 0, 0),
            Padding = new Padding(S(8), S(6), S(8), S(6)),
            BackColor = Color.FromArgb(248, 250, 253)
        };
        txtAlertDetailCk10 = new TextBox
        {
            Name = "txtAlertDetailCk10",
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            ReadOnly = true,
            Multiline = true,
            WordWrap = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = Color.FromArgb(248, 250, 253),
            ForeColor = Color.FromArgb(51, 65, 85),
            Font = new Font("Consolas", 9F),
            Text = "Chọn một dòng sự kiện cảnh báo ở bảng trên để xem thông tin chi tiết."
        };
        detailBoxHost.Controls.Add(txtAlertDetailCk10);

        detailLayout.Controls.Add(lblAlertDetailTitleCk10, 0, 0);
        detailLayout.Controls.Add(detailBoxHost, 0, 1);
        pnlAlertDetailCardCk10.Controls.Add(detailLayout);

        pnlAlertRulesCardCk10 = new AntdUI.Panel
        {
            Name = "pnlAlertRulesCardCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Padding = new Padding(S(12), S(10), S(12), S(10)),
            Back = Color.White,
            Radius = 10,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(220, 228, 238)
        };
        var rulesLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        rulesLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(26F)));
        rulesLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        lblAlertRulesSummaryCk10 = new AntdUI.Label
        {
            Name = "lblAlertRulesSummaryCk10",
            Text = "Quy tắc cảnh báo (Chỉ đọc từ Prometheus YAML)",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(21, 35, 57),
            TextMultiLine = false
        };

        tblAlertRulesCk10 = new AntdUI.Table
        {
            Name = "tblAlertRulesCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, S(4), 0, 0),
            EmptyText = "Chưa tải danh sách Alert Rule từ Prometheus."
        };

        rulesLayout.Controls.Add(lblAlertRulesSummaryCk10, 0, 0);
        rulesLayout.Controls.Add(tblAlertRulesCk10, 0, 1);
        pnlAlertRulesCardCk10.Controls.Add(rulesLayout);

        pnlAlertBottomGridCk10.Controls.Add(pnlAlertDetailCardCk10, 0, 0);
        pnlAlertBottomGridCk10.Controls.Add(pnlAlertRulesCardCk10, 2, 0);

        layout.Controls.Add(pnlAlertsBannerCk10, 0, 0);
        layout.Controls.Add(pnlAlertsKpiRowCk10, 0, 1);
        layout.Controls.Add(pnlAlertsFilterCk10, 0, 2);
        layout.Controls.Add(pnlAlertEventsCardCk10, 0, 3);
        layout.Controls.Add(pnlAlertBottomGridCk10, 0, 4);

        section.Controls.Add(layout);
        return section;
    }

    // [CK10] Màn hình 2: Duyệt lịch dọn Disk HITL (nối CK08 & CK07)
    private Panel BuildDiskSection_Ck10()
    {
        var section = new Panel
        {
            Name = "pnlDiskSectionCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            BackColor = Color.Transparent,
            Visible = false
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Margin = new Padding(0),
            BackColor = Color.Transparent
        };
        pnlDiskLayoutCk10 = layout;
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(40F)));  // Banner quyền & giới hạn DTO
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(52F)));  // Thanh lọc & quét Dry-run mới
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 48F));       // Bảng danh sách đề xuất
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 52F));       // Chi tiết Dry-run & Thao tác HITL

        // 1. Banner phân quyền & phạm vi contract thực tế
        pnlDiskBannerCk10 = new AntdUI.Panel
        {
            Name = "pnlDiskBannerCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, S(6)),
            Padding = new Padding(S(12), S(4), S(12), S(4)),
            Back = Color.FromArgb(239, 246, 255),
            Radius = 8,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(191, 219, 254)
        };
        lblDiskPermissionBannerCk10 = new AntdUI.Label
        {
            Name = "lblDiskPermissionBannerCk10",
            Text = "HITL Disk Cleanup (CK08/CK07): Xem danh sách, duyệt chạy ngay hoặc từ chối (Endpoint yêu cầu quyền RunCommands; contract chưa hỗ trợ hẹn giờ chạy sau).",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(29, 78, 216),
            TextMultiLine = false,
            AutoEllipsis = true
        };
        pnlDiskBannerCk10.Controls.Add(lblDiskPermissionBannerCk10);

        // 2. Thanh lọc & khởi tạo Dry-run mới
        pnlDiskFilterCk10 = new AntdUI.Panel
        {
            Name = "pnlDiskFilterCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, S(8)),
            Padding = new Padding(S(10), S(6), S(10), S(6)),
            Back = Color.White,
            Radius = 10,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(220, 228, 238)
        };
        var filterLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 6,
            RowCount = 1,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        filterLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44F));
        filterLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(154F)));
        filterLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(88F)));
        filterLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56F));
        filterLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(74F)));
        filterLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(144F)));
        filterLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        txtDiskAgentFilterCk10 = new AntdUI.Input
        {
            Name = "txtDiskAgentFilterCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, S(8), 0),
            Radius = 7,
            BorderColor = Color.FromArgb(207, 216, 229),
            BorderActive = Color.FromArgb(37, 99, 235),
            PlaceholderText = "Lọc theo Agent ID...",
            PlaceholderColor = Color.FromArgb(121, 135, 155),
            AllowClear = true
        };

        selDiskStatusFilterCk10 = new AntdUI.Select
        {
            Name = "selDiskStatusFilterCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, S(8), 0),
            Radius = 7,
            ListAutoWidth = false,
            Text = "All"
        };
        selDiskStatusFilterCk10.Items.AddRange(new object[]
        {
            "All", "PendingApproval", "Approved", "Completed", "Failed", "Rejected"
        });
        selDiskStatusFilterCk10.SelectedIndex = 0;

        btnRefreshProposalsCk10 = new AntdUI.Button
        {
            Name = "btnRefreshProposalsCk10",
            Text = "Tải lại",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, S(12), 0),
            Radius = 7,
            Cursor = Cursors.Hand,
            Type = AntdUI.TTypeMini.Primary,
            BackColor = Color.FromArgb(37, 99, 235),
            BackHover = Color.FromArgb(29, 78, 216),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold)
        };

        selDryRunAgentCk10 = new AntdUI.Select
        {
            Name = "selDryRunAgentCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, S(8), 0),
            Radius = 7,
            ListAutoWidth = false,
            Text = "Chọn Agent để quét Dry-run..."
        };

        badgeDryRunAgentStatusCk10 = new AntdUI.Badge
        {
            Name = "badgeDryRunAgentStatusCk10",
            Text = "—",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, S(6), 0),
            Font = new Font("Segoe UI", 8.25F, FontStyle.Bold),
            ForeColor = Color.FromArgb(148, 163, 184),
            State = AntdUI.TState.Default,
            Gap = 5,
            DotRatio = 0.28F
        };

        btnNewDryRunScanCk10 = new AntdUI.Button
        {
            Name = "btnNewDryRunScanCk10",
            Text = "Quét Dry-run mới",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Radius = 7,
            Cursor = Cursors.Hand,
            BorderWidth = 1F,
            DefaultBack = Color.FromArgb(240, 253, 244),
            DefaultBorderColor = Color.FromArgb(187, 247, 208),
            ForeColor = Color.FromArgb(21, 128, 61),
            BackHover = Color.FromArgb(220, 252, 231),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Enabled = false
        };

        filterLayout.Controls.Add(txtDiskAgentFilterCk10, 0, 0);
        filterLayout.Controls.Add(selDiskStatusFilterCk10, 1, 0);
        filterLayout.Controls.Add(btnRefreshProposalsCk10, 2, 0);
        filterLayout.Controls.Add(selDryRunAgentCk10, 3, 0);
        filterLayout.Controls.Add(badgeDryRunAgentStatusCk10, 4, 0);
        filterLayout.Controls.Add(btnNewDryRunScanCk10, 5, 0);
        pnlDiskFilterCk10.Controls.Add(filterLayout);

        // 3. Card bảng danh sách đề xuất dọn Disk
        pnlProposalsCardCk10 = new AntdUI.Panel
        {
            Name = "pnlProposalsCardCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, S(8)),
            Padding = new Padding(S(14), S(10), S(14), S(10)),
            Back = Color.White,
            Radius = 10,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(220, 228, 238)
        };
        var proposalsLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        proposalsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(28F)));
        proposalsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        lblProposalsSummaryCk10 = new AntdUI.Label
        {
            Name = "lblProposalsSummaryCk10",
            Text = "Danh sách đề xuất dọn Disk (0 đề xuất)",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, S(4)),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(21, 35, 57),
            TextMultiLine = false
        };

        tblDiskProposalsCk10 = new AntdUI.Table
        {
            Name = "tblDiskProposalsCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            EmptyText = "Chưa có đề xuất dọn Disk. Bấm Tải lại hoặc chọn Agent để Quét Dry-run mới."
        };

        proposalsLayout.Controls.Add(lblProposalsSummaryCk10, 0, 0);
        proposalsLayout.Controls.Add(tblDiskProposalsCk10, 0, 1);
        pnlProposalsCardCk10.Controls.Add(proposalsLayout);

        // 4. Card chi tiết Dry-run & Thao tác HITL
        pnlProposalDetailCardCk10 = new AntdUI.Panel
        {
            Name = "pnlProposalDetailCardCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Padding = new Padding(S(14), S(10), S(14), S(10)),
            Back = Color.White,
            Radius = 10,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(220, 228, 238)
        };
        var detailGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        detailGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58F));
        detailGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(14F)));
        detailGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42F));
        detailGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        // Cột trái: 3 nhãn dung lượng + Danh sách thư mục whitelist (CheckedListBox)
        var leftTargetsLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        leftTargetsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(26F)));
        leftTargetsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(22F)));
        leftTargetsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var metricsStrip = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        metricsStrip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
        metricsStrip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
        metricsStrip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34F));
        metricsStrip.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        lblDiskFreeBeforeValCk10 = new AntdUI.Label
        {
            Name = "lblDiskFreeBeforeValCk10",
            Text = "Trống trước: —",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            ForeColor = Color.FromArgb(30, 41, 59),
            TextMultiLine = false
        };
        lblDiskEstReclaimValCk10 = new AntdUI.Label
        {
            Name = "lblDiskEstReclaimValCk10",
            Text = "Dự kiến dọn: —",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            ForeColor = Color.FromArgb(22, 163, 74),
            TextMultiLine = false
        };
        lblDiskActualReclaimValCk10 = new AntdUI.Label
        {
            Name = "lblDiskActualReclaimValCk10",
            Text = "Thực tế đã dọn: —",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            ForeColor = Color.FromArgb(37, 99, 235),
            TextMultiLine = false
        };

        metricsStrip.Controls.Add(lblDiskFreeBeforeValCk10, 0, 0);
        metricsStrip.Controls.Add(lblDiskEstReclaimValCk10, 1, 0);
        metricsStrip.Controls.Add(lblDiskActualReclaimValCk10, 2, 0);

        var lblWhitelistTitle = new AntdUI.Label
        {
            Text = "Thư mục Whitelist (Targets từ Dry-run — tích chọn mục cho phép dọn khi PendingApproval):",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(95, 112, 135),
            TextMultiLine = false,
            AutoEllipsis = true
        };

        clbProposalTargetsCk10 = new CheckedListBox
        {
            Name = "clbProposalTargetsCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, S(4), 0, 0),
            CheckOnClick = true,
            HorizontalScrollbar = true,
            Font = new Font("Consolas", 9F),
            BackColor = Color.FromArgb(248, 250, 253),
            ForeColor = Color.FromArgb(21, 35, 57),
            BorderStyle = BorderStyle.FixedSingle
        };

        leftTargetsLayout.Controls.Add(metricsStrip, 0, 0);
        leftTargetsLayout.Controls.Add(lblWhitelistTitle, 0, 1);
        leftTargetsLayout.Controls.Add(clbProposalTargetsCk10, 0, 2);

        // Cột phải: Ghi chú lịch chạy + Metadata đề xuất + Lý do từ chối + Nút Approve/Reject
        var rightActionLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        rightActionLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(36F)));
        rightActionLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        rightActionLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(38F)));
        rightActionLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(40F)));

        lblDiskScheduleNoteCk10 = new AntdUI.Label
        {
            Name = "lblDiskScheduleNoteCk10",
            Text = "Thời điểm chạy: Chạy ngay sau khi duyệt (chờ Scheduler backend cho hẹn giờ).",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 8.5F, FontStyle.Italic),
            ForeColor = Color.FromArgb(180, 83, 9),
            TextMultiLine = true
        };

        lblProposalMetaCk10 = new AntdUI.Label
        {
            Name = "lblProposalMetaCk10",
            Text = "Chọn một đề xuất ở bảng trên để xem thông tin phê duyệt HITL.",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, S(4), 0, S(6)),
            Font = new Font("Segoe UI", 8.75F),
            ForeColor = Color.FromArgb(51, 65, 85),
            TextMultiLine = true
        };

        txtRejectReasonCk10 = new AntdUI.Input
        {
            Name = "txtRejectReasonCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, S(6)),
            Radius = 7,
            BorderColor = Color.FromArgb(207, 216, 229),
            BorderActive = Color.FromArgb(37, 99, 235),
            PlaceholderText = "Nhập lý do từ chối (tùy chọn khi bấm Reject)...",
            PlaceholderColor = Color.FromArgb(121, 135, 155),
            AllowClear = true
        };

        var actionButtonsRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        actionButtonsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55F));
        actionButtonsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45F));
        actionButtonsRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        btnApproveProposalCk10 = new AntdUI.Button
        {
            Name = "btnApproveProposalCk10",
            Text = "Duyệt && Dọn ngay",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, S(8), 0),
            Radius = 7,
            Cursor = Cursors.Hand,
            Type = AntdUI.TTypeMini.Primary,
            BackColor = Color.FromArgb(22, 163, 74),
            BackHover = Color.FromArgb(21, 128, 61),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Enabled = false
        };

        btnRejectProposalCk10 = new AntdUI.Button
        {
            Name = "btnRejectProposalCk10",
            Text = "Từ chối (Reject)",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Radius = 7,
            Cursor = Cursors.Hand,
            BorderWidth = 1F,
            DefaultBack = Color.FromArgb(254, 242, 242),
            DefaultBorderColor = Color.FromArgb(254, 202, 202),
            ForeColor = Color.FromArgb(185, 28, 28),
            BackHover = Color.FromArgb(254, 226, 226),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Enabled = false
        };

        actionButtonsRow.Controls.Add(btnApproveProposalCk10, 0, 0);
        actionButtonsRow.Controls.Add(btnRejectProposalCk10, 1, 0);

        rightActionLayout.Controls.Add(lblDiskScheduleNoteCk10, 0, 0);
        rightActionLayout.Controls.Add(lblProposalMetaCk10, 0, 1);
        rightActionLayout.Controls.Add(txtRejectReasonCk10, 0, 2);
        rightActionLayout.Controls.Add(actionButtonsRow, 0, 3);

        detailGrid.Controls.Add(leftTargetsLayout, 0, 0);
        detailGrid.Controls.Add(rightActionLayout, 2, 0);
        pnlProposalDetailCardCk10.Controls.Add(detailGrid);

        layout.Controls.Add(pnlDiskBannerCk10, 0, 0);
        layout.Controls.Add(pnlDiskFilterCk10, 0, 1);
        layout.Controls.Add(pnlProposalsCardCk10, 0, 2);
        layout.Controls.Add(pnlProposalDetailCardCk10, 0, 3);

        section.Controls.Add(layout);
        return section;
    }

    // [CK10] Thanh trạng thái đáy cửa sổ và nút Đóng
    private Control BuildFooterBar_Ck10()
    {
        pnlOpsFooterCk10 = new TableLayoutPanel
        {
            Name = "pnlOpsFooterCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent
        };
        pnlOpsFooterCk10.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        pnlOpsFooterCk10.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(96F)));
        pnlOpsFooterCk10.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        lblOpsStatusCk10 = new AntdUI.Label
        {
            Name = "lblOpsStatusCk10",
            Text = "Đang khởi tạo Trung tâm điều khiển...",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 9F),
            ForeColor = Color.FromArgb(97, 115, 139),
            TextMultiLine = false,
            AutoEllipsis = true
        };

        btnCloseOpsCenterCk10 = new AntdUI.Button
        {
            Name = "btnCloseOpsCenterCk10",
            Text = "Đóng",
            Dock = DockStyle.Fill,
            Margin = new Padding(S(8), S(2), 0, S(2)),
            Radius = 7,
            Cursor = Cursors.Hand,
            BorderWidth = 1F,
            DefaultBack = Color.White,
            DefaultBorderColor = Color.FromArgb(207, 216, 229),
            ForeColor = Color.FromArgb(51, 65, 85),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold)
        };

        pnlOpsFooterCk10.Controls.Add(lblOpsStatusCk10, 0, 0);
        pnlOpsFooterCk10.Controls.Add(btnCloseOpsCenterCk10, 1, 0);
        return pnlOpsFooterCk10;
    }

    // [CK10] Tạo 1 thẻ KPI nhỏ gọn
    private Control CreateKpiCard_Ck10(string title, string initialValue, Color valueColor, out AntdUI.Label lblValue)
    {
        var card = new AntdUI.Panel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Padding = new Padding(S(12), S(8), S(12), S(8)),
            Back = Color.White,
            Radius = 10,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(220, 228, 238)
        };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(18F)));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var lblTitle = new AntdUI.Label
        {
            Text = title,
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 7.75F, FontStyle.Bold),
            ForeColor = Color.FromArgb(100, 116, 139),
            TextMultiLine = false
        };

        lblValue = new AntdUI.Label
        {
            Text = initialValue,
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 16F, FontStyle.Bold),
            ForeColor = valueColor,
            TextMultiLine = false
        };

        layout.Controls.Add(lblTitle, 0, 0);
        layout.Controls.Add(lblValue, 0, 1);
        card.Controls.Add(layout);
        return card;
    }

    // [CK10] Tạo nút phân trang cho bảng sự kiện cảnh báo
    private AntdUI.Button CreatePagerButton_Ck10(string name, string text) => new()
    {
        Name = name,
        Text = text,
        Dock = DockStyle.Fill,
        Margin = new Padding(0),
        Radius = 6,
        Cursor = Cursors.Hand,
        BorderWidth = 1F,
        DefaultBack = Color.FromArgb(248, 250, 252),
        DefaultBorderColor = Color.FromArgb(220, 228, 238),
        ForeColor = Color.FromArgb(51, 65, 85),
        Font = new Font("Segoe UI", 8.5F),
        Enabled = false
    };

    // [CK10] Cấu hình cột cho 3 bảng AntdUI.Table khớp 100% với DTO thực tế của CK06 & CK08
    private void ConfigureTables_Ck10()
    {
        // 1. Bảng sự kiện cảnh báo (AlertEventDto)
        tblAlertEventsCk10.AutoSizeColumnsMode = AntdUI.ColumnsMode.Auto;
        tblAlertEventsCk10.Columns.Add(new AntdUI.Column(nameof(AlertEventDto.FiredAtUtc), "THỜI GIAN")
        {
            Width = "13%",
            Ellipsis = true,
            Render = (value, _, _) => value is DateTime dt ? dt.ToLocalTime().ToString("dd/MM HH:mm:ss") : "—"
        });
        tblAlertEventsCk10.Columns.Add(new AntdUI.Column(nameof(AlertEventDto.Severity), "MỨC ĐỘ")
        {
            Width = "10%",
            Render = (value, _, _) =>
            {
                var sev = value?.ToString() ?? "Info";
                return new AntdUI.CellBadge(ResolveAlertSeverityState_Ck10(sev), sev);
            }
        });
        tblAlertEventsCk10.Columns.Add(new AntdUI.Column(nameof(AlertEventDto.Status), "TRẠNG THÁI")
        {
            Width = "12%",
            Render = (value, _, _) =>
            {
                var status = value?.ToString() ?? "Firing";
                return new AntdUI.CellBadge(ResolveAlertStatusState_Ck10(status), status);
            }
        });
        tblAlertEventsCk10.Columns.Add(new AntdUI.Column(nameof(AlertEventDto.AgentId), "AGENT")
        {
            Width = "14%",
            Ellipsis = true
        });
        tblAlertEventsCk10.Columns.Add(new AntdUI.Column(nameof(AlertEventDto.RuleName), "RULE")
        {
            Width = "15%",
            Ellipsis = true
        });
        tblAlertEventsCk10.Columns.Add(new AntdUI.Column(nameof(AlertEventDto.MetricValue), "GIÁ TRỊ / NGƯỠNG")
        {
            Width = "13%",
            Render = (_, record, _) => record is AlertEventDto ev
                ? $"{ev.MetricValue:0.##} / {ev.ThresholdValue:0.##}"
                : "—"
        });
        tblAlertEventsCk10.Columns.Add(new AntdUI.Column(nameof(AlertEventDto.Summary), "TÓM TẮT")
        {
            Width = "21%",
            Ellipsis = true
        });

        // 2. Bảng quy tắc cảnh báo Prometheus (AlertRuleInfoDto)
        tblAlertRulesCk10.AutoSizeColumnsMode = AntdUI.ColumnsMode.Auto;
        tblAlertRulesCk10.Columns.Add(new AntdUI.Column(nameof(AlertRuleInfoDto.Name), "TÊN RULE")
        {
            Width = "19%",
            Ellipsis = true
        });
        tblAlertRulesCk10.Columns.Add(new AntdUI.Column(nameof(AlertRuleInfoDto.MetricType), "METRIC")
        {
            Width = "20%",
            Ellipsis = true
        });
        tblAlertRulesCk10.Columns.Add(new AntdUI.Column(nameof(AlertRuleInfoDto.Severity), "MỨC ĐỘ")
        {
            Width = "12%",
            Render = (value, _, _) =>
            {
                var sev = value?.ToString() ?? "Warning";
                return new AntdUI.CellBadge(ResolveAlertSeverityState_Ck10(sev), sev);
            }
        });
        tblAlertRulesCk10.Columns.Add(new AntdUI.Column(nameof(AlertRuleInfoDto.DurationSeconds), "GIỮ (s)")
        {
            Width = "10%",
            Render = (value, _, _) => value is int sec ? $"{sec}s" : "—"
        });
        tblAlertRulesCk10.Columns.Add(new AntdUI.Column(nameof(AlertRuleInfoDto.State), "TRẠNG THÁI")
        {
            Width = "16%",
            Render = (value, _, _) =>
            {
                var st = value?.ToString() ?? "inactive";
                var badgeState = st.Equals("firing", StringComparison.OrdinalIgnoreCase)
                    ? AntdUI.TState.Error
                    : st.Equals("pending", StringComparison.OrdinalIgnoreCase)
                        ? AntdUI.TState.Warn
                        : AntdUI.TState.Default;
                return new AntdUI.CellBadge(badgeState, st);
            }
        });
        tblAlertRulesCk10.Columns.Add(new AntdUI.Column(nameof(AlertRuleInfoDto.Query), "PROMQL")
        {
            Width = "21%",
            Ellipsis = true
        });

        // 3. Bảng đề xuất dọn Disk HITL (DiskCleanupProposalDto)
        tblDiskProposalsCk10.AutoSizeColumnsMode = AntdUI.ColumnsMode.Auto;
        tblDiskProposalsCk10.Columns.Add(new AntdUI.Column(nameof(DiskCleanupProposalDto.CreatedAtUtc), "TẠO LÚC")
        {
            Width = "13%",
            Ellipsis = true,
            Render = (value, _, _) => value is DateTime dt ? dt.ToLocalTime().ToString("dd/MM HH:mm:ss") : "—"
        });
        tblDiskProposalsCk10.Columns.Add(new AntdUI.Column(nameof(DiskCleanupProposalDto.AgentId), "AGENT")
        {
            Width = "17%",
            Ellipsis = true
        });
        tblDiskProposalsCk10.Columns.Add(new AntdUI.Column(nameof(DiskCleanupProposalDto.Status), "TRẠNG THÁI")
        {
            Width = "16%",
            Render = (value, _, _) =>
            {
                var status = value?.ToString() ?? "PendingApproval";
                return new AntdUI.CellBadge(ResolveProposalStatusState_Ck10(status), status);
            }
        });
        tblDiskProposalsCk10.Columns.Add(new AntdUI.Column(nameof(DiskCleanupProposalDto.DiskFreeBytesBefore), "TRỐNG TRƯỚC")
        {
            Width = "13%",
            Render = (value, _, _) => value is long b ? MetricsFormatter.FormatBytes(b) : "—"
        });
        tblDiskProposalsCk10.Columns.Add(new AntdUI.Column(nameof(DiskCleanupProposalDto.EstimatedReclaimBytes), "DỰ KIẾN DỌN")
        {
            Width = "13%",
            Render = (value, _, _) => value is long b ? MetricsFormatter.FormatBytes(b) : "—"
        });
        tblDiskProposalsCk10.Columns.Add(new AntdUI.Column(nameof(DiskCleanupProposalDto.ActualReclaimBytes), "ĐÃ GIẢI PHÓNG")
        {
            Width = "13%",
            Render = (value, _, _) => value is long b ? MetricsFormatter.FormatBytes(b) : "—"
        });
        tblDiskProposalsCk10.Columns.Add(new AntdUI.Column(nameof(DiskCleanupProposalDto.ApprovedBy), "NGƯỜI DUYỆT")
        {
            Width = "13%",
            Ellipsis = true,
            Render = (value, _, _) => string.IsNullOrWhiteSpace(value?.ToString()) ? "—" : value.ToString()!
        });
    }

    // [CK10] Gắn sự kiện UI thuần túy (chuyển tab, chọn dòng xem chi tiết, gọi hàm stub async)
    private void WireUiEvents_Ck10()
    {
        btnNavAlertsCk10.Click += (_, _) => SwitchSection_Ck10(OperationsSectionCk10.Alerts);
        btnNavDiskCleanupCk10.Click += (_, _) => SwitchSection_Ck10(OperationsSectionCk10.DiskCleanup);
        btnNavLogsCk10.Click += (_, _) => SwitchSection_Ck10(OperationsSectionCk10.Logs);
        btnCloseOpsCenterCk10.Click += (_, _) => Close();

        tblAlertEventsCk10.CellClick += (_, e) =>
        {
            if (e.Record is AlertEventDto ev)
                UpdateAlertDetailView_Ck10(ev);
        };
        tblAlertEventsCk10.CellFocused += (_, e) =>
        {
            if (e.Record is AlertEventDto ev)
                UpdateAlertDetailView_Ck10(ev);
        };

        tblDiskProposalsCk10.CellClick += (_, e) =>
        {
            if (e.Record is DiskCleanupProposalDto proposal)
                UpdateProposalDetailView_Ck10(proposal);
        };
        tblDiskProposalsCk10.CellFocused += (_, e) =>
        {
            if (e.Record is DiskCleanupProposalDto proposal)
                UpdateProposalDetailView_Ck10(proposal);
        };

        btnRefreshAlertsCk10.Click += async (_, _) => await LoadAlertsDataAsync_Ck10(1);
        selAlertStatusFilterCk10.SelectedValueChanged += async (_, _) => await LoadAlertsDataAsync_Ck10(1);
        selAlertSeverityFilterCk10.SelectedValueChanged += async (_, _) => await LoadAlertsDataAsync_Ck10(1);
        selAlertMetricFilterCk10.SelectedValueChanged += async (_, _) => await LoadAlertsDataAsync_Ck10(1);
        txtAlertAgentFilterCk10.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await LoadAlertsDataAsync_Ck10(1);
            }
        };
        btnAlertsPrevPageCk10.Click += async (_, _) =>
        {
            if (_alertsCurrentPageCk10 > 1)
                await LoadAlertsDataAsync_Ck10(_alertsCurrentPageCk10 - 1);
        };
        btnAlertsNextPageCk10.Click += async (_, _) =>
        {
            if (_alertsCurrentPageCk10 < _alertsTotalPagesCk10)
                await LoadAlertsDataAsync_Ck10(_alertsCurrentPageCk10 + 1);
        };
        btnAcknowledgeAlertCk10.Click += async (_, _) => await AcknowledgeSelectedAlertAsync_Ck10();

        btnRefreshProposalsCk10.Click += async (_, _) =>
        {
            await RefreshKnownAgentsForDryRunAsync_Ck10();
            await LoadDiskProposalsAsync_Ck10();
        };
        selDiskStatusFilterCk10.SelectedValueChanged += async (_, _) =>
        {
            if (_suppressDiskFilterReloadCk10)
                return;
            await LoadDiskProposalsAsync_Ck10();
        };
        txtDiskAgentFilterCk10.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await LoadDiskProposalsAsync_Ck10();
            }
        };
        selDryRunAgentCk10.SelectedValueChanged += (_, _) => UpdateSelectedDryRunAgentUi_Ck10();
        btnNewDryRunScanCk10.Click += async (_, _) => await TriggerNewDryRunScanAsync_Ck10();
        btnApproveProposalCk10.Click += async (_, _) => await ApproveSelectedProposalAsync_Ck10();
        btnRejectProposalCk10.Click += async (_, _) => await RejectSelectedProposalAsync_Ck10();
    }

    // [CK10] Chuyển đổi hiển thị giữa 3 màn hình và cập nhật highlight trên sidebar
    public void SwitchSection_Ck10(OperationsSectionCk10 section)
    {
        _activeSectionCk10 = section;

        pnlAlertsSectionCk10.Visible = section == OperationsSectionCk10.Alerts;
        pnlDiskSectionCk10.Visible = section == OperationsSectionCk10.DiskCleanup;
        pnlLogsSectionCk10.Visible = section == OperationsSectionCk10.Logs;

        StyleNavButton_Ck10(btnNavAlertsCk10, section == OperationsSectionCk10.Alerts);
        StyleNavButton_Ck10(btnNavDiskCleanupCk10, section == OperationsSectionCk10.DiskCleanup);
        StyleNavButton_Ck10(btnNavLogsCk10, section == OperationsSectionCk10.Logs);

        if (section == OperationsSectionCk10.Alerts)
            UpdateSidebarAlertBadge_Ck10(0);

        OnSectionActivated_Ck10(section);
    }

    // [CK10] Cập nhật badge đếm cảnh báo realtime trên thanh điều hướng bên trái
    private void UpdateSidebarAlertBadge_Ck10(int unreadCount)
    {
        _unreadRealtimeAlertsCk10 = Math.Max(0, unreadCount);
        if (badgeNavAlertDotCk10.IsDisposed)
            return;

        if (_unreadRealtimeAlertsCk10 > 0)
        {
            badgeNavAlertDotCk10.Text = $"{_unreadRealtimeAlertsCk10} cảnh báo mới";
            badgeNavAlertDotCk10.State = AntdUI.TState.Error;
        }
        else
        {
            badgeNavAlertDotCk10.Text = _activeSectionCk10 == OperationsSectionCk10.Alerts
                ? "Đang xem Cảnh báo"
                : "0 cảnh báo mới";
            badgeNavAlertDotCk10.State = AntdUI.TState.Default;
        }
    }

    // [CK10] Đồng bộ style nút active/inactive giống AgentsForm.StyleFilter
    private static void StyleNavButton_Ck10(AntdUI.Button button, bool selected)
    {
        button.DefaultBack = selected ? Color.FromArgb(232, 240, 255) : Color.White;
        button.DefaultBorderColor = selected ? Color.FromArgb(177, 204, 255) : Color.FromArgb(220, 228, 238);
        button.ForeColor = selected ? Color.FromArgb(29, 78, 216) : Color.FromArgb(90, 108, 132);
        button.BackHover = selected ? Color.FromArgb(220, 233, 255) : Color.FromArgb(246, 248, 252);
    }

    // [CK10] Đổ danh sách Agent vào dropdown quét Dry-run (đặt trạng thái lên đầu chuỗi để không bị che)
    private void PopulateKnownAgentsForDryRun_Ck10(IReadOnlyList<AgentSummary>? source = null)
    {
        var previousAgentId = ResolveSelectedDryRunAgentId_Ck10();
        selDryRunAgentCk10.Items.Clear();

        var agents = (source ?? _getKnownAgentsCk10?.Invoke() ?? [])
            .OrderByDescending(a => a.IsOnline)
            .ThenBy(a => a.AgentId, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _dryRunAgentsCk10 = agents;

        foreach (var agent in agents)
        {
            var label = agent.IsOnline
                ? $"● Online · {agent.AgentId} ({agent.Hostname})"
                : $"○ Offline · {agent.AgentId} ({agent.Hostname})";
            selDryRunAgentCk10.Items.Add(label);
        }

        if (agents.Count == 0)
        {
            selDryRunAgentCk10.SelectedIndex = -1;
            selDryRunAgentCk10.Text = "Chưa có Agent online";
            UpdateSelectedDryRunAgentUi_Ck10();
            return;
        }

        var preservedIndex = previousAgentId is null
            ? -1
            : agents.FindIndex(a => string.Equals(a.AgentId, previousAgentId, StringComparison.OrdinalIgnoreCase));
        selDryRunAgentCk10.SelectedIndex = preservedIndex >= 0 ? preservedIndex : 0;
        UpdateSelectedDryRunAgentUi_Ck10();
    }

    // [CK10] Gọi lại GetAgents qua SignalR để đồng bộ Agent mới online/offline cho Tab 2
    private async Task RefreshKnownAgentsForDryRunAsync_Ck10(CancellationToken ct = default)
    {
        IReadOnlyList<AgentSummary>? latest = null;
        if (_hubConnectionCk10 is { State: HubConnectionState.Connected })
        {
            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));
                latest = await _hubConnectionCk10.InvokeAsync<List<AgentSummary>>("GetAgents", timeoutCts.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Fallback sang danh sách cache từ Form1 nếu không gọi được GetAgents
            }
        }

        if (!IsDisposed)
            PopulateKnownAgentsForDryRun_Ck10(latest);
    }

    // [CK10] Lấy đúng AgentSummary đang chọn trong selDryRunAgentCk10
    private AgentSummary? GetSelectedDryRunAgent_Ck10()
    {
        var idx = selDryRunAgentCk10.SelectedIndex;
        if (idx >= 0 && idx < _dryRunAgentsCk10.Count)
            return _dryRunAgentsCk10[idx];

        var raw = selDryRunAgentCk10.Text?.Trim();
        if (string.IsNullOrWhiteSpace(raw) || raw.StartsWith("Chưa có", StringComparison.OrdinalIgnoreCase)
            || raw.StartsWith("Chọn Agent", StringComparison.OrdinalIgnoreCase))
            return null;

        return _dryRunAgentsCk10.FirstOrDefault(a =>
            raw.Contains(a.AgentId, StringComparison.OrdinalIgnoreCase));
    }

    // [CK10] Đồng bộ badge trạng thái Online (nhấp nháy Processing) / Offline (đứng yên) cạnh dropdown
    private void UpdateSelectedDryRunAgentUi_Ck10()
    {
        if (badgeDryRunAgentStatusCk10 is null || badgeDryRunAgentStatusCk10.IsDisposed)
            return;

        var agent = GetSelectedDryRunAgent_Ck10();
        if (agent is { IsOnline: true })
        {
            badgeDryRunAgentStatusCk10.Text = "Online";
            badgeDryRunAgentStatusCk10.State = AntdUI.TState.Processing;
            badgeDryRunAgentStatusCk10.ForeColor = Color.FromArgb(29, 78, 216);
        }
        else if (agent is { IsOnline: false })
        {
            badgeDryRunAgentStatusCk10.Text = "Offline";
            badgeDryRunAgentStatusCk10.State = AntdUI.TState.Default;
            badgeDryRunAgentStatusCk10.ForeColor = Color.FromArgb(100, 116, 139);
        }
        else
        {
            badgeDryRunAgentStatusCk10.Text = "—";
            badgeDryRunAgentStatusCk10.State = AntdUI.TState.Default;
            badgeDryRunAgentStatusCk10.ForeColor = Color.FromArgb(148, 163, 184);
        }

        UpdateActionButtonsState_Ck10();
    }

    // [CK10] Lấy AgentId sạch từ đối tượng đang chọn trong selDryRunAgentCk10
    private string? ResolveSelectedDryRunAgentId_Ck10() => GetSelectedDryRunAgent_Ck10()?.AgentId;

    // [CK10] Hiển thị chi tiết 1 AlertEventDto vào khung đọc bên dưới
    private void UpdateAlertDetailView_Ck10(AlertEventDto? alert)
    {
        _selectedAlertCk10 = alert;
        if (alert is null)
        {
            txtAlertDetailCk10.Text = "Chọn một dòng sự kiện cảnh báo ở bảng trên để xem thông tin chi tiết.";
        }
        else
        {
            var ackInfo = string.IsNullOrWhiteSpace(alert.AcknowledgedBy)
                ? "Chưa tiếp nhận"
                : $"{alert.AcknowledgedBy} lúc {alert.AcknowledgedAtUtc?.ToLocalTime():dd/MM/yyyy HH:mm:ss}";
            var resolvedInfo = alert.ResolvedAtUtc.HasValue
                ? alert.ResolvedAtUtc.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss")
                : "Chưa kết thúc";

            txtAlertDetailCk10.Text =
                $"EventId   : {alert.Id}\r\n" +
                $"Rule      : {alert.RuleName ?? "—"} ({alert.MetricType})\r\n" +
                $"Agent     : {alert.AgentId} ({alert.Hostname ?? "—"})\r\n" +
                $"Mức độ    : {alert.Severity} | Trạng thái: {alert.Status}\r\n" +
                $"Giá trị   : {alert.MetricValue:0.##} (Ngưỡng: {alert.ThresholdValue:0.##})\r\n" +
                $"Phát lúc  : {alert.FiredAtUtc.ToLocalTime():dd/MM/yyyy HH:mm:ss}\r\n" +
                $"Tiếp nhận : {ackInfo}\r\n" +
                $"Kết thúc  : {resolvedInfo}\r\n" +
                $"Tóm tắt   : {alert.Summary}";
        }

        UpdateActionButtonsState_Ck10();
    }

    // [CK10] Hiển thị chi tiết 1 DiskCleanupProposalDto và danh sách thư mục whitelist
    private void UpdateProposalDetailView_Ck10(DiskCleanupProposalDto? proposal)
    {
        _selectedProposalCk10 = proposal;
        clbProposalTargetsCk10.Items.Clear();

        if (proposal is null)
        {
            clbProposalTargetsCk10.HorizontalExtent = 0;
            lblDiskFreeBeforeValCk10.Text = "Trống trước: —";
            lblDiskEstReclaimValCk10.Text = "Dự kiến dọn: —";
            lblDiskActualReclaimValCk10.Text = "Thực tế đã dọn: —";
            lblProposalMetaCk10.Text = "Chọn một đề xuất ở bảng trên để xem thông tin phê duyệt HITL.";
        }
        else
        {
            lblDiskFreeBeforeValCk10.Text = $"Trống trước: {MetricsFormatter.FormatBytes(proposal.DiskFreeBytesBefore)}";
            lblDiskEstReclaimValCk10.Text = $"Dự kiến dọn: {MetricsFormatter.FormatBytes(proposal.EstimatedReclaimBytes)}";
            lblDiskActualReclaimValCk10.Text = proposal.ActualReclaimBytes.HasValue
                ? $"Thực tế đã dọn: {MetricsFormatter.FormatBytes(proposal.ActualReclaimBytes.Value)}"
                : "Thực tế đã dọn: Chưa chạy";

            var isPending = string.Equals(proposal.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase);
            var hasApprovedCache = _proposalApprovedTargetsCacheCk10.TryGetValue(proposal.ProposalId, out var approvedSet);
            var maxWidth = 0;

            foreach (var target in proposal.Targets)
            {
                var label = $"[{target.TargetKey}] {target.DisplayName} — {MetricsFormatter.FormatBytes(target.ReclaimableBytes)} ({target.FileCount} tệp) | {target.ResolvedPath}";
                var idx = clbProposalTargetsCk10.Items.Add(new ProposalTargetItemCk10(target, label));

                var shouldCheck = isPending
                    ? target.Exists && target.ReclaimableBytes > 0
                    : hasApprovedCache && approvedSet!.Contains(target.TargetKey);
                if (shouldCheck)
                    clbProposalTargetsCk10.SetItemChecked(idx, true);

                var itemWidth = TextRenderer.MeasureText(label, clbProposalTargetsCk10.Font).Width + S(44);
                if (itemWidth > maxWidth)
                    maxWidth = itemWidth;
            }
            clbProposalTargetsCk10.HorizontalExtent = maxWidth;

            var summaryText = !string.IsNullOrWhiteSpace(proposal.SummaryMessage)
                ? proposal.SummaryMessage
                : (_proposalSummaryCacheCk10.TryGetValue(proposal.ProposalId, out var cachedSummary)
                    ? cachedSummary
                    : null);

            lblProposalMetaCk10.Text =
                $"Proposal: {proposal.ProposalId:N}\n" +
                $"Agent: {proposal.AgentId} · Trạng thái: {proposal.Status}\n" +
                $"Tạo lúc: {proposal.CreatedAtUtc.ToLocalTime():dd/MM/yyyy HH:mm:ss}\n" +
                (!string.IsNullOrWhiteSpace(proposal.ApprovedBy)
                    ? $"Duyệt bởi: {proposal.ApprovedBy} ({proposal.ApprovedAtUtc?.ToLocalTime():dd/MM HH:mm})\n"
                    : string.Empty) +
                (!string.IsNullOrWhiteSpace(proposal.RejectedReason)
                    ? $"Lý do từ chối: {proposal.RejectedReason}\n"
                    : string.Empty) +
                (!string.IsNullOrWhiteSpace(summaryText)
                    ? $"Kết quả: {summaryText}"
                    : string.Empty);
        }

        UpdateActionButtonsState_Ck10();
    }

    // [CK10] Đồng bộ trạng thái bật/tắt nút hành động dựa trên cờ quyền UI (_canRunOperationsCk10) và dòng đang chọn
    private void UpdateActionButtonsState_Ck10()
    {
        var canAck = _canRunOperationsCk10
            && _selectedAlertCk10 is not null
            && string.Equals(_selectedAlertCk10.Status, "Firing", StringComparison.OrdinalIgnoreCase);
        btnAcknowledgeAlertCk10.Enabled = canAck;

        var isPendingProposal = _selectedProposalCk10 is not null
            && string.Equals(_selectedProposalCk10.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase);

        btnNewDryRunScanCk10.Enabled = _canRunOperationsCk10 && !_diskActionRunningCk10 && GetSelectedDryRunAgent_Ck10() is { IsOnline: true };
        btnApproveProposalCk10.Enabled = _canRunOperationsCk10 && isPendingProposal;
        btnRejectProposalCk10.Enabled = _canRunOperationsCk10 && isPendingProposal;
        txtRejectReasonCk10.Enabled = _canRunOperationsCk10 && isPendingProposal;
        clbProposalTargetsCk10.Enabled = _canRunOperationsCk10 && isPendingProposal;
    }

    // [CK10] Cập nhật thông báo thanh trạng thái dưới đáy cửa sổ
    private void SetOpsStatus_Ck10(string message, bool isError = false)
    {
        if (lblOpsStatusCk10.IsDisposed)
            return;

        lblOpsStatusCk10.Text = message;
        lblOpsStatusCk10.ForeColor = isError
            ? Color.FromArgb(185, 28, 28)
            : Color.FromArgb(97, 115, 139);
    }

    private static AntdUI.TState ResolveAlertSeverityState_Ck10(string? severity) => severity switch
    {
        "Critical" => AntdUI.TState.Error,
        "Warning" => AntdUI.TState.Warn,
        _ => AntdUI.TState.Processing
    };

    private static AntdUI.TState ResolveAlertStatusState_Ck10(string? status) => status switch
    {
        "Firing" => AntdUI.TState.Error,
        "Acknowledged" => AntdUI.TState.Warn,
        "Resolved" => AntdUI.TState.Success,
        _ => AntdUI.TState.Default
    };

    private static AntdUI.TState ResolveProposalStatusState_Ck10(string? status) => status switch
    {
        "PendingApproval" => AntdUI.TState.Warn,
        "Approved" => AntdUI.TState.Processing,
        "Completed" => AntdUI.TState.Success,
        "Failed" => AntdUI.TState.Error,
        _ => AntdUI.TState.Default
    };

    // [CK10] Bọc hiển thị 1 thư mục whitelist trong CheckedListBox
    private sealed record ProposalTargetItemCk10(DiskCleanupTargetDto Target, string Label)
    {
        public override string ToString() => Label;
    }

    // [CK10] Bước 1: Áp dụng phân quyền Role từ JWT (Admin / Operator / Viewer) lên toàn bộ nút tác động của UI
    public void ApplyRolePermissions_Ck10()
    {
        var perm = NetOpsRoleHelper.ResolvePermissions(_getCurrentAccessTokenCk10?.Invoke());
        _canRunOperationsCk10 = perm.CanRunCommands;

        badgeSidebarRoleCk10.Text = perm.DisplayRoleName;
        badgeSidebarRoleCk10.State = perm.IsAdmin
            ? AntdUI.TState.Success
            : perm.CanRunCommands
                ? AntdUI.TState.Processing
                : perm.CanReadMetrics
                    ? AntdUI.TState.Warn
                    : AntdUI.TState.Default;

        lblSidebarRoleDescCk10.Text = perm.CanRunCommands
            ? "Toàn quyền Cảnh báo (Ack), Duyệt dọn Disk HITL & Logs/SSH."
            : perm.CanReadMetrics
                ? "Chế độ Read-only (Viewer): Xem Cảnh báo, Rules & Logs/SSH; khóa nút tác động."
                : "Tài khoản chưa có Role NetOps hợp lệ.";

        // Ẩn rõ ràng các nút tác động đối với NetOpsViewer (hoặc tài khoản chưa đủ quyền RunCommands)
        btnAcknowledgeAlertCk10.Visible = perm.CanRunCommands;
        selDryRunAgentCk10.Visible = perm.CanRunCommands;
        badgeDryRunAgentStatusCk10.Visible = perm.CanRunCommands;
        btnNewDryRunScanCk10.Visible = perm.CanRunCommands;
        btnApproveProposalCk10.Visible = perm.CanRunCommands;
        btnRejectProposalCk10.Visible = perm.CanRunCommands;
        txtRejectReasonCk10.Visible = perm.CanRunCommands;

        lblAlertsRoleHintCk10.Text = perm.CanRunCommands
            ? "Quyền RunCommands: được xem danh sách, theo dõi realtime và bấm Acknowledge."
            : "Chế độ Viewer (Read-only): chỉ xem sự kiện/rules, nút Acknowledge đã được ẩn.";

        if (perm.CanRunCommands)
        {
            pnlDiskBannerCk10.Visible = true;
            pnlDiskLayoutCk10.RowStyles[0].Height = SF(40F);
            pnlDiskBannerCk10.Back = Color.FromArgb(239, 246, 255);
            pnlDiskBannerCk10.BorderColor = Color.FromArgb(191, 219, 254);
            lblDiskPermissionBannerCk10.ForeColor = Color.FromArgb(29, 78, 216);
            lblDiskPermissionBannerCk10.Text = "HITL Disk Cleanup (CK08/CK07): Duyệt chạy ngay lập tức hoặc từ chối (contract chưa hỗ trợ hẹn giờ chạy sau).";
        }
        else
        {
            pnlDiskBannerCk10.Visible = false;
            pnlDiskLayoutCk10.RowStyles[0].Height = 0F;
        }

        UpdateActionButtonsState_Ck10();
    }

    // [CK10] Bước 2: Khởi tạo OperationsCenterApiClient dùng chung trong suốt vòng đời cửa sổ
    private void InitializeApiClient_Ck10()
    {
        if (_apiClientCk10 is not null || string.IsNullOrWhiteSpace(_serverBaseUrlCk10) || _getValidTokenAsyncCk10 is null)
            return;

        _apiClientCk10 = new OperationsCenterApiClient(_serverBaseUrlCk10, _getValidTokenAsyncCk10);
    }

    // [CK10] Bước 2: Giải phóng OperationsCenterApiClient và hủy CancellationToken đang chạy khi đóng Form
    private void DisposeApiClient_Ck10()
    {
        _alertsLoadCtsCk10?.Cancel();
        _alertsLoadCtsCk10?.Dispose();
        _alertsLoadCtsCk10 = null;

        _diskLoadCtsCk10?.Cancel();
        _diskLoadCtsCk10?.Dispose();
        _diskLoadCtsCk10 = null;

        _apiClientCk10?.Dispose();
        _apiClientCk10 = null;
    }
    // [CK10] Bước 3 & Bước 4: Tự tải dữ liệu khi người dùng chuyển sang mục Alerts, DiskCleanup hoặc Logs
    private async void OnSectionActivated_Ck10(OperationsSectionCk10 section)
    {
        try
        {
            if (section == OperationsSectionCk10.Alerts)
            {
                await LoadAlertsDataAsync_Ck10(_alertsCurrentPageCk10);
            }
            else if (section == OperationsSectionCk10.DiskCleanup)
            {
                await RefreshKnownAgentsForDryRunAsync_Ck10();
                await LoadDiskProposalsAsync_Ck10();
            }
            else
            {
                await LoadLogsDataAsync_Ck10P2(_logsCurrentPageCk10P2); // [CK10]
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
                SetOpsStatus_Ck10($"Lỗi tải dữ liệu mục {section}: {ex.Message}", true);
        }
    }

    // [CK10] Bước 3: Tải song song sự kiện (lọc + phân trang), Alert Rules và tổng Firing/Acknowledged
    private async Task LoadAlertsDataAsync_Ck10(int page = 1, bool preserveSelection = false)
    {
        if (_apiClientCk10 is null)
        {
            SetOpsStatus_Ck10("Chưa có kết nối API tới Server.", true);
            return;
        }

        _alertsLoadCtsCk10?.Cancel();
        _alertsLoadCtsCk10?.Dispose();
        _alertsLoadCtsCk10 = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = _alertsLoadCtsCk10.Token;

        btnRefreshAlertsCk10.Loading = true;
        btnAlertsPrevPageCk10.Enabled = false;
        btnAlertsNextPageCk10.Enabled = false;

        try
        {
            var agentFilter = string.IsNullOrWhiteSpace(txtAlertAgentFilterCk10.Text)
                ? null
                : txtAlertAgentFilterCk10.Text.Trim();
            var statusFilter = NormalizeFilterAll_Ck10(selAlertStatusFilterCk10.Text);
            var severityFilter = NormalizeFilterAll_Ck10(selAlertSeverityFilterCk10.Text);
            var metricFilter = NormalizeFilterAll_Ck10(selAlertMetricFilterCk10.Text);

            var eventsTask = _apiClientCk10.GetAlertEventsAsync(
                agentFilter, statusFilter, severityFilter, metricFilter, page, AlertsPageSizeCk10, ct);
            var rulesTask = _apiClientCk10.GetAlertRulesAsync(ct);
            var firingCountTask = _apiClientCk10.GetAlertEventsAsync(
                agentFilter, status: "Firing", severity: null, metricType: null, page: 1, pageSize: 1, ct);
            var ackCountTask = _apiClientCk10.GetAlertEventsAsync(
                agentFilter, status: "Acknowledged", severity: null, metricType: null, page: 1, pageSize: 1, ct);

            await Task.WhenAll(eventsTask, rulesTask, firingCountTask, ackCountTask);
            if (IsDisposed || ct.IsCancellationRequested)
                return;

            var eventsRes = await eventsTask;
            var rulesRes = await rulesTask;
            var firingRes = await firingCountTask;
            var ackRes = await ackCountTask;

            _totalFiringAlertsCk10 = firingRes.IsSuccess && firingRes.Data is not null
                ? firingRes.Data.TotalCount
                : null;
            _totalAckAlertsCk10 = ackRes.IsSuccess && ackRes.Data is not null
                ? ackRes.Data.TotalCount
                : null;

            if (eventsRes.IsSuccess && eventsRes.Data is not null)
            {
                var previousId = preserveSelection ? _selectedAlertCk10?.Id : null;
                var paged = eventsRes.Data;
                _alertsCurrentPageCk10 = paged.Page;
                _alertsTotalPagesCk10 = Math.Max(1, (int)Math.Ceiling(paged.TotalCount / (double)paged.PageSize));
                _alertEventsCk10 = paged.Items.ToList();

                tblAlertEventsCk10.EmptyText = "Không có sự kiện cảnh báo nào khớp bộ lọc hiện tại.";
                tblAlertEventsCk10.DataSource = _alertEventsCk10;
                RestoreAlertSelection_Ck10(previousId);

                lblAlertEventsSummaryCk10.Text = $"Sự kiện cảnh báo ({paged.TotalCount} bản ghi)";
                lblAlertsPageInfoCk10.Text = $"Trang {_alertsCurrentPageCk10} / {_alertsTotalPagesCk10}";
                btnAlertsPrevPageCk10.Enabled = _alertsCurrentPageCk10 > 1;
                btnAlertsNextPageCk10.Enabled = _alertsCurrentPageCk10 < _alertsTotalPagesCk10;
            }
            else
            {
                _alertEventsCk10.Clear();
                tblAlertEventsCk10.EmptyText = eventsRes.ErrorMessage ?? "Không tải được sự kiện cảnh báo.";
                tblAlertEventsCk10.DataSource = new List<AlertEventDto>();
                UpdateAlertDetailView_Ck10(null);
                _alertsCurrentPageCk10 = 1;
                _alertsTotalPagesCk10 = 1;
                lblAlertsPageInfoCk10.Text = "Trang 1 / 1";
                lblAlertEventsSummaryCk10.Text = $"Sự kiện cảnh báo (Lỗi HTTP {eventsRes.StatusCode})";
                SetOpsStatus_Ck10(eventsRes.ErrorMessage ?? "Lỗi tải danh sách sự kiện cảnh báo.", true);
            }

            if (rulesRes.IsSuccess && rulesRes.Data is not null)
            {
                _alertRulesCk10 = rulesRes.Data;
                tblAlertRulesCk10.DataSource = _alertRulesCk10.ToList();
                lblAlertRulesSummaryCk10.Text = $"Quy tắc cảnh báo ({_alertRulesCk10.Count} rule · Chỉ đọc Prometheus YAML)";
            }
            else
            {
                _alertRulesCk10.Clear();
                tblAlertRulesCk10.DataSource = new List<AlertRuleInfoDto>();
                lblAlertRulesSummaryCk10.Text = $"Quy tắc cảnh báo (Prometheus tạm gián đoạn: {rulesRes.StatusCode})";
            }

            UpdateAlertKpis_Ck10();
            if (eventsRes.IsSuccess)
                SetOpsStatus_Ck10($"Đã tải {_alertEventsCk10.Count} sự kiện (trang {_alertsCurrentPageCk10}/{_alertsTotalPagesCk10}) và {_alertRulesCk10.Count} alert rule.");
        }
        catch (OperationCanceledException)
        {
            // Người dùng đổi bộ lọc liên tục hoặc đóng Form — bỏ qua request cũ
        }
        finally
        {
            if (!IsDisposed)
                btnRefreshAlertsCk10.Loading = false;
        }
    }

    // [CK10] Khôi phục dòng đang chọn sau khi nạp lại DataSource của tblAlertEventsCk10
    private void RestoreAlertSelection_Ck10(Guid? preferredId)
    {
        var idx = preferredId.HasValue
            ? _alertEventsCk10.FindIndex(x => x.Id == preferredId.Value)
            : -1;
        if (idx < 0 && _alertEventsCk10.Count > 0)
            idx = 0;

        tblAlertEventsCk10.SelectedIndex = idx >= 0 ? idx + 1 : -1;
        UpdateAlertDetailView_Ck10(idx >= 0 ? _alertEventsCk10[idx] : null);
    }

    // [CK10] Bước 3: Nhận sự kiện SignalR AlertNotification từ Form1 để cập nhật realtime đồng bộ bộ lọc & trang
    public void HandleRealtimeAlertNotification_Ck10(AlertNotificationDto notification)
    {
        if (IsDisposed)
            return;

        var incoming = notification.Alert;

        if (_activeSectionCk10 == OperationsSectionCk10.Alerts && _apiClientCk10 is not null)
        {
            _ = LoadAlertsDataAsync_Ck10(_alertsCurrentPageCk10, preserveSelection: true);
        }
        else if (_apiClientCk10 is null)
        {
            var existingIndex = _alertEventsCk10.FindIndex(x => x.Id == incoming.Id);
            if (existingIndex >= 0)
                _alertEventsCk10[existingIndex] = incoming;
            else
            {
                _alertEventsCk10.Insert(0, incoming);
                if (_alertEventsCk10.Count > AlertsPageSizeCk10)
                    _alertEventsCk10.RemoveRange(AlertsPageSizeCk10, _alertEventsCk10.Count - AlertsPageSizeCk10);
            }

            tblAlertEventsCk10.DataSource = _alertEventsCk10.ToList();
            RestoreAlertSelection_Ck10(_selectedAlertCk10?.Id);
            UpdateAlertKpis_Ck10();
        }

        badgeAlertsRealtimeCk10.Text = $"Realtime: {notification.EventType} · {incoming.AgentId}";
        badgeAlertsRealtimeCk10.State = string.Equals(notification.EventType, "Resolved", StringComparison.OrdinalIgnoreCase)
            ? AntdUI.TState.Success
            : string.Equals(notification.EventType, "Acknowledged", StringComparison.OrdinalIgnoreCase)
                ? AntdUI.TState.Warn
                : AntdUI.TState.Error;

        if (_activeSectionCk10 != OperationsSectionCk10.Alerts
            && string.Equals(notification.EventType, "Fired", StringComparison.OrdinalIgnoreCase))
        {
            UpdateSidebarAlertBadge_Ck10(_unreadRealtimeAlertsCk10 + 1);
        }

        SetOpsStatus_Ck10(
            $"SignalR [{notification.EventType}]: {incoming.RuleName ?? incoming.MetricType} ({incoming.AgentId}) — {incoming.Summary}",
            string.Equals(notification.EventType, "Fired", StringComparison.OrdinalIgnoreCase));
        // [CK10] CK09 tái sử dụng SignalR AlertNotification khi phát hiện SSH brute-force
        if (_activeSectionCk10 == OperationsSectionCk10.Logs
            && string.Equals(incoming.MetricType, "ssh_bruteforce", StringComparison.OrdinalIgnoreCase))
        {
            _ = LoadLogsDataAsync_Ck10P2(_logsCurrentPageCk10P2);
        }
    }

    // [CK10] Bước 3: Xác nhận tiếp nhận cảnh báo (Acknowledge) qua POST /api/alerts/events/{id}/acknowledge
    private async Task AcknowledgeSelectedAlertAsync_Ck10()
    {
        if (_acknowledgingAlertCk10 || _apiClientCk10 is null || !_canRunOperationsCk10 || _selectedAlertCk10 is null)
            return;

        if (!string.Equals(_selectedAlertCk10.Status, "Firing", StringComparison.OrdinalIgnoreCase))
        {
            SetOpsStatus_Ck10("Chỉ có thể Acknowledge sự kiện đang ở trạng thái Firing.");
            return;
        }

        _acknowledgingAlertCk10 = true;
        btnAcknowledgeAlertCk10.Loading = true;
        btnAcknowledgeAlertCk10.Enabled = false;

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var res = await _apiClientCk10.AcknowledgeAlertAsync(_selectedAlertCk10.Id, cts.Token);
            if (IsDisposed)
                return;

            if (!res.IsSuccess || res.Data is null)
            {
                SetOpsStatus_Ck10(res.ErrorMessage ?? "Không thể Acknowledge cảnh báo.", true);
                if (res.IsConflict)
                    await LoadAlertsDataAsync_Ck10(_alertsCurrentPageCk10);
                return;
            }

            var updated = res.Data;
            var idx = _alertEventsCk10.FindIndex(x => x.Id == updated.Id);
            if (idx >= 0)
                _alertEventsCk10[idx] = updated;

            tblAlertEventsCk10.DataSource = _alertEventsCk10.ToList();
            RestoreAlertSelection_Ck10(updated.Id);
            UpdateAlertKpis_Ck10();
            SetOpsStatus_Ck10($"Đã xác nhận tiếp nhận cảnh báo {updated.Id:N} bởi {updated.AcknowledgedBy}.");
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed) SetOpsStatus_Ck10("Yêu cầu Acknowledge quá thời gian chờ.", true);
        }
        finally
        {
            _acknowledgingAlertCk10 = false;
            if (!IsDisposed)
            {
                btnAcknowledgeAlertCk10.Loading = false;
                UpdateActionButtonsState_Ck10();
            }
        }
    }

    // [CK10] Helper cập nhật 3 thẻ KPI trên màn hình Cảnh báo (ưu tiên TotalCount toàn hệ thống)
    private void UpdateAlertKpis_Ck10()
    {
        lblKpiFiringCountCk10.Text = (_totalFiringAlertsCk10
            ?? _alertEventsCk10.Count(x => string.Equals(x.Status, "Firing", StringComparison.OrdinalIgnoreCase))).ToString();
        lblKpiAckCountCk10.Text = (_totalAckAlertsCk10
            ?? _alertEventsCk10.Count(x => string.Equals(x.Status, "Acknowledged", StringComparison.OrdinalIgnoreCase))).ToString();
        lblKpiRulesCountCk10.Text = _alertRulesCk10.Count.ToString();
    }

    private static string? NormalizeFilterAll_Ck10(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || string.Equals(value.Trim(), "All", StringComparison.OrdinalIgnoreCase))
            return null;
        return value.Trim();
    }

    // [CK10] Bước 4: Tải danh sách đề xuất dọn Disk từ GET /api/disk-cleanup/proposals (xử lý êm ái 403 cho Viewer)
    private async Task LoadDiskProposalsAsync_Ck10()
    {
        if (_apiClientCk10 is null)
        {
            SetOpsStatus_Ck10("Chưa có kết nối API tới Server.", true);
            return;
        }

        _diskLoadCtsCk10?.Cancel();
        _diskLoadCtsCk10?.Dispose();
        _diskLoadCtsCk10 = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = _diskLoadCtsCk10.Token;

        btnRefreshProposalsCk10.Loading = true;
        try
        {
            var agentFilter = string.IsNullOrWhiteSpace(txtDiskAgentFilterCk10.Text)
                ? null
                : txtDiskAgentFilterCk10.Text.Trim();
            var statusFilter = NormalizeFilterAll_Ck10(selDiskStatusFilterCk10.Text);

            var res = await _apiClientCk10.GetDiskCleanupProposalsAsync(agentFilter, statusFilter, limit: 50, ct);
            if (IsDisposed || ct.IsCancellationRequested)
                return;

            if (res.IsForbidden)
            {
                _diskProposalsCk10.Clear();
                tblDiskProposalsCk10.EmptyText = "Tài khoản NetOpsViewer không có quyền RunCommands để truy cập danh sách đề xuất dọn Disk (HTTP 403).";
                tblDiskProposalsCk10.DataSource = new List<DiskCleanupProposalDto>();
                UpdateProposalDetailView_Ck10(null);
                lblProposalsSummaryCk10.Text = "Danh sách đề xuất dọn Disk (Bị giới hạn quyền Viewer - 403)";
                SetOpsStatus_Ck10("Chế độ Read-only (Viewer): Server từ chối truy cập đề xuất dọn Disk (403 Forbidden).", false);
                return;
            }

            if (!res.IsSuccess || res.Data is null)
            {
                _diskProposalsCk10.Clear();
                tblDiskProposalsCk10.EmptyText = res.ErrorMessage ?? "Không tải được danh sách đề xuất dọn Disk.";
                tblDiskProposalsCk10.DataSource = new List<DiskCleanupProposalDto>();
                UpdateProposalDetailView_Ck10(null);
                lblProposalsSummaryCk10.Text = $"Danh sách đề xuất dọn Disk (Lỗi HTTP {res.StatusCode})";
                SetOpsStatus_Ck10(res.ErrorMessage ?? "Không tải được danh sách đề xuất dọn Disk.", true);
                return;
            }

            var previousId = _selectedProposalCk10?.ProposalId;
            _diskProposalsCk10 = res.Data;
            tblDiskProposalsCk10.EmptyText = "Chưa có đề xuất dọn Disk nào khớp bộ lọc.";
            tblDiskProposalsCk10.DataSource = _diskProposalsCk10.ToList();

            var selectedIndex = previousId.HasValue
                ? _diskProposalsCk10.FindIndex(p => p.ProposalId == previousId.Value)
                : (_diskProposalsCk10.Count > 0 ? 0 : -1);
            if (selectedIndex < 0 && _diskProposalsCk10.Count > 0)
                selectedIndex = 0;

            tblDiskProposalsCk10.SelectedIndex = selectedIndex >= 0 ? selectedIndex + 1 : -1;
            UpdateProposalDetailView_Ck10(selectedIndex >= 0 ? _diskProposalsCk10[selectedIndex] : null);

            lblProposalsSummaryCk10.Text = $"Danh sách đề xuất dọn Disk ({_diskProposalsCk10.Count} đề xuất)";
            SetOpsStatus_Ck10($"Đã tải {_diskProposalsCk10.Count} đề xuất dọn Disk.");
        }
        catch (OperationCanceledException)
        {
            // Bỏ qua khi người dùng bấm tải lại hoặc đóng cửa sổ
        }
        finally
        {
            if (!IsDisposed)
                btnRefreshProposalsCk10.Loading = false;
        }
    }

    // [CK10] Bước 4: Khởi tạo quét Dry-run mới qua SignalR Hub RequestDiskCleanupDryRun (chờ Agent tối đa 30s)
    private async Task TriggerNewDryRunScanAsync_Ck10()
    {
        if (_diskActionRunningCk10 || !_canRunOperationsCk10)
            return;

        if (_hubConnectionCk10 is null || _hubConnectionCk10.State != HubConnectionState.Connected)
        {
            SetOpsStatus_Ck10("SignalR chưa kết nối, không thể gửi lệnh quét Dry-run.", true);
            return;
        }

        var selectedAgent = GetSelectedDryRunAgent_Ck10();
        if (selectedAgent is null)
        {
            SetOpsStatus_Ck10("Vui lòng chọn một Agent ở ô bên cạnh để quét Dry-run.", true);
            return;
        }

        if (!selectedAgent.IsOnline)
        {
            SetOpsStatus_Ck10($"Agent {selectedAgent.AgentId} hiện đang Offline, không thể quét Dry-run.", true);
            return;
        }

        var agentId = selectedAgent.AgentId;

        _diskActionRunningCk10 = true;
        btnNewDryRunScanCk10.Loading = true;
        SetDiskButtonsBusy_Ck10(true);
        SetOpsStatus_Ck10($"Đang gửi yêu cầu quét Dry-run xuống Agent {agentId}...");

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(35));
            var created = await _hubConnectionCk10.InvokeAsync<DiskCleanupProposalDto>(
                "RequestDiskCleanupDryRun",
                agentId,
                true,
                cts.Token);

            if (IsDisposed)
                return;

            _selectedProposalCk10 = created;
            _suppressDiskFilterReloadCk10 = true;
            try
            {
                if (selDiskStatusFilterCk10.SelectedIndex != 0 && selDiskStatusFilterCk10.SelectedIndex != 1)
                    selDiskStatusFilterCk10.SelectedIndex = 0;
                if (!string.IsNullOrWhiteSpace(txtDiskAgentFilterCk10.Text)
                    && !string.Equals(txtDiskAgentFilterCk10.Text.Trim(), created.AgentId, StringComparison.OrdinalIgnoreCase))
                {
                    txtDiskAgentFilterCk10.Text = string.Empty;
                }
            }
            finally
            {
                _suppressDiskFilterReloadCk10 = false;
            }
            await LoadDiskProposalsAsync_Ck10();
            SetOpsStatus_Ck10(
                $"Đã tạo đề xuất Dry-run {created.ProposalId:N} cho {created.AgentId} (ước tính giải phóng {MetricsFormatter.FormatBytes(created.EstimatedReclaimBytes)}).");
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
                SetOpsStatus_Ck10($"Quét Dry-run thất bại: {ex.Message}", true);
        }
        finally
        {
            _diskActionRunningCk10 = false;
            if (!IsDisposed)
            {
                btnNewDryRunScanCk10.Loading = false;
                SetDiskButtonsBusy_Ck10(false);
            }
        }
    }

    // [CK10] Bước 4: Xác nhận HITL và gọi POST /api/disk-cleanup/proposals/{id}/approve thực thi ngay lập tức
    private async Task ApproveSelectedProposalAsync_Ck10()
    {
        if (_diskActionRunningCk10 || _apiClientCk10 is null || !_canRunOperationsCk10 || _selectedProposalCk10 is null)
            return;

        if (!string.Equals(_selectedProposalCk10.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase))
        {
            SetOpsStatus_Ck10("Chỉ có thể phê duyệt đề xuất đang ở trạng thái PendingApproval.");
            return;
        }

        var selectedItems = clbProposalTargetsCk10.CheckedItems.OfType<ProposalTargetItemCk10>().ToList();
        if (selectedItems.Count == 0)
        {
            MessageBox.Show(this, "Vui lòng tích chọn ít nhất 1 thư mục rác hợp lệ trong danh sách whitelist.", "HITL Validation");
            return;
        }

        var selectedKeys = selectedItems.Select(x => x.Target.TargetKey).ToList();
        var selectedBytes = selectedItems.Sum(x => x.Target.ReclaimableBytes);

        var confirm = MessageBox.Show(
            this,
            $"Xác nhận phê duyệt dọn Disk (HITL Runbook)?\n\n" +
            $"• Agent: {_selectedProposalCk10.AgentId}\n" +
            $"• Số mục whitelist đã chọn: {selectedKeys.Count}\n" +
            $"• Dung lượng dự kiến giải phóng: {MetricsFormatter.FormatBytes(selectedBytes)}\n" +
            $"• Chế độ thực thi: Chạy ngay lập tức (contract chưa có hẹn giờ).\n\n" +
            $"Các tệp rác hợp lệ trong các thư mục đã chọn sẽ bị xóa vĩnh viễn.",
            "Confirm Disk Cleanup (CK08/CK10)",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning);

        if (confirm != DialogResult.Yes)
            return;

        _diskActionRunningCk10 = true;
        btnApproveProposalCk10.Loading = true;
        SetDiskButtonsBusy_Ck10(true);
        SetOpsStatus_Ck10($"Đang phê duyệt và chờ Agent {_selectedProposalCk10.AgentId} dọn rác...");

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(70));
            var res = await _apiClientCk10.ApproveDiskCleanupProposalAsync(_selectedProposalCk10.ProposalId, selectedKeys, cts.Token);
            if (IsDisposed)
                return;

            if (!res.IsSuccess || res.Data is null)
            {
                SetOpsStatus_Ck10(res.ErrorMessage ?? "Phê duyệt dọn Disk thất bại.", true);
                if (res.IsConflict)
                    await LoadDiskProposalsAsync_Ck10();
                return;
            }

            _proposalApprovedTargetsCacheCk10[res.Data.ProposalId] = new HashSet<string>(selectedKeys, StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(res.Data.SummaryMessage))
                _proposalSummaryCacheCk10[res.Data.ProposalId] = res.Data.SummaryMessage.Trim();

            _selectedProposalCk10 = res.Data;
            await LoadDiskProposalsAsync_Ck10();
            var detailSuffix = string.IsNullOrWhiteSpace(res.Data.SummaryMessage)
                ? $"đã giải phóng {MetricsFormatter.FormatBytes(res.Data.ActualReclaimBytes ?? 0)}."
                : res.Data.SummaryMessage;
            SetOpsStatus_Ck10($"Hoàn tất dọn Disk ({res.Data.Status}) — {detailSuffix}");
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed) SetOpsStatus_Ck10("Thao tác Approve bị quá thời gian chờ.", true);
        }
        finally
        {
            _diskActionRunningCk10 = false;
            if (!IsDisposed)
            {
                btnApproveProposalCk10.Loading = false;
                SetDiskButtonsBusy_Ck10(false);
            }
        }
    }

    // [CK10] Bước 4: Gọi POST /api/disk-cleanup/proposals/{id}/reject kèm lý do từ chối
    private async Task RejectSelectedProposalAsync_Ck10()
    {
        if (_diskActionRunningCk10 || _apiClientCk10 is null || !_canRunOperationsCk10 || _selectedProposalCk10 is null)
            return;

        if (!string.Equals(_selectedProposalCk10.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase))
        {
            SetOpsStatus_Ck10("Chỉ có thể từ chối đề xuất đang ở trạng thái PendingApproval.");
            return;
        }

        var confirm = MessageBox.Show(
            this,
            $"Xác nhận TỪ CHỐI đề xuất {_selectedProposalCk10.ProposalId:N} của Agent {_selectedProposalCk10.AgentId}?",
            "Reject Disk Cleanup Proposal",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);

        if (confirm != DialogResult.Yes)
            return;

        _diskActionRunningCk10 = true;
        btnRejectProposalCk10.Loading = true;
        SetDiskButtonsBusy_Ck10(true);

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var res = await _apiClientCk10.RejectDiskCleanupProposalAsync(
                _selectedProposalCk10.ProposalId,
                txtRejectReasonCk10.Text,
                cts.Token);

            if (IsDisposed)
                return;

            if (!res.IsSuccess || res.Data is null)
            {
                SetOpsStatus_Ck10(res.ErrorMessage ?? "Không thể từ chối đề xuất.", true);
                if (res.IsConflict)
                    await LoadDiskProposalsAsync_Ck10();
                return;
            }

            txtRejectReasonCk10.Text = string.Empty;
            _selectedProposalCk10 = res.Data;
            await LoadDiskProposalsAsync_Ck10();
            SetOpsStatus_Ck10($"Đã từ chối đề xuất {res.Data.ProposalId:N}.");
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed) SetOpsStatus_Ck10("Yêu cầu Reject bị quá thời gian chờ.", true);
        }
        finally
        {
            _diskActionRunningCk10 = false;
            if (!IsDisposed)
            {
                btnRejectProposalCk10.Loading = false;
                SetDiskButtonsBusy_Ck10(false);
            }
        }
    }

    // [CK10] Khóa tạm các nút HITL trong lúc đang thực thi Dry-run / Approve / Reject
    private void SetDiskButtonsBusy_Ck10(bool busy)
    {
        if (busy)
        {
            btnNewDryRunScanCk10.Enabled = false;
            btnApproveProposalCk10.Enabled = false;
            btnRejectProposalCk10.Enabled = false;
        }
        else
        {
            UpdateActionButtonsState_Ck10();
        }
    }
}
// === [CK10] END ===

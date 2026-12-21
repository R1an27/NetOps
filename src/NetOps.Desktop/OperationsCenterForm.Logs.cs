// === [CK10 - LOGS UI] START ===
// File: OperationsCenterForm.Logs.cs
// Vai trò: Giao diện (UI) đầy đủ cho Tab 3 - Logs tập trung & Cảnh báo IP SSH Brute-force (CK09 - Đợt 2).
// Lưu ý: File này tách riêng dạng partial class để KHÔNG làm xô lệch tọa độ dòng Bước 1-4 trong OperationsCenterForm.cs.
//        Chỉ chứa phần thiết kế UI, DPI scaling, helper thuần giao diện và các hàm stub "// TODO [CK10]"
//        để bạn tự nối logic REST API (Bước 5 & Bước 6 trong tài liệu CK10).

using NetOps.Shared;

namespace NetOps.Desktop;

public partial class OperationsCenterForm
{
    // [CK10] Biến trạng thái UI cho Tab Logs (CK09)
    private AgentLogEntryDto? _selectedLogEntryCk10P2; // [CK10]
    private int _logsCurrentPageCk10P2 = 1; // [CK10]
    private int _logsTotalPagesCk10P2 = 1; // [CK10]
    private bool _suppressLogFilterReloadCk10P2; // [CK10]
    private const int LogsPageSizeCk10P2 = 50; // [CK10]

    private CancellationTokenSource? _logsLoadCtsCk10P2; // [CK10]
    private List<AgentLogEntryDto> _logEntriesCk10P2 = new(); // [CK10]
    private List<SshBruteForceSuspectDto> _sshSuspectsCk10P2 = new(); // [CK10]

    // [CK10] Banner phân quyền & chính sách đọc Logs
    private AntdUI.Panel pnlLogsBannerCk10P2 = null!; // [CK10]
    private AntdUI.Badge badgeLogsPolicyCk10P2 = null!; // [CK10]
    private AntdUI.Label lblLogsRoleHintCk10P2 = null!; // [CK10]

    // [CK10] 5 thẻ KPI thống kê Logs (khớp GET /api/logs/summary)
    private TableLayoutPanel pnlLogsKpiRowCk10P2 = null!; // [CK10]
    private AntdUI.Label lblKpiLogWarnCk10P2 = null!; // [CK10]
    private AntdUI.Label lblKpiLogErrorCk10P2 = null!; // [CK10]
    private AntdUI.Label lblKpiLogCritCk10P2 = null!; // [CK10]
    private AntdUI.Label lblKpiLogSshFailCk10P2 = null!; // [CK10]
    private AntdUI.Label lblKpiLogFlaggedIpCk10P2 = null!; // [CK10]

    // [CK10] Thanh bộ lọc 2 hàng (khớp query params GET /api/logs, /ssh-suspects, /summary)
    private AntdUI.Panel pnlLogsFilterCk10P2 = null!; // [CK10]
    private AntdUI.Input txtLogAgentFilterCk10P2 = null!; // [CK10]
    private AntdUI.Select selLogLevelFilterCk10P2 = null!; // [CK10]
    private AntdUI.Input txtLogSourceFilterCk10P2 = null!; // [CK10]
    private AntdUI.Input txtLogSourceIpFilterCk10P2 = null!; // [CK10]
    private AntdUI.Select selLogSshFilterCk10P2 = null!; // [CK10]
    private AntdUI.Input txtLogSearchFilterCk10P2 = null!; // [CK10]
    private AntdUI.Select selLogTimeRangeCk10P2 = null!; // [CK10]
    private AntdUI.Select selLogSshThresholdCk10P2 = null!; // [CK10]
    private AntdUI.Button btnClearLogFiltersCk10P2 = null!; // [CK10]
    private AntdUI.Button btnRefreshLogsCk10P2 = null!; // [CK10]

    // [CK10] Bảng Logs tập trung đa máy (AgentLogEntryDto) + phân trang
    private AntdUI.Panel pnlLogEntriesCardCk10P2 = null!; // [CK10]
    private AntdUI.Label lblLogEntriesSummaryCk10P2 = null!; // [CK10]
    private AntdUI.Button btnQuickFilterFlaggedSshCk10P2 = null!; // [CK10]
    private AntdUI.Button btnLogsPrevPageCk10P2 = null!; // [CK10]
    private AntdUI.Label lblLogsPageInfoCk10P2 = null!; // [CK10]
    private AntdUI.Button btnLogsNextPageCk10P2 = null!; // [CK10]
    private AntdUI.Table tblLogEntriesCk10P2 = null!; // [CK10]

    // [CK10] Hàng dưới: Chi tiết dòng log (trái) & IP nghi vấn SSH Brute-force (phải)
    private TableLayoutPanel pnlLogsBottomGridCk10P2 = null!; // [CK10]
    private AntdUI.Panel pnlLogDetailCardCk10P2 = null!; // [CK10]
    private AntdUI.Label lblLogDetailTitleCk10P2 = null!; // [CK10]
    private AntdUI.Button btnFilterBySelectedIpCk10P2 = null!; // [CK10]
    private TextBox txtLogDetailCk10P2 = null!; // [CK10]
    private AntdUI.Panel pnlSshSuspectsCardCk10P2 = null!; // [CK10]
    private AntdUI.Label lblSshSuspectsSummaryCk10P2 = null!; // [CK10]
    private AntdUI.Badge badgeSshSuspectsWindowCk10P2 = null!; // [CK10]
    private AntdUI.Table tblSshSuspectsCk10P2 = null!; // [CK10]

    // [CK10] Màn hình 3 hoàn chỉnh: Gom Logs tập trung & tự bắt IP SSH Brute-force (CK09)
    private Panel BuildLogsSection_Ck10P2()
    {
        var section = new Panel
        {
            Name = "pnlLogsSectionCk10",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            BackColor = Color.Transparent,
            Visible = false
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Margin = new Padding(0),
            BackColor = Color.Transparent
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(36F)));  // Banner chính sách quyền
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(74F)));  // 5 thẻ KPI
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(98F)));  // Bộ lọc 2 hàng
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 54F));       // Bảng log đa máy
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 46F));       // Chi tiết + IP SSH Brute-force

        // 1. Banner chính sách quyền đọc Logs
        pnlLogsBannerCk10P2 = new AntdUI.Panel
        {
            Name = "pnlLogsBannerCk10P2",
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

        badgeLogsPolicyCk10P2 = new AntdUI.Badge
        {
            Name = "badgeLogsPolicyCk10P2",
            Text = "Logs CK09 · ReadMetrics (REST)",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(21, 35, 57),
            State = AntdUI.TState.Processing,
            Gap = 5,
            DotRatio = 0.25F
        };

        lblLogsRoleHintCk10P2 = new AntdUI.Label
        {
            Name = "lblLogsRoleHintCk10P2",
            Text = "Đang kiểm tra quyền ReadMetrics (Admin/Operator/Viewer đều xem được Logs & SSH Brute-force).",
            Dock = DockStyle.Fill,
            Margin = new Padding(S(8), 0, 0, 0),
            Font = new Font("Segoe UI", 8.5F),
            ForeColor = Color.FromArgb(95, 112, 135),
            TextAlign = ContentAlignment.MiddleRight,
            TextMultiLine = false,
            AutoEllipsis = true
        };

        bannerLayout.Controls.Add(badgeLogsPolicyCk10P2, 0, 0);
        bannerLayout.Controls.Add(lblLogsRoleHintCk10P2, 1, 0);
        pnlLogsBannerCk10P2.Controls.Add(bannerLayout);

        // 2. Hàng 5 thẻ KPI thống kê (GET /api/logs/summary)
        pnlLogsKpiRowCk10P2 = new TableLayoutPanel
        {
            Name = "pnlLogsKpiRowCk10P2",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, S(8)),
            ColumnCount = 9,
            RowCount = 1,
            BackColor = Color.Transparent
        };
        pnlLogsKpiRowCk10P2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20F));
        pnlLogsKpiRowCk10P2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(8F)));
        pnlLogsKpiRowCk10P2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20F));
        pnlLogsKpiRowCk10P2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(8F)));
        pnlLogsKpiRowCk10P2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20F));
        pnlLogsKpiRowCk10P2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(8F)));
        pnlLogsKpiRowCk10P2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20F));
        pnlLogsKpiRowCk10P2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(8F)));
        pnlLogsKpiRowCk10P2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20F));
        pnlLogsKpiRowCk10P2.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        pnlLogsKpiRowCk10P2.Controls.Add(
            CreateKpiCard_Ck10("WARNING", "0", Color.FromArgb(217, 119, 6), out lblKpiLogWarnCk10P2), 0, 0);
        pnlLogsKpiRowCk10P2.Controls.Add(
            CreateKpiCard_Ck10("ERROR", "0", Color.FromArgb(234, 88, 12), out lblKpiLogErrorCk10P2), 2, 0);
        pnlLogsKpiRowCk10P2.Controls.Add(
            CreateKpiCard_Ck10("CRITICAL", "0", Color.FromArgb(220, 38, 38), out lblKpiLogCritCk10P2), 4, 0);
        pnlLogsKpiRowCk10P2.Controls.Add(
            CreateKpiCard_Ck10("SSH AUTH FAIL", "0", Color.FromArgb(124, 58, 237), out lblKpiLogSshFailCk10P2), 6, 0);
        pnlLogsKpiRowCk10P2.Controls.Add(
            CreateKpiCard_Ck10("IP BỊ ĐÁNH DẤU", "0", Color.FromArgb(185, 28, 28), out lblKpiLogFlaggedIpCk10P2), 8, 0);

        // 3. Thanh bộ lọc 2 hàng
        pnlLogsFilterCk10P2 = new AntdUI.Panel
        {
            Name = "pnlLogsFilterCk10P2",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, S(8)),
            Padding = new Padding(S(10), S(6), S(10), S(6)),
            Back = Color.White,
            Radius = 10,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(220, 228, 238)
        };
        var filterOuter = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        filterOuter.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(34F)));
        filterOuter.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(6F)));
        filterOuter.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(34F)));

        // Hàng 2a: Agent, Level, Source, Source IP, SSH Filter
        var filterRow1 = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 5,
            RowCount = 1,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        filterRow1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24F));
        filterRow1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(124F)));
        filterRow1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24F));
        filterRow1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24F));
        filterRow1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(154F)));
        filterRow1.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        txtLogAgentFilterCk10P2 = CreateLogInput_Ck10P2("txtLogAgentFilterCk10P2", "Agent ID (trống = tất cả)...", S(8));
        selLogLevelFilterCk10P2 = CreateLogSelect_Ck10P2("selLogLevelFilterCk10P2", ["All", "Warning", "Error", "Critical"], 0, S(8));
        txtLogSourceFilterCk10P2 = CreateLogInput_Ck10P2("txtLogSourceFilterCk10P2", "Nguồn log (vd: sshd, System)...", S(8));
        txtLogSourceIpFilterCk10P2 = CreateLogInput_Ck10P2("txtLogSourceIpFilterCk10P2", "IP nguồn (khớp chính xác)...", S(8));
        selLogSshFilterCk10P2 = CreateLogSelect_Ck10P2("selLogSshFilterCk10P2", ["Tất cả log", "Chỉ SSH Fail", "Không phải SSH"], 0, 0);

        filterRow1.Controls.Add(txtLogAgentFilterCk10P2, 0, 0);
        filterRow1.Controls.Add(selLogLevelFilterCk10P2, 1, 0);
        filterRow1.Controls.Add(txtLogSourceFilterCk10P2, 2, 0);
        filterRow1.Controls.Add(txtLogSourceIpFilterCk10P2, 3, 0);
        filterRow1.Controls.Add(selLogSshFilterCk10P2, 4, 0);

        // Hàng 2b: Search, Time Range, Threshold, Xóa lọc, Tải lại
        var filterRow2 = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 5,
            RowCount = 1,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        filterRow2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        filterRow2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(152F)));
        filterRow2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(136F)));
        filterRow2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(92F)));
        filterRow2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(102F)));
        filterRow2.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        txtLogSearchFilterCk10P2 = CreateLogInput_Ck10P2("txtLogSearchFilterCk10P2", "Tìm từ khóa trong Message, Source hoặc IP (Enter để lọc)...", S(8));
        selLogTimeRangeCk10P2 = CreateLogSelect_Ck10P2(
            "selLogTimeRangeCk10P2",
            ["15 phút", "1 giờ (60p)", "6 giờ", "24 giờ", "Tất cả thời gian"],
            1,
            S(8));
        selLogSshThresholdCk10P2 = CreateLogSelect_Ck10P2(
            "selLogSshThresholdCk10P2",
            ["Ngưỡng: 5 lần", "Ngưỡng: 3 lần", "Ngưỡng: 10 lần", "Ngưỡng: 20 lần"],
            0,
            S(8));

        btnClearLogFiltersCk10P2 = new AntdUI.Button
        {
            Name = "btnClearLogFiltersCk10P2",
            Text = "Xóa lọc",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, S(8), 0),
            Radius = 7,
            Cursor = Cursors.Hand,
            BorderWidth = 1F,
            DefaultBack = Color.FromArgb(248, 250, 252),
            DefaultBorderColor = Color.FromArgb(207, 216, 229),
            ForeColor = Color.FromArgb(51, 65, 85),
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold)
        };

        btnRefreshLogsCk10P2 = new AntdUI.Button
        {
            Name = "btnRefreshLogsCk10P2",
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

        filterRow2.Controls.Add(txtLogSearchFilterCk10P2, 0, 0);
        filterRow2.Controls.Add(selLogTimeRangeCk10P2, 1, 0);
        filterRow2.Controls.Add(selLogSshThresholdCk10P2, 2, 0);
        filterRow2.Controls.Add(btnClearLogFiltersCk10P2, 3, 0);
        filterRow2.Controls.Add(btnRefreshLogsCk10P2, 4, 0);

        filterOuter.Controls.Add(filterRow1, 0, 0);
        filterOuter.Controls.Add(filterRow2, 0, 2);
        pnlLogsFilterCk10P2.Controls.Add(filterOuter);

        // 4. Card bảng Logs tập trung (AgentLogEntryDto)
        pnlLogEntriesCardCk10P2 = new AntdUI.Panel
        {
            Name = "pnlLogEntriesCardCk10P2",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, S(8)),
            Padding = new Padding(S(14), S(10), S(14), S(10)),
            Back = Color.White,
            Radius = 10,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(220, 228, 238)
        };
        var entriesCardLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        entriesCardLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(34F)));
        entriesCardLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var entriesToolbar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 5,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, S(6)),
            BackColor = Color.White
        };
        entriesToolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        entriesToolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(148F)));
        entriesToolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(74F)));
        entriesToolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(92F)));
        entriesToolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(72F)));
        entriesToolbar.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        lblLogEntriesSummaryCk10P2 = new AntdUI.Label
        {
            Name = "lblLogEntriesSummaryCk10P2",
            Text = "Nhật ký tập trung (0 bản ghi)",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(21, 35, 57),
            TextMultiLine = false
        };

        btnQuickFilterFlaggedSshCk10P2 = new AntdUI.Button
        {
            Name = "btnQuickFilterFlaggedSshCk10P2",
            Text = "Chỉ xem SSH Fail",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, S(10), 0),
            Radius = 6,
            Cursor = Cursors.Hand,
            BorderWidth = 1F,
            DefaultBack = Color.FromArgb(254, 242, 242),
            DefaultBorderColor = Color.FromArgb(254, 202, 202),
            ForeColor = Color.FromArgb(185, 28, 28),
            BackHover = Color.FromArgb(254, 226, 226),
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold)
        };

        btnLogsPrevPageCk10P2 = CreatePagerButton_Ck10("btnLogsPrevPageCk10P2", "‹ Trước");
        lblLogsPageInfoCk10P2 = new AntdUI.Label
        {
            Name = "lblLogsPageInfoCk10P2",
            Text = "Trang 1 / 1",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 8.5F),
            ForeColor = Color.FromArgb(100, 116, 139),
            TextAlign = ContentAlignment.MiddleCenter,
            TextMultiLine = false
        };
        btnLogsNextPageCk10P2 = CreatePagerButton_Ck10("btnLogsNextPageCk10P2", "Sau ›");

        entriesToolbar.Controls.Add(lblLogEntriesSummaryCk10P2, 0, 0);
        entriesToolbar.Controls.Add(btnQuickFilterFlaggedSshCk10P2, 1, 0);
        entriesToolbar.Controls.Add(btnLogsPrevPageCk10P2, 2, 0);
        entriesToolbar.Controls.Add(lblLogsPageInfoCk10P2, 3, 0);
        entriesToolbar.Controls.Add(btnLogsNextPageCk10P2, 4, 0);

        tblLogEntriesCk10P2 = new AntdUI.Table
        {
            Name = "tblLogEntriesCk10P2",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            EmptyText = "Đang tải dữ liệu log từ Server..."
        };

        entriesCardLayout.Controls.Add(entriesToolbar, 0, 0);
        entriesCardLayout.Controls.Add(tblLogEntriesCk10P2, 0, 1);
        pnlLogEntriesCardCk10P2.Controls.Add(entriesCardLayout);

        // 5. Hàng dưới: Trái = Chi tiết dòng log (44%) | Phải = IP nghi vấn SSH Brute-force (56%)
        pnlLogsBottomGridCk10P2 = new TableLayoutPanel
        {
            Name = "pnlLogsBottomGridCk10P2",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            ColumnCount = 3,
            RowCount = 1,
            BackColor = Color.Transparent
        };
        pnlLogsBottomGridCk10P2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44F));
        pnlLogsBottomGridCk10P2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(10F)));
        pnlLogsBottomGridCk10P2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56F));
        pnlLogsBottomGridCk10P2.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        // 5a. Card chi tiết dòng log đang chọn
        pnlLogDetailCardCk10P2 = new AntdUI.Panel
        {
            Name = "pnlLogDetailCardCk10P2",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Padding = new Padding(S(14), S(10), S(14), S(10)),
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
        detailLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(30F)));
        detailLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var detailHeader = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, S(4)),
            BackColor = Color.White
        };
        detailHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        detailHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(96F)));
        detailHeader.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        lblLogDetailTitleCk10P2 = new AntdUI.Label
        {
            Name = "lblLogDetailTitleCk10P2",
            Text = "Chi tiết dòng log đang chọn",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(21, 35, 57),
            TextMultiLine = false
        };

        btnFilterBySelectedIpCk10P2 = new AntdUI.Button
        {
            Name = "btnFilterBySelectedIpCk10P2",
            Text = "Lọc IP này",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Radius = 6,
            Cursor = Cursors.Hand,
            BorderWidth = 1F,
            DefaultBack = Color.FromArgb(239, 246, 255),
            DefaultBorderColor = Color.FromArgb(191, 219, 254),
            ForeColor = Color.FromArgb(29, 78, 216),
            BackHover = Color.FromArgb(219, 234, 254),
            Font = new Font("Segoe UI", 8.25F, FontStyle.Bold),
            Enabled = false
        };

        detailHeader.Controls.Add(lblLogDetailTitleCk10P2, 0, 0);
        detailHeader.Controls.Add(btnFilterBySelectedIpCk10P2, 1, 0);

        txtLogDetailCk10P2 = new TextBox
        {
            Name = "txtLogDetailCk10P2",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.FromArgb(248, 250, 253),
            ForeColor = Color.FromArgb(30, 41, 59),
            Font = new Font("Consolas", 9F),
            Text = "Chọn một dòng log ở bảng trên để xem đầy đủ nội dung, nguồn và thông tin IP."
        };

        detailLayout.Controls.Add(detailHeader, 0, 0);
        detailLayout.Controls.Add(txtLogDetailCk10P2, 0, 1);
        pnlLogDetailCardCk10P2.Controls.Add(detailLayout);

        // 5b. Card bảng IP nghi vấn SSH Brute-force (SshBruteForceSuspectDto)
        pnlSshSuspectsCardCk10P2 = new AntdUI.Panel
        {
            Name = "pnlSshSuspectsCardCk10P2",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Padding = new Padding(S(14), S(10), S(14), S(10)),
            Back = Color.White,
            Radius = 10,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(220, 228, 238)
        };
        var suspectsLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        suspectsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(30F)));
        suspectsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var suspectsHeader = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, S(4)),
            BackColor = Color.White
        };
        suspectsHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        suspectsHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(164F)));
        suspectsHeader.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        lblSshSuspectsSummaryCk10P2 = new AntdUI.Label
        {
            Name = "lblSshSuspectsSummaryCk10P2",
            Text = "IP nghi vấn SSH Brute-force (0 IP)",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(185, 28, 28),
            TextMultiLine = false
        };

        badgeSshSuspectsWindowCk10P2 = new AntdUI.Badge
        {
            Name = "badgeSshSuspectsWindowCk10P2",
            Text = "Cửa sổ: 60p · ≥ 5 lần",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 8.25F, FontStyle.Bold),
            ForeColor = Color.FromArgb(100, 116, 139),
            State = AntdUI.TState.Warn,
            Gap = 5,
            DotRatio = 0.25F
        };

        suspectsHeader.Controls.Add(lblSshSuspectsSummaryCk10P2, 0, 0);
        suspectsHeader.Controls.Add(badgeSshSuspectsWindowCk10P2, 1, 0);

        tblSshSuspectsCk10P2 = new AntdUI.Table
        {
            Name = "tblSshSuspectsCk10P2",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            EmptyText = "Không có IP nào dò mật khẩu SSH trong cửa sổ đang chọn. Click 1 dòng để lọc log IP đó."
        };

        suspectsLayout.Controls.Add(suspectsHeader, 0, 0);
        suspectsLayout.Controls.Add(tblSshSuspectsCk10P2, 0, 1);
        pnlSshSuspectsCardCk10P2.Controls.Add(suspectsLayout);

        pnlLogsBottomGridCk10P2.Controls.Add(pnlLogDetailCardCk10P2, 0, 0);
        pnlLogsBottomGridCk10P2.Controls.Add(pnlSshSuspectsCardCk10P2, 2, 0);

        layout.Controls.Add(pnlLogsBannerCk10P2, 0, 0);
        layout.Controls.Add(pnlLogsKpiRowCk10P2, 0, 1);
        layout.Controls.Add(pnlLogsFilterCk10P2, 0, 2);
        layout.Controls.Add(pnlLogEntriesCardCk10P2, 0, 3);
        layout.Controls.Add(pnlLogsBottomGridCk10P2, 0, 4);

        section.Controls.Add(layout);

        ConfigureLogsTables_Ck10P2();
        WireLogsUiEvents_Ck10P2();
        section.VisibleChanged += (_, _) =>
        {
            if (section.Visible)
                ApplyLogsRoleBanner_Ck10P2();
        };
        FormClosed += (_, _) => DisposeLogsResources_Ck10P2();

        return section;
    }

    // [CK10] Helper tạo ô Input lọc Logs đồng bộ giao diện Alerts/Disk
    private static AntdUI.Input CreateLogInput_Ck10P2(string name, string placeholder, int rightMargin) => new()
    {
        Name = name,
        Dock = DockStyle.Fill,
        Margin = new Padding(0, 0, rightMargin, 0),
        Radius = 7,
        BorderColor = Color.FromArgb(207, 216, 229),
        BorderActive = Color.FromArgb(37, 99, 235),
        PlaceholderText = placeholder,
        PlaceholderColor = Color.FromArgb(121, 135, 155),
        AllowClear = true
    };

    // [CK10] Helper tạo dropdown Select lọc Logs
    private static AntdUI.Select CreateLogSelect_Ck10P2(string name, object[] items, int defaultIndex, int rightMargin)
    {
        var sel = new AntdUI.Select
        {
            Name = name,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, rightMargin, 0),
            Radius = 7,
            ListAutoWidth = false
        };
        sel.Items.AddRange(items);
        if (items.Length > 0)
            sel.SelectedIndex = defaultIndex;
        return sel;
    }

    // [CK10] Cấu hình cột cho 2 bảng AntdUI.Table khớp 100% DTO thực tế của CK09 (LogContracts.cs)
    private void ConfigureLogsTables_Ck10P2()
    {
        // 1. Bảng nhật ký tập trung (AgentLogEntryDto)
        tblLogEntriesCk10P2.AutoSizeColumnsMode = AntdUI.ColumnsMode.Auto;
        tblLogEntriesCk10P2.Columns.Add(new AntdUI.Column(nameof(AgentLogEntryDto.OccurredAtUtc), "THỜI GIAN")
        {
            Width = "13%",
            Ellipsis = true,
            Render = (value, _, _) => value is DateTime dt ? dt.ToLocalTime().ToString("dd/MM HH:mm:ss") : "—"
        });
        tblLogEntriesCk10P2.Columns.Add(new AntdUI.Column(nameof(AgentLogEntryDto.Level), "MỨC ĐỘ")
        {
            Width = "10%",
            Render = (value, _, _) =>
            {
                var lvl = value?.ToString() ?? "Warning";
                return new AntdUI.CellBadge(ResolveLogLevelState_Ck10P2(lvl), lvl);
            }
        });
        tblLogEntriesCk10P2.Columns.Add(new AntdUI.Column(nameof(AgentLogEntryDto.AgentId), "AGENT")
        {
            Width = "13%",
            Ellipsis = true
        });
        tblLogEntriesCk10P2.Columns.Add(new AntdUI.Column(nameof(AgentLogEntryDto.Source), "NGUỒN")
        {
            Width = "12%",
            Ellipsis = true
        });
        tblLogEntriesCk10P2.Columns.Add(new AntdUI.Column(nameof(AgentLogEntryDto.SourceIp), "IP / SSH")
        {
            Width = "16%",
            Ellipsis = true,
            Render = (_, record, _) =>
            {
                if (record is AgentLogEntryDto entry && entry.IsSshAuthFailure)
                {
                    var label = string.IsNullOrWhiteSpace(entry.SourceIp) ? "SSH FAIL" : $"SSH · {entry.SourceIp}";
                    return new AntdUI.CellBadge(AntdUI.TState.Error, label);
                }

                var ip = record is AgentLogEntryDto e ? e.SourceIp : null;
                return string.IsNullOrWhiteSpace(ip) ? "—" : ip;
            }
        });
        tblLogEntriesCk10P2.Columns.Add(new AntdUI.Column(nameof(AgentLogEntryDto.Message), "NỘI DUNG LOG")
        {
            Width = "36%",
            Ellipsis = true
        });

        // 2. Bảng IP nghi vấn SSH Brute-force (SshBruteForceSuspectDto)
        tblSshSuspectsCk10P2.AutoSizeColumnsMode = AntdUI.ColumnsMode.Auto;
        tblSshSuspectsCk10P2.Columns.Add(new AntdUI.Column(nameof(SshBruteForceSuspectDto.IsFlagged), "TRẠNG THÁI")
        {
            Width = "18%",
            Render = (value, _, _) => value is true
                ? new AntdUI.CellBadge(AntdUI.TState.Error, "BRUTE-FORCE")
                : new AntdUI.CellBadge(AntdUI.TState.Warn, "Theo dõi")
        });
        tblSshSuspectsCk10P2.Columns.Add(new AntdUI.Column(nameof(SshBruteForceSuspectDto.SourceIp), "IP NGUỒN")
        {
            Width = "21%",
            Ellipsis = true
        });
        tblSshSuspectsCk10P2.Columns.Add(new AntdUI.Column(nameof(SshBruteForceSuspectDto.AgentId), "MÁY MỤC TIÊU")
        {
            Width = "21%",
            Ellipsis = true,
            Render = (_, record, _) => record is SshBruteForceSuspectDto s
                ? (string.IsNullOrWhiteSpace(s.Hostname) ? s.AgentId : $"{s.AgentId} ({s.Hostname})")
                : "—"
        });
        tblSshSuspectsCk10P2.Columns.Add(new AntdUI.Column(nameof(SshBruteForceSuspectDto.FailureCount), "THẤT BẠI")
        {
            Width = "14%",
            Render = (_, record, _) => record is SshBruteForceSuspectDto s
                ? $"{s.FailureCount} / {s.WindowMinutes}p"
                : "—"
        });
        tblSshSuspectsCk10P2.Columns.Add(new AntdUI.Column(nameof(SshBruteForceSuspectDto.LastAttemptUtc), "LẦN CUỐI")
        {
            Width = "26%",
            Ellipsis = true,
            Render = (value, _, _) => value is DateTime dt ? dt.ToLocalTime().ToString("dd/MM HH:mm:ss") : "—"
        });
    }

    // [CK10] Gắn sự kiện UI thuần túy cho Tab Logs (gọi hàm stub LoadLogsDataAsync_Ck10P2)
    private void WireLogsUiEvents_Ck10P2()
    {
        tblLogEntriesCk10P2.CellClick += (_, e) =>
        {
            if (e.Record is AgentLogEntryDto entry)
                UpdateLogDetailView_Ck10P2(entry);
        };
        tblLogEntriesCk10P2.CellFocused += (_, e) =>
        {
            if (e.Record is AgentLogEntryDto entry)
                UpdateLogDetailView_Ck10P2(entry);
        };

        tblSshSuspectsCk10P2.CellClick += async (_, e) =>
        {
            if (e.Record is not SshBruteForceSuspectDto suspect)
                return;

            _suppressLogFilterReloadCk10P2 = true;
            try
            {
                txtLogAgentFilterCk10P2.Text = suspect.AgentId;
                txtLogSourceIpFilterCk10P2.Text = suspect.SourceIp;
                txtLogSourceFilterCk10P2.Text = string.Empty;
                txtLogSearchFilterCk10P2.Text = string.Empty;
                selLogLevelFilterCk10P2.SelectedIndex = 0; // All
                selLogSshFilterCk10P2.SelectedIndex = 1;   // Chỉ SSH Fail
            }
            finally
            {
                _suppressLogFilterReloadCk10P2 = false;
            }
            await LoadLogsDataAsync_Ck10P2(1);
        };

        btnFilterBySelectedIpCk10P2.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_selectedLogEntryCk10P2?.SourceIp))
                return;

            txtLogSourceIpFilterCk10P2.Text = _selectedLogEntryCk10P2.SourceIp;
            await LoadLogsDataAsync_Ck10P2(1);
        };

        btnQuickFilterFlaggedSshCk10P2.Click += async (_, _) =>
        {
            _suppressLogFilterReloadCk10P2 = true;
            try
            {
                selLogSshFilterCk10P2.SelectedIndex = 1;
            }
            finally
            {
                _suppressLogFilterReloadCk10P2 = false;
            }
            await LoadLogsDataAsync_Ck10P2(1);
        };

        btnClearLogFiltersCk10P2.Click += async (_, _) =>
        {
            ResetLogFilters_Ck10P2();
            await LoadLogsDataAsync_Ck10P2(1);
        };

        btnRefreshLogsCk10P2.Click += async (_, _) => await LoadLogsDataAsync_Ck10P2(1);

        foreach (var sel in new[] { selLogLevelFilterCk10P2, selLogSshFilterCk10P2, selLogTimeRangeCk10P2, selLogSshThresholdCk10P2 })
        {
            sel.SelectedValueChanged += async (_, _) =>
            {
                if (_suppressLogFilterReloadCk10P2)
                    return;
                await LoadLogsDataAsync_Ck10P2(1);
            };
        }

        foreach (var input in new[] { txtLogAgentFilterCk10P2, txtLogSourceFilterCk10P2, txtLogSourceIpFilterCk10P2, txtLogSearchFilterCk10P2 })
        {
            input.KeyDown += async (_, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    await LoadLogsDataAsync_Ck10P2(1);
                }
            };
        }

        btnLogsPrevPageCk10P2.Click += async (_, _) =>
        {
            if (_logsCurrentPageCk10P2 > 1)
                await LoadLogsDataAsync_Ck10P2(_logsCurrentPageCk10P2 - 1);
        };
        btnLogsNextPageCk10P2.Click += async (_, _) =>
        {
            if (_logsCurrentPageCk10P2 < _logsTotalPagesCk10P2)
                await LoadLogsDataAsync_Ck10P2(_logsCurrentPageCk10P2 + 1);
        };
    }

    // [CK10] Cập nhật banner phân quyền Tab Logs theo JWT Role (cả 3 role đều có ReadMetrics)
    private void ApplyLogsRoleBanner_Ck10P2()
    {
        var perm = NetOpsRoleHelper.ResolvePermissions(_getCurrentAccessTokenCk10?.Invoke());
        if (perm.CanReadMetrics)
        {
            badgeLogsPolicyCk10P2.Text = $"Logs CK09 · {perm.DisplayRoleName} (ReadMetrics)";
            badgeLogsPolicyCk10P2.State = perm.IsAdmin ? AntdUI.TState.Success : AntdUI.TState.Processing;
            lblLogsRoleHintCk10P2.Text = "Tải qua REST (GET /api/logs*). IP SSH ≥ 5 lần/5p tự đẩy Alert Critical qua SignalR Tab 1.";
        }
        else
        {
            badgeLogsPolicyCk10P2.Text = $"Logs CK09 · {perm.DisplayRoleName}";
            badgeLogsPolicyCk10P2.State = AntdUI.TState.Warn;
            lblLogsRoleHintCk10P2.Text = "Tài khoản chưa có Role NetOps hợp lệ — Server sẽ trả HTTP 403 khi gọi /api/logs.";
        }
    }

    // [CK10] Hiển thị chi tiết 1 AgentLogEntryDto vào khung đọc bên trái
    private void UpdateLogDetailView_Ck10P2(AgentLogEntryDto? entry)
    {
        _selectedLogEntryCk10P2 = entry;
        btnFilterBySelectedIpCk10P2.Enabled = !string.IsNullOrWhiteSpace(entry?.SourceIp);

        if (entry is null)
        {
            txtLogDetailCk10P2.Text = "Chọn một dòng log ở bảng trên để xem đầy đủ nội dung, nguồn và thông tin IP.";
            return;
        }

        var sshTag = entry.IsSshAuthFailure ? "CÓ (SSH Auth Failure)" : "Không";
        txtLogDetailCk10P2.Text =
            $"Log ID    : {entry.Id}\r\n" +
            $"Agent     : {entry.AgentId} ({entry.Hostname ?? "—"})\r\n" +
            $"Mức độ    : {entry.Level} | Nguồn: {entry.Source}\r\n" +
            $"IP nguồn  : {entry.SourceIp ?? "—"} | Nghi vấn SSH: {sshTag}\r\n" +
            $"Phát sinh : {entry.OccurredAtUtc.ToLocalTime():dd/MM/yyyy HH:mm:ss} (UTC: {entry.OccurredAtUtc:HH:mm:ss})\r\n" +
            $"Ghi DB lúc: {entry.IngestedAtUtc.ToLocalTime():dd/MM/yyyy HH:mm:ss}\r\n" +
            $"────────────────────────────────────────\r\n" +
            $"{entry.Message}";
    }

    // [CK10] Đặt lại toàn bộ bộ lọc mà không phát sinh 4 lần reload trùng nhau
    private void ResetLogFilters_Ck10P2()
    {
        _suppressLogFilterReloadCk10P2 = true;
        try
        {
            txtLogAgentFilterCk10P2.Text = string.Empty;
            txtLogSourceFilterCk10P2.Text = string.Empty;
            txtLogSourceIpFilterCk10P2.Text = string.Empty;
            txtLogSearchFilterCk10P2.Text = string.Empty;
            selLogLevelFilterCk10P2.SelectedIndex = 0;
            selLogSshFilterCk10P2.SelectedIndex = 0;
            selLogTimeRangeCk10P2.SelectedIndex = 1;
            selLogSshThresholdCk10P2.SelectedIndex = 0;
        }
        finally
        {
            _suppressLogFilterReloadCk10P2 = false;
        }
    }

    // [CK10] Ánh xạ Level log sang trạng thái màu Badge của AntdUI
    private static AntdUI.TState ResolveLogLevelState_Ck10P2(string? level) => level switch
    {
        "Critical" => AntdUI.TState.Error,
        "Error" => AntdUI.TState.Error,
        "Warning" => AntdUI.TState.Warn,
        _ => AntdUI.TState.Default
    };

    // [CK10-P2] Bước 6: Tải song song GET /api/logs, /api/logs/summary và /api/logs/ssh-suspects
    private async Task LoadLogsDataAsync_Ck10P2(int page = 1)
    {
        if (_apiClientCk10 is null)
        {
            SetOpsStatus_Ck10("Chưa có kết nối API tới Server (hoàn thành Bước 2 trước).", true);
            return;
        }

        _logsLoadCtsCk10P2?.Cancel();
        _logsLoadCtsCk10P2?.Dispose();
        _logsLoadCtsCk10P2 = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = _logsLoadCtsCk10P2.Token;

        btnRefreshLogsCk10P2.Loading = true;
        btnLogsPrevPageCk10P2.Enabled = false;
        btnLogsNextPageCk10P2.Enabled = false;

        try
        {
            var agentFilter = string.IsNullOrWhiteSpace(txtLogAgentFilterCk10P2.Text) ? null : txtLogAgentFilterCk10P2.Text.Trim();
            var levelFilter = ResolveLogLevelFilter_Ck10P2(selLogLevelFilterCk10P2.Text);
            var sourceFilter = string.IsNullOrWhiteSpace(txtLogSourceFilterCk10P2.Text) ? null : txtLogSourceFilterCk10P2.Text.Trim();
            var sourceIpFilter = string.IsNullOrWhiteSpace(txtLogSourceIpFilterCk10P2.Text) ? null : txtLogSourceIpFilterCk10P2.Text.Trim();
            var searchFilter = string.IsNullOrWhiteSpace(txtLogSearchFilterCk10P2.Text) ? null : txtLogSearchFilterCk10P2.Text.Trim();
            bool? sshFilter = selLogSshFilterCk10P2.SelectedIndex switch
            {
                1 => true,
                2 => false,
                _ => null
            };
            var (windowMinutes, fromUtc) = ResolveLogTimeRange_Ck10P2(selLogTimeRangeCk10P2.SelectedIndex);
            var threshold = ResolveLogThreshold_Ck10P2(selLogSshThresholdCk10P2.SelectedIndex);
            var windowLabel = FormatLogWindowLabel_Ck10P2(windowMinutes);

            badgeSshSuspectsWindowCk10P2.Text = $"Cửa sổ: {windowLabel} · ≥ {threshold} lần";

            var logsTask = _apiClientCk10.GetAgentLogsAsync(
                agentFilter, levelFilter, sourceFilter, sourceIpFilter, sshFilter, searchFilter,
                fromUtc, toUtc: null, page, LogsPageSizeCk10P2, ct);
            var summaryTask = _apiClientCk10.GetLogSummaryAsync(agentFilter, windowMinutes, threshold, ct);
            var suspectsTask = _apiClientCk10.GetSshBruteForceSuspectsAsync(agentFilter, windowMinutes, threshold, ct);

            await Task.WhenAll(logsTask, summaryTask, suspectsTask);
            if (IsDisposed || ct.IsCancellationRequested)
                return;

            var logsRes = await logsTask;
            var summaryRes = await summaryTask;
            var suspectsRes = await suspectsTask;

            // 1. Xử lý bảng Logs tập trung
            if (logsRes.IsSuccess && logsRes.Data is not null)
            {
                var paged = logsRes.Data;
                _logsCurrentPageCk10P2 = paged.Page;
                _logsTotalPagesCk10P2 = Math.Max(1, (int)Math.Ceiling(paged.TotalCount / (double)paged.PageSize));
                _logEntriesCk10P2 = paged.Items.ToList();

                tblLogEntriesCk10P2.EmptyText = "Không có dòng log nào khớp bộ lọc hiện tại.";
                tblLogEntriesCk10P2.DataSource = _logEntriesCk10P2;
                tblLogEntriesCk10P2.SelectedIndex = _logEntriesCk10P2.Count > 0 ? 1 : -1;
                UpdateLogDetailView_Ck10P2(_logEntriesCk10P2.FirstOrDefault());

                lblLogEntriesSummaryCk10P2.Text = $"Nhật ký tập trung ({paged.TotalCount} bản ghi)";
                lblLogsPageInfoCk10P2.Text = $"Trang {_logsCurrentPageCk10P2} / {_logsTotalPagesCk10P2}";
                btnLogsPrevPageCk10P2.Enabled = _logsCurrentPageCk10P2 > 1;
                btnLogsNextPageCk10P2.Enabled = _logsCurrentPageCk10P2 < _logsTotalPagesCk10P2;
            }
            else
            {
                _logEntriesCk10P2.Clear();
                tblLogEntriesCk10P2.EmptyText = logsRes.IsForbidden
                    ? "Tài khoản hiện tại không có quyền ReadMetrics để đọc Logs (HTTP 403)."
                    : logsRes.StatusCode == 503
                        ? "Server chưa sẵn sàng PostgreSQL cho CK09 Logs (HTTP 503)."
                        : logsRes.ErrorMessage ?? "Không tải được danh sách logs.";
                tblLogEntriesCk10P2.DataSource = new List<AgentLogEntryDto>();
                UpdateLogDetailView_Ck10P2(null);
                lblLogEntriesSummaryCk10P2.Text = $"Nhật ký tập trung (Lỗi HTTP {logsRes.StatusCode})";
                SetOpsStatus_Ck10(logsRes.ErrorMessage ?? "Không tải được logs từ Server.", true);
            }

            // 2. Xử lý 5 thẻ KPI thống kê (GET /api/logs/summary)
            if (summaryRes.IsSuccess && summaryRes.Data is not null)
            {
                var s = summaryRes.Data;
                lblKpiLogWarnCk10P2.Text = s.WarningCount.ToString();
                lblKpiLogErrorCk10P2.Text = s.ErrorCount.ToString();
                lblKpiLogCritCk10P2.Text = s.CriticalCount.ToString();
                lblKpiLogSshFailCk10P2.Text = s.SshFailureCount.ToString();
                lblKpiLogFlaggedIpCk10P2.Text = s.FlaggedIpCount.ToString();
            }

            // 3. Xử lý bảng IP nghi vấn SSH Brute-force (GET /api/logs/ssh-suspects)
            if (suspectsRes.IsSuccess && suspectsRes.Data is not null)
            {
                _sshSuspectsCk10P2 = suspectsRes.Data;
                var flaggedCount = _sshSuspectsCk10P2.Count(x => x.IsFlagged);
                tblSshSuspectsCk10P2.EmptyText = "Không có IP nào dò mật khẩu SSH trong cửa sổ đang chọn.";
                tblSshSuspectsCk10P2.DataSource = _sshSuspectsCk10P2.ToList();
                lblSshSuspectsSummaryCk10P2.Text = $"IP nghi vấn SSH Brute-force ({flaggedCount} bị đánh dấu / {_sshSuspectsCk10P2.Count} IP)";
                badgeSshSuspectsWindowCk10P2.State = flaggedCount > 0 ? AntdUI.TState.Error : AntdUI.TState.Success;
            }
            else
            {
                _sshSuspectsCk10P2.Clear();
                tblSshSuspectsCk10P2.EmptyText = suspectsRes.ErrorMessage ?? "Không tải được danh sách IP SSH.";
                tblSshSuspectsCk10P2.DataSource = new List<SshBruteForceSuspectDto>();
                lblSshSuspectsSummaryCk10P2.Text = $"IP nghi vấn SSH (Lỗi HTTP {suspectsRes.StatusCode})";
            }

            if (logsRes.IsSuccess)
                SetOpsStatus_Ck10($"Đã tải {_logEntriesCk10P2.Count} log (trang {_logsCurrentPageCk10P2}/{_logsTotalPagesCk10P2}) và {_sshSuspectsCk10P2.Count} IP SSH (cửa sổ {windowLabel}).");
        }
        catch (OperationCanceledException)
        {
            // Bỏ qua request cũ khi người dùng đổi bộ lọc liên tục hoặc đóng Form
        }
        finally
        {
            if (!IsDisposed)
                btnRefreshLogsCk10P2.Loading = false;
        }
    }

    // [CK10-P2] Bước 6: Hủy & giải phóng CancellationTokenSource của Tab Logs khi đóng Form
    private void DisposeLogsResources_Ck10P2()
    {
        _logsLoadCtsCk10P2?.Cancel();
        _logsLoadCtsCk10P2?.Dispose();
        _logsLoadCtsCk10P2 = null;
    }

    // [CK10-P2] Helper đọc giá trị các bộ lọc UI sang query params CK09
    private static string? ResolveLogLevelFilter_Ck10P2(string? text) =>
        string.IsNullOrWhiteSpace(text) || string.Equals(text.Trim(), "All", StringComparison.OrdinalIgnoreCase)
            ? null
            : text.Trim();

    private static (int WindowMinutes, DateTime? FromUtc) ResolveLogTimeRange_Ck10P2(int selectedIndex)
    {
        var now = DateTime.UtcNow;
        return selectedIndex switch
        {
            0 => (15, now.AddMinutes(-15)),
            1 => (60, now.AddMinutes(-60)),
            2 => (360, now.AddMinutes(-360)),
            3 => (1440, now.AddMinutes(-1440)),
            _ => (1440, null)
        };
    }

    private static int ResolveLogThreshold_Ck10P2(int selectedIndex) => selectedIndex switch
    {
        1 => 3,
        2 => 10,
        3 => 20,
        _ => 5
    };

    private static string FormatLogWindowLabel_Ck10P2(int windowMinutes) =>
        windowMinutes >= 60 && windowMinutes % 60 == 0
            ? $"{windowMinutes / 60} giờ"
            : $"{windowMinutes}p";
}
// === [CK10 - LOGS UI] END ===

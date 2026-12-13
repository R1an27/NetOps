// === [CK05] START ===
// File: CommandOutputCompareForm.cs
// Vai trò: Cửa sổ pop-up độc lập xem lại lịch sử lệnh đã chạy, xem chi tiết Output lưu từ Server (CK04, tối đa 128 KB)
//          và đối chiếu song song (side-by-side) Output giữa 2 lần chạy (Khung A vs Khung B).

using NetOps.Shared;

namespace NetOps.Desktop;

/// <summary>
/// [CK05] Cửa sổ xem lịch sử lệnh và đối chiếu Output song song (Khung A vs Khung B).
/// </summary>
public class CommandOutputCompareForm : AntdUI.Window
{
    // [CK05] Controls phần đầu cửa sổ và bộ lọc
    private AntdUI.PageHeader titleBar = null!; // [CK05]
    private AntdUI.Panel pnlFilterBarCk05 = null!; // [CK05]
    private AntdUI.Input txtSearchHistory = null!; // [CK05]
    private AntdUI.Select selOsFilter = null!; // [CK05]
    private AntdUI.Select selStatusFilter = null!; // [CK05]
    private AntdUI.Button btnRefreshHistory = null!; // [CK05]

    // [CK05] Controls bảng lịch sử lệnh, thanh xem nhanh lệnh đầy đủ (Option 1) và điều hướng trang
    private AntdUI.Panel pnlHistoryCardCk05 = null!; // [CK05]
    private AntdUI.Label lblHistorySummary = null!; // [CK05]
    private AntdUI.Button btnPinLeft = null!; // [CK05]
    private AntdUI.Button btnPinRight = null!; // [CK05]
    private AntdUI.Button btnPrevPage = null!; // [CK05]
    private AntdUI.Label lblPageInfo = null!; // [CK05]
    private AntdUI.Button btnNextPage = null!; // [CK05]
    private AntdUI.Table tblHistory = null!; // [CK05]
    private AntdUI.Panel pnlCommandPreviewCk05 = null!; // [CK05]
    private AntdUI.Label lblCommandPreviewTitleCk05 = null!; // [CK05]
    private TextBox txtSelectedCommandPreview = null!; // [CK05]
    private AntdUI.Button btnCopySelectedCommandCk05 = null!; // [CK05]

    // [CK05] Controls khu vực đối chiếu Output song song (Khung A vs Khung B)
    private TableLayoutPanel pnlCompareGridCk05 = null!; // [CK05]
    private AntdUI.Label lblLeftMeta = null!; // [CK05]
    private AntdUI.Badge badgeLeftStatus = null!; // [CK05]
    private AntdUI.Button btnCopyLeft = null!; // [CK05]
    private RichTextBox rtbOutputLeft = null!; // [CK05]
    private AntdUI.Label lblRightMeta = null!; // [CK05]
    private AntdUI.Badge badgeRightStatus = null!; // [CK05]
    private AntdUI.Button btnCopyRight = null!; // [CK05]
    private RichTextBox rtbOutputRight = null!; // [CK05]

    // [CK05] Controls thanh trạng thái chân trang
    private TableLayoutPanel pnlCompareFooterCk05 = null!; // [CK05]
    private AntdUI.Label lblCompareSummary = null!; // [CK05]
    private AntdUI.Label lblHighlightDiffCk05 = null!; // [CK05]
    private AntdUI.Switch swtHighlightDiff = null!; // [CK05]
    private AntdUI.Button btnCloseCompare = null!; // [CK05]

    // [CK05] Hàm hỗ trợ scale kích thước theo DPI màn hình (chuẩn 96 DPI)
    private int S(int px) => (int)Math.Round(px * (DeviceDpi / 96F)); // [CK05]
    private float SF(float px) => px * (DeviceDpi / 96F); // [CK05]

    // [CK05] Constructor mặc định cho phép mở Dialog kiểm tra UI trước khi nối API client ở Bước 5
    public CommandOutputCompareForm()
    {
        InitializeFormProperties_Ck05();
        BuildLayout_Ck05();
        ConfigureHistoryTable_Ck05();
    }

    // [CK05] State logic tải lịch sử, phân trang & đối chiếu 2 khung Output
    private readonly CommandHistoryApiClient? _historyClient; // [CK05]
    private readonly string? _initialAgentId; // [CK05]
    private CancellationTokenSource? _loadCts; // [CK05]
    private CommandExecutionDto? _selectedHistoryItem; // [CK05]
    private CommandExecutionDto? _leftDetail; // [CK05]
    private CommandExecutionDto? _rightDetail; // [CK05]
    private int _currentPage = 1; // [CK05]
    private int _totalPages = 1; // [CK05]
    private const int PageSize = 20; // [CK05]

    // [CK05] Constructor chính nhận CommandHistoryApiClient từ Form1
    public CommandOutputCompareForm(CommandHistoryApiClient historyClient, string? initialAgentId = null) : this()
    {
        _historyClient = historyClient;
        _initialAgentId = string.IsNullOrWhiteSpace(initialAgentId) ? null : initialAgentId.Trim();

        if (!string.IsNullOrEmpty(_initialAgentId))
            txtSearchHistory.Text = _initialAgentId;

        // [CK05] Cập nhật dòng đang chọn và hiển thị toàn bộ CommandText gốc vào Command Preview Bar
        tblHistory.CellClick += (_, e) =>
        {
            if (e.Record is CommandExecutionDto item)
                UpdateSelectedHistoryItem_Ck05(item);
        };
        tblHistory.CellFocused += (_, e) =>
        {
            if (e.Record is CommandExecutionDto item)
                UpdateSelectedHistoryItem_Ck05(item);
        };

        selOsFilter.SelectedValueChanged += async (_, _) => await LoadHistoryAsync(1);
        selStatusFilter.SelectedValueChanged += async (_, _) => await LoadHistoryAsync(1);
        txtSearchHistory.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await LoadHistoryAsync(1);
            }
        };

        Shown += async (_, _) => await LoadHistoryAsync(1);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
        base.OnFormClosed(e);
    }

    // [CK05] Thiết lập thuộc tính cửa sổ nhất quán với Form1 & AgentsForm
    private void InitializeFormProperties_Ck05()
    {
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoHandDpi = false;
        DisableTheme = true;
        FormBorderStyle = FormBorderStyle.None;
        Name = "CommandOutputCompareForm";
        Text = "NetOps | Lịch sử & Đối chiếu Output";
        ClientSize = new Size(S(1160), S(720));
        MinimumSize = new Size(S(960), S(620));
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        Font = new Font("Segoe UI", 9.5F);
        BackColor = Color.FromArgb(243, 246, 250);
        ForeColor = Color.FromArgb(21, 35, 57);
    }

    // [CK05] Dựng toàn bộ bố cục 5 phần: TitleBar → Bộ lọc → Bảng lịch sử → Đối chiếu 2 khung → Footer
    private void BuildLayout_Ck05()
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
            Text = "NetOps",
            SubText = "/  Command History & Output Compare",
            Font = new Font("Segoe UI", 13F, FontStyle.Bold),
            SubFont = new Font("Segoe UI", 9F),
            BackColor = Color.FromArgb(16, 28, 48),
            ForeColor = Color.FromArgb(241, 245, 249),
            ColorScheme = AntdUI.TAMode.Dark,
            ShowIcon = true,
            IconSvg = "<svg viewBox=\"0 0 32 32\" xmlns=\"http://www.w3.org/2000/svg\"><rect width=\"32\" height=\"32\" rx=\"9\" fill=\"#2563EB\"/><path d=\"m8 9 2-2 9 9-9 9-2-2 7-7-7-7zm11 13h7v3h-7v-3z\" fill=\"#FFFFFF\"/></svg>",
            IconRatio = 0.65F,
            ShowButton = true,
            MinimizeBox = false,
            Padding = new Padding(S(20), 0, 0, 0)
        };

        var bodyContainer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5, // [CK05] Thêm hàng Command Preview Bar ngay dưới bảng tblHistory
            Margin = new Padding(0),
            Padding = new Padding(S(20), S(14), S(20), S(14)),
            BackColor = Color.FromArgb(243, 246, 250)
        };
        bodyContainer.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(54F)));  // [CK05] Thanh lọc
        bodyContainer.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(215F))); // [CK05] Bảng lịch sử lệnh
        bodyContainer.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(60F)));  // [CK05] Option 1: Command Preview Bar
        bodyContainer.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));      // [CK05] 2 khung đối chiếu Output
        bodyContainer.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(42F)));  // [CK05] Footer

        bodyContainer.Controls.Add(BuildFilterBar_Ck05(), 0, 0);
        bodyContainer.Controls.Add(BuildHistoryCard_Ck05(), 0, 1);
        bodyContainer.Controls.Add(BuildCommandPreviewBar_Ck05(), 0, 2); // [CK05]
        bodyContainer.Controls.Add(BuildCompareGrid_Ck05(), 0, 3);
        bodyContainer.Controls.Add(BuildFooterBar_Ck05(), 0, 4);

        shellLayout.Controls.Add(titleBar, 0, 0);
        shellLayout.Controls.Add(bodyContainer, 0, 1);
        Controls.Add(shellLayout);
    }

    // [CK05] Thanh bộ lọc tìm kiếm (Search + OS + Status + Nút Tải lại)
    private Control BuildFilterBar_Ck05()
    {
        pnlFilterBarCk05 = new AntdUI.Panel
        {
            Name = "pnlFilterBarCk05",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, S(8)),
            Padding = new Padding(S(10), S(7), S(10), S(7)),
            Back = Color.White,
            Radius = 10,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(220, 228, 238)
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(145F)));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(155F)));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(106F)));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        txtSearchHistory = new AntdUI.Input
        {
            Name = "txtSearchHistory",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, S(8), 0),
            Radius = 7,
            BorderColor = Color.FromArgb(207, 216, 229),
            BorderActive = Color.FromArgb(37, 99, 235),
            PlaceholderText = "Tìm theo lệnh, Agent ID...",
            PlaceholderColor = Color.FromArgb(121, 135, 155),
            AllowClear = true,
            AccessibleName = "Search command history"
        };

        selOsFilter = new AntdUI.Select
        {
            Name = "selOsFilter",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, S(8), 0),
            Radius = 7,
            ListAutoWidth = false,
            Text = "All"
        };
        selOsFilter.Items.AddRange(new object[] { "All", "Windows", "Linux", "macOS", "Unknown" });
        selOsFilter.SelectedIndex = 0;

        selStatusFilter = new AntdUI.Select
        {
            Name = "selStatusFilter",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, S(8), 0),
            Radius = 7,
            ListAutoWidth = false,
            Text = "All"
        };
        // [CK05] Bổ sung trạng thái AgentOffline và xóa Queued khỏi bộ lọc Status (khớp GET /api/commands/history?status=...)
        selStatusFilter.Items.AddRange(new object[]
        {
            "All", "Completed", "Failed", "AgentOffline", "Cancelled", "TimedOut", "Running"
        });
        selStatusFilter.SelectedIndex = 0;

        btnRefreshHistory = new AntdUI.Button
        {
            Name = "btnRefreshHistory",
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
        btnRefreshHistory.Click += btnRefreshHistory_Click_Ck05;

        layout.Controls.Add(txtSearchHistory, 0, 0);
        layout.Controls.Add(selOsFilter, 1, 0);
        layout.Controls.Add(selStatusFilter, 2, 0);
        layout.Controls.Add(btnRefreshHistory, 3, 0);
        pnlFilterBarCk05.Controls.Add(layout);

        return pnlFilterBarCk05;
    }

    // [CK05] Card bảng lịch sử lệnh + nút Gán Khung A / Khung B + phân trang
    private Control BuildHistoryCard_Ck05()
    {
        pnlHistoryCardCk05 = new AntdUI.Panel
        {
            Name = "pnlHistoryCardCk05",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, S(10)),
            Padding = new Padding(S(14), S(10), S(14), S(10)),
            Back = Color.White,
            Radius = 10,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(220, 228, 238)
        };

        var cardLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        cardLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(34F)));
        cardLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var toolbar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 6,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, S(6)),
            BackColor = Color.White
        };
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(136F)));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(136F)));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(76F)));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(96F)));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(72F)));
        toolbar.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        lblHistorySummary = new AntdUI.Label
        {
            Name = "lblHistorySummary",
            Text = "Lịch sử lệnh (0 bản ghi)",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(21, 35, 57),
            TextMultiLine = false
        };

        btnPinLeft = new AntdUI.Button
        {
            Name = "btnPinLeft",
            Text = "Gán vào Khung A",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, S(6), 0),
            Radius = 6,
            Cursor = Cursors.Hand,
            BorderWidth = 1F,
            DefaultBack = Color.FromArgb(239, 246, 255),
            DefaultBorderColor = Color.FromArgb(191, 219, 254),
            ForeColor = Color.FromArgb(29, 78, 216),
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold)
        };
        btnPinLeft.Click += btnPinLeft_Click_Ck05;

        btnPinRight = new AntdUI.Button
        {
            Name = "btnPinRight",
            Text = "Gán vào Khung B",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, S(10), 0),
            Radius = 6,
            Cursor = Cursors.Hand,
            BorderWidth = 1F,
            DefaultBack = Color.FromArgb(240, 253, 244),
            DefaultBorderColor = Color.FromArgb(187, 247, 208),
            ForeColor = Color.FromArgb(21, 128, 61),
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold)
        };
        btnPinRight.Click += btnPinRight_Click_Ck05;

        btnPrevPage = new AntdUI.Button
        {
            Name = "btnPrevPage",
            Text = "‹ Trước",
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
        btnPrevPage.Click += btnPrevPage_Click_Ck05;

        lblPageInfo = new AntdUI.Label
        {
            Name = "lblPageInfo",
            Text = "Trang 1 / 1",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 8.5F),
            ForeColor = Color.FromArgb(100, 116, 139),
            TextAlign = ContentAlignment.MiddleCenter,
            TextMultiLine = false
        };

        btnNextPage = new AntdUI.Button
        {
            Name = "btnNextPage",
            Text = "Sau ›",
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
        btnNextPage.Click += btnNextPage_Click_Ck05;

        toolbar.Controls.Add(lblHistorySummary, 0, 0);
        toolbar.Controls.Add(btnPinLeft, 1, 0);
        toolbar.Controls.Add(btnPinRight, 2, 0);
        toolbar.Controls.Add(btnPrevPage, 3, 0);
        toolbar.Controls.Add(lblPageInfo, 4, 0);
        toolbar.Controls.Add(btnNextPage, 5, 0);

        tblHistory = new AntdUI.Table
        {
            Name = "tblHistory",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            EmptyText = "Chưa có dữ liệu lịch sử lệnh. Kết nối Server và bấm Tải lại."
        };

        cardLayout.Controls.Add(toolbar, 0, 0);
        cardLayout.Controls.Add(tblHistory, 0, 1);
        pnlHistoryCardCk05.Controls.Add(cardLayout);

        return pnlHistoryCardCk05;
    }

    // [CK05] Option 1 — Command Preview Bar: hiển thị đầy đủ câu lệnh gốc khi chọn 1 dòng trong tblHistory
    private Control BuildCommandPreviewBar_Ck05()
    {
        pnlCommandPreviewCk05 = new AntdUI.Panel
        {
            Name = "pnlCommandPreviewCk05",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, S(8)),
            Padding = new Padding(S(12), S(6), S(12), S(6)),
            Back = Color.White,
            Radius = 10,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(220, 228, 238)
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(106F)));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(96F)));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        lblCommandPreviewTitleCk05 = new AntdUI.Label
        {
            Name = "lblCommandPreviewTitleCk05",
            Text = "Lệnh đã chọn:",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(71, 85, 105),
            TextAlign = ContentAlignment.MiddleLeft,
            TextMultiLine = false
        };

        var previewHost = new Panel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(S(4), 0, S(8), 0),
            Padding = new Padding(S(8), S(4), S(6), S(4)),
            BackColor = Color.FromArgb(248, 250, 253)
        };

        txtSelectedCommandPreview = new TextBox
        {
            Name = "txtSelectedCommandPreview",
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            ReadOnly = true,
            Multiline = true,
            WordWrap = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = Color.FromArgb(248, 250, 253),
            ForeColor = Color.FromArgb(121, 135, 155),
            Font = new Font("Consolas", 9F),
            Text = "Chọn một dòng trong bảng lịch sử để xem toàn bộ câu lệnh gốc...",
            AccessibleName = "Selected command full text"
        };
        previewHost.Controls.Add(txtSelectedCommandPreview);

        btnCopySelectedCommandCk05 = new AntdUI.Button
        {
            Name = "btnCopySelectedCommandCk05",
            Text = "Copy lệnh",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, S(4), 0, S(4)),
            Radius = 6,
            Cursor = Cursors.Hand,
            BorderWidth = 1F,
            DefaultBack = Color.FromArgb(248, 250, 252),
            DefaultBorderColor = Color.FromArgb(207, 216, 229),
            ForeColor = Color.FromArgb(51, 65, 85),
            BackHover = Color.FromArgb(239, 246, 255),
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            Enabled = false
        };
        btnCopySelectedCommandCk05.Click += btnCopySelectedCommandCk05_Click;

        layout.Controls.Add(lblCommandPreviewTitleCk05, 0, 0);
        layout.Controls.Add(previewHost, 1, 0);
        layout.Controls.Add(btnCopySelectedCommandCk05, 2, 0);
        pnlCommandPreviewCk05.Controls.Add(layout);

        return pnlCommandPreviewCk05;
    }

    // [CK05] Đồng bộ dòng đang chọn với Command Preview Bar mà không làm thay đổi CommandText gốc
    private void UpdateSelectedHistoryItem_Ck05(CommandExecutionDto? item)
    {
        _selectedHistoryItem = item;
        if (txtSelectedCommandPreview is null || txtSelectedCommandPreview.IsDisposed)
            return;

        if (item is null || string.IsNullOrEmpty(item.CommandText))
        {
            txtSelectedCommandPreview.ForeColor = Color.FromArgb(121, 135, 155);
            txtSelectedCommandPreview.Text = "Chọn một dòng trong bảng lịch sử để xem toàn bộ câu lệnh gốc...";
            btnCopySelectedCommandCk05.Enabled = false;
            return;
        }

        txtSelectedCommandPreview.ForeColor = Color.FromArgb(21, 35, 57);
        txtSelectedCommandPreview.Text = item.CommandText;
        btnCopySelectedCommandCk05.Enabled = true;
    }

    // [CK05] Sao chép nhanh câu lệnh gốc từ Command Preview Bar vào Clipboard
    private void btnCopySelectedCommandCk05_Click(object? sender, EventArgs e)
    {
        var commandText = _selectedHistoryItem?.CommandText;
        if (string.IsNullOrEmpty(commandText))
            return;

        try
        {
            Clipboard.SetText(commandText);
            lblCompareSummary.Text = "Đã sao chép toàn bộ câu lệnh gốc vào Clipboard.";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            lblCompareSummary.Text = "Clipboard đang bận, vui lòng thử lại.";
        }
    }

    // [CK05] Rút gọn câu lệnh hiển thị trong ô bảng tblHistory bằng "..." (không thay đổi CommandText gốc trong DTO)
    private static string FormatCommandCellPreview_Ck05(string? commandText)
    {
        if (string.IsNullOrWhiteSpace(commandText))
            return "—";

        var singleLine = string.Join(' ', commandText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        const int maxPreviewChars = 56;
        return singleLine.Length > maxPreviewChars
            ? singleLine[..(maxPreviewChars - 3)] + "..."
            : singleLine;
    }

    // [CK05] Ánh xạ trạng thái lệnh sang màu Badge thống nhất giữa tblHistory và Khung A/B
    // Đã bổ sung tường minh AgentOffline, bỏ Queued khỏi luồng chính, fallback Default an toàn cho bản ghi cũ/lạ
    private static AntdUI.TState ResolveStatusBadgeState_Ck05(string? status) => status switch
    {
        "Completed" => AntdUI.TState.Success,
        "Running" => AntdUI.TState.Processing,
        "Cancelled" or "TimedOut" => AntdUI.TState.Warn,
        "Failed" or "AgentOffline" => AntdUI.TState.Error,
        _ => AntdUI.TState.Default
    };

    // [CK05] Khởi tạo 7 cột cho AntdUI.Table theo tỷ lệ % (tổng 97%) để hiển thị đủ 7 cột trên cùng 1 khung hình không tràn ngang
    private void ConfigureHistoryTable_Ck05()
    {
        tblHistory.AutoSizeColumnsMode = AntdUI.ColumnsMode.Auto; // [CK05] Giữ đúng tỷ lệ % các cột, tránh mở rộng tràn ngang
        tblHistory.Columns.Add(new AntdUI.Column(nameof(CommandExecutionDto.CreatedAtUtc), "THỜI GIAN")
        {
            Width = "12%", // [CK05]
            Ellipsis = true, // [CK05]
            Render = (value, _, _) => value is DateTime dt ? dt.ToLocalTime().ToString("dd/MM HH:mm:ss") : "—"
        });
        tblHistory.Columns.Add(new AntdUI.Column(nameof(CommandExecutionDto.AgentId), "AGENT")
        {
            Width = "15%", // [CK05]
            Ellipsis = true
        });
        tblHistory.Columns.Add(new AntdUI.Column(nameof(CommandExecutionDto.OsPlatform), "OS")
        {
            Width = "8%", // [CK05]
            Ellipsis = true // [CK05]
        });
        tblHistory.Columns.Add(new AntdUI.Column(nameof(CommandExecutionDto.CommandText), "LỆNH")
        {
            Width = "34%", // [CK05] Cố định tỷ lệ cột LỆNH để không đẩy các cột sau ra ngoài màn hình
            Ellipsis = true,
            Render = (value, _, _) => FormatCommandCellPreview_Ck05(value?.ToString()) // [CK05]
        });
        tblHistory.Columns.Add(new AntdUI.Column(nameof(CommandExecutionDto.Status), "TRẠNG THÁI")
        {
            Width = "14%", // [CK05] Đủ rộng hiển thị AgentOffline
            Ellipsis = true, // [CK05]
            Render = (value, _, _) =>
            {
                var status = value?.ToString() ?? "Unknown";
                return new AntdUI.CellBadge(ResolveStatusBadgeState_Ck05(status), status); // [CK05]
            }
        });
        tblHistory.Columns.Add(new AntdUI.Column(nameof(CommandExecutionDto.ExitCode), "EXIT")
        {
            Width = "6%" // [CK05]
        });
        tblHistory.Columns.Add(new AntdUI.Column(nameof(CommandExecutionDto.OutputBytes), "OUTPUT")
        {
            Width = "8%", // [CK05]
            Render = (value, _, _) => value is int bytes ? MetricsFormatter.FormatBytes(bytes) : "0 B"
        });
    }

    // [CK05] Lưới 2 khung đối chiếu Output song song (Khung A bên trái | Khung B bên phải)
    private Control BuildCompareGrid_Ck05()
    {
        pnlCompareGridCk05 = new TableLayoutPanel
        {
            Name = "pnlCompareGridCk05",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, S(8)),
            ColumnCount = 3,
            RowCount = 1,
            BackColor = Color.Transparent
        };
        pnlCompareGridCk05.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        pnlCompareGridCk05.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(12F)));
        pnlCompareGridCk05.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        pnlCompareGridCk05.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var leftCard = BuildOutputPane_Ck05(
            "Khung A — Chưa chọn lệnh",
            out lblLeftMeta,
            out badgeLeftStatus,
            out btnCopyLeft,
            out rtbOutputLeft);
        btnCopyLeft.Click += (_, _) => CopyRichText_Ck05(rtbOutputLeft, "Khung A");

        var rightCard = BuildOutputPane_Ck05(
            "Khung B — Chưa chọn lệnh",
            out lblRightMeta,
            out badgeRightStatus,
            out btnCopyRight,
            out rtbOutputRight);
        btnCopyRight.Click += (_, _) => CopyRichText_Ck05(rtbOutputRight, "Khung B");

        pnlCompareGridCk05.Controls.Add(leftCard, 0, 0);
        pnlCompareGridCk05.Controls.Add(rightCard, 2, 0);
        return pnlCompareGridCk05;
    }

    // [CK05] Dựng 1 khung Terminal tối màu giống outputPanel trên Form1
    private Control BuildOutputPane_Ck05(
        string defaultTitle,
        out AntdUI.Label lblMeta,
        out AntdUI.Badge badgeStatus,
        out AntdUI.Button btnCopyPane,
        out RichTextBox rtbOutput)
    {
        var panel = new AntdUI.Panel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Padding = new Padding(S(14), S(10), S(14), S(10)),
            Back = Color.FromArgb(11, 20, 35),
            Radius = 10,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(29, 44, 71)
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(0),
            BackColor = Color.FromArgb(11, 20, 35)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, SF(34F)));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 1F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0),
            BackColor = Color.FromArgb(11, 20, 35)
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(142F))); // [CK05] Nới rộng Badge để hiển thị đủ "AgentOffline (-1)"
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(72F)));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        lblMeta = new AntdUI.Label
        {
            Text = defaultTitle,
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(226, 234, 247),
            TextMultiLine = false,
            AutoEllipsis = true
        };

        badgeStatus = new AntdUI.Badge
        {
            Text = "Empty",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 8.5F),
            ForeColor = Color.FromArgb(148, 167, 192),
            State = AntdUI.TState.Default,
            ColorScheme = AntdUI.TAMode.Dark,
            Gap = 5,
            DotRatio = 0.25F
        };

        btnCopyPane = new AntdUI.Button
        {
            Text = "Copy",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, S(3), 0, S(3)),
            Radius = 6,
            Cursor = Cursors.Hand,
            ColorScheme = AntdUI.TAMode.Dark,
            DefaultBack = Color.FromArgb(20, 33, 54),
            DefaultBorderColor = Color.FromArgb(44, 61, 85),
            BorderWidth = 1F,
            ForeColor = Color.FromArgb(194, 207, 225),
            BackHover = Color.FromArgb(34, 51, 77),
            Font = new Font("Segoe UI", 8.5F)
        };

        header.Controls.Add(lblMeta, 0, 0);
        header.Controls.Add(badgeStatus, 1, 0);
        header.Controls.Add(btnCopyPane, 2, 0);

        var divider = new Panel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            BackColor = Color.FromArgb(34, 48, 71)
        };

        rtbOutput = new RichTextBox
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, S(8), 0, 0),
            BorderStyle = BorderStyle.None,
            ReadOnly = true,
            WordWrap = false,
            BackColor = Color.FromArgb(11, 20, 35),
            ForeColor = Color.FromArgb(212, 226, 246),
            Font = new Font("Consolas", 9.5F),
            ScrollBars = RichTextBoxScrollBars.Both
        };

        layout.Controls.Add(header, 0, 0);
        layout.Controls.Add(divider, 0, 1);
        layout.Controls.Add(rtbOutput, 0, 2);
        panel.Controls.Add(layout);

        return panel;
    }

    // [CK05] Thanh chân trang: ghi chú giới hạn 128 KB, công tắc tô màu diff và nút Đóng
    private Control BuildFooterBar_Ck05()
    {
        pnlCompareFooterCk05 = new TableLayoutPanel
        {
            Name = "pnlCompareFooterCk05",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            ColumnCount = 4,
            RowCount = 1,
            BackColor = Color.Transparent
        };
        pnlCompareFooterCk05.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        pnlCompareFooterCk05.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(136F)));
        pnlCompareFooterCk05.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(54F)));
        pnlCompareFooterCk05.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SF(96F)));
        pnlCompareFooterCk05.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        lblCompareSummary = new AntdUI.Label
        {
            Name = "lblCompareSummary",
            Text = "Chọn 2 lần chạy để đối chiếu Output (Server lưu tối đa 128 KB UTF-8).",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 9F),
            ForeColor = Color.FromArgb(97, 115, 139),
            TextMultiLine = false,
            AutoEllipsis = true
        };

        lblHighlightDiffCk05 = new AntdUI.Label
        {
            Name = "lblHighlightDiffCk05",
            Text = "Tô màu khác biệt:",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            ForeColor = Color.FromArgb(71, 85, 105),
            TextAlign = ContentAlignment.MiddleRight,
            TextMultiLine = false
        };

        swtHighlightDiff = new AntdUI.Switch
        {
            Name = "swtHighlightDiff",
            Checked = true,
            Size = new Size(S(44), S(22)),
            Anchor = AnchorStyles.Left,
            Margin = new Padding(S(6), 0, 0, 0),
            Cursor = Cursors.Hand
        };
        swtHighlightDiff.CheckedChanged += swtHighlightDiff_CheckedChanged_Ck05;

        btnCloseCompare = new AntdUI.Button
        {
            Name = "btnCloseCompare",
            Text = "Đóng",
            Dock = DockStyle.Fill,
            Margin = new Padding(S(8), S(4), 0, S(4)),
            Radius = 7,
            Cursor = Cursors.Hand,
            BorderWidth = 1F,
            DefaultBack = Color.White,
            DefaultBorderColor = Color.FromArgb(207, 216, 229),
            ForeColor = Color.FromArgb(51, 65, 85),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold)
        };
        btnCloseCompare.Click += (_, _) => Close();

        pnlCompareFooterCk05.Controls.Add(lblCompareSummary, 0, 0);
        pnlCompareFooterCk05.Controls.Add(lblHighlightDiffCk05, 1, 0);
        pnlCompareFooterCk05.Controls.Add(swtHighlightDiff, 2, 0);
        pnlCompareFooterCk05.Controls.Add(btnCloseCompare, 3, 0);

        return pnlCompareFooterCk05;
    }

    // [CK05] Sao chép nhanh nội dung Output của Khung A hoặc Khung B vào Clipboard
    private void CopyRichText_Ck05(RichTextBox rtb, string paneName)
    {
        if (string.IsNullOrEmpty(rtb.Text))
            return;

        try
        {
            Clipboard.SetText(rtb.Text);
            lblCompareSummary.Text = $"Đã sao chép Output của {paneName} vào Clipboard.";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            lblCompareSummary.Text = "Clipboard đang bận, vui lòng thử lại.";
        }
    }

    // [CK05] Tải danh sách lịch sử từ GET /api/commands/history theo bộ lọc & số trang
    private async Task LoadHistoryAsync(int page)
    {
        if (_historyClient is null)
            return;

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ct = _loadCts.Token;

        btnRefreshHistory.Loading = true;
        btnPrevPage.Enabled = false;
        btnNextPage.Enabled = false;

        try
        {
            var search = txtSearchHistory.Text.Trim();
            var os = selOsFilter.Text;
            var status = selStatusFilter.Text;

            var paged = await _historyClient.GetHistoryAsync(
                agentId: null,
                os: string.Equals(os, "All", StringComparison.OrdinalIgnoreCase) ? null : os,
                status: string.Equals(status, "All", StringComparison.OrdinalIgnoreCase) ? null : status,
                search: string.IsNullOrWhiteSpace(search) ? null : search,
                page: page,
                pageSize: PageSize,
                ct: ct);

            if (IsDisposed || ct.IsCancellationRequested)
                return;

            if (paged is null)
            {
                lblCompareSummary.Text = "Không tải được lịch sử lệnh (kiểm tra kết nối Server / PostgreSQL / quyền RunCommands).";
                return;
            }

            _currentPage = paged.Page;
            _totalPages = Math.Max(1, (int)Math.Ceiling(paged.TotalCount / (double)paged.PageSize));

            tblHistory.DataSource = paged.Items.ToList();
            tblHistory.SelectedIndex = paged.Items.Count > 0 ? 1 : -1; // [CK05] Chọn sẵn dòng dữ liệu đầu tiên (index 1 sau header)
            UpdateSelectedHistoryItem_Ck05(paged.Items.FirstOrDefault()); // [CK05] Đồng bộ Command Preview Bar
            lblHistorySummary.Text = $"Lịch sử lệnh ({paged.TotalCount} bản ghi)";
            lblPageInfo.Text = $"Trang {_currentPage} / {_totalPages}";
            btnPrevPage.Enabled = _currentPage > 1;
            btnNextPage.Enabled = _currentPage < _totalPages;
        }
        catch (OperationCanceledException)
        {
            // Bỏ qua khi người dùng bấm tải lại hoặc đóng cửa sổ
        }
        finally
        {
            if (!IsDisposed)
                btnRefreshHistory.Loading = false;
        }
    }

    // [CK05] Gọi GET /api/commands/{commandId} lấy đủ Output (tối đa 128 KB) rồi gán vào Khung A hoặc Khung B
    private async Task PinSelectedToPaneAsync(bool isLeft)
    {
        if (_historyClient is null || _selectedHistoryItem is null)
        {
            lblCompareSummary.Text = "Hãy nhấp chọn 1 dòng trong bảng lịch sử trước.";
            return;
        }

        var paneName = isLeft ? "Khung A" : "Khung B";
        lblCompareSummary.Text = $"Đang tải chi tiết Output cho {paneName}...";

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var detail = await _historyClient.GetCommandDetailAsync(_selectedHistoryItem.CommandId, cts.Token);
            if (IsDisposed) return;

            if (detail is null)
            {
                lblCompareSummary.Text = $"Không tìm thấy chi tiết lệnh {_selectedHistoryItem.CommandId}.";
                return;
            }

            if (isLeft)
            {
                _leftDetail = detail;
                RenderOutputPaneMetadata_Ck05("Khung A", detail, lblLeftMeta, badgeLeftStatus);
            }
            else
            {
                _rightDetail = detail;
                RenderOutputPaneMetadata_Ck05("Khung B", detail, lblRightMeta, badgeRightStatus);
            }

            RenderComparedOutputs_Ck05();
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed) lblCompareSummary.Text = $"Tải chi tiết {paneName} quá thời gian chờ.";
        }
    }

    private static void RenderOutputPaneMetadata_Ck05(
        string panePrefix, CommandExecutionDto d, AntdUI.Label lblMeta, AntdUI.Badge badge)
    {
        var truncatedNote = d.IsOutputTruncated ? " [Cắt 128KB]" : "";
        lblMeta.Text = $"{panePrefix}: {d.AgentId} · {d.CommandText}{truncatedNote}";
        badge.Text = d.ExitCode.HasValue ? $"{d.Status} ({d.ExitCode})" : d.Status;
        badge.State = ResolveStatusBadgeState_Ck05(d.Status); // [CK05] Dùng chung bảng ánh xạ màu Badge (có AgentOffline, bỏ Queued, fallback Default)
    }

    private static string BuildCombinedOutput_Ck05(CommandExecutionDto? d)
    {
        if (d is null) return string.Empty;
        var stdout = d.OutputText ?? string.Empty;
        var stderr = d.ErrorOutputText ?? string.Empty;
        if (string.IsNullOrEmpty(stderr)) return stdout;
        if (string.IsNullOrEmpty(stdout)) return $"[STDERR]\n{stderr}";
        return $"{stdout.TrimEnd('\r', '\n')}\n\n[STDERR]\n{stderr}";
    }

    // [CK05] Hiển thị text và tô màu các dòng khác nhau giữa Khung A và Khung B
    private void RenderComparedOutputs_Ck05()
    {
        var leftText = BuildCombinedOutput_Ck05(_leftDetail);
        var rightText = BuildCombinedOutput_Ck05(_rightDetail);

        rtbOutputLeft.Text = leftText;
        rtbOutputRight.Text = rightText;

        var defaultBg = Color.FromArgb(11, 20, 35);
        ResetBackColor_Ck05(rtbOutputLeft, defaultBg);
        ResetBackColor_Ck05(rtbOutputRight, defaultBg);

        if (_leftDetail is null || _rightDetail is null)
        {
            lblCompareSummary.Text = "Hãy gán đủ cả Khung A và Khung B để hệ thống đối chiếu khác biệt.";
            return;
        }

        var leftLines = leftText.Replace("\r\n", "\n").Split('\n');
        var rightLines = rightText.Replace("\r\n", "\n").Split('\n');
        var maxLines = Math.Max(leftLines.Length, rightLines.Length);
        int matched = 0, diffCount = 0;

        for (int i = 0; i < maxLines; i++)
        {
            var l = i < leftLines.Length ? leftLines[i] : null;
            var r = i < rightLines.Length ? rightLines[i] : null;
            if (string.Equals(l, r, StringComparison.Ordinal))
            {
                matched++;
                continue;
            }

            diffCount++;
            if (swtHighlightDiff.Checked)
            {
                if (l is not null) HighlightLine_Ck05(rtbOutputLeft, i, Color.FromArgb(30, 58, 138));
                if (r is not null) HighlightLine_Ck05(rtbOutputRight, i, Color.FromArgb(20, 83, 45));
            }
        }

        lblCompareSummary.Text = $"Đối chiếu xong: Khớp {matched} dòng · Khác {diffCount} dòng.";
    }

    private static void ResetBackColor_Ck05(RichTextBox rtb, Color bg)
    {
        rtb.SelectAll();
        rtb.SelectionBackColor = bg;
        rtb.Select(0, 0);
    }

    private static void HighlightLine_Ck05(RichTextBox rtb, int lineIndex, Color highlightColor)
    {
        if (lineIndex < 0 || lineIndex >= rtb.Lines.Length)
            return;

        int start = rtb.GetFirstCharIndexFromLine(lineIndex);
        if (start < 0) return;

        int length = rtb.Lines[lineIndex].Length;
        if (length == 0) return;

        rtb.Select(start, length);
        rtb.SelectionBackColor = highlightColor;
        rtb.Select(0, 0);
    }

    // [CK05] Nút Tải lại danh sách lịch sử
    private async void btnRefreshHistory_Click_Ck05(object? sender, EventArgs e) => await LoadHistoryAsync(1);

    // [CK05] Nút Gán dòng đang chọn vào Khung A
    private async void btnPinLeft_Click_Ck05(object? sender, EventArgs e) => await PinSelectedToPaneAsync(isLeft: true);

    // [CK05] Nút Gán dòng đang chọn vào Khung B
    private async void btnPinRight_Click_Ck05(object? sender, EventArgs e) => await PinSelectedToPaneAsync(isLeft: false);

    // [CK05] Nút Trang trước
    private async void btnPrevPage_Click_Ck05(object? sender, EventArgs e)
    {
        if (_currentPage > 1) await LoadHistoryAsync(_currentPage - 1);
    }

    // [CK05] Nút Trang sau
    private async void btnNextPage_Click_Ck05(object? sender, EventArgs e)
    {
        if (_currentPage < _totalPages) await LoadHistoryAsync(_currentPage + 1);
    }

    // [CK05] Công tắc bật/tắt tô màu dòng khác biệt
    private void swtHighlightDiff_CheckedChanged_Ck05(object? sender, AntdUI.BoolEventArgs e) => RenderComparedOutputs_Ck05();
}
// === [CK05] END ===

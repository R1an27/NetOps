// === [CK05] START ===
// File: Form1.CommandAssist.cs
// Vai trò: Dựng toàn bộ phần giao diện (UI) cho Task CK05 trên Form1:
//   1. Nút "Top lệnh" + Công tắc bật/tắt gợi ý kiểu VS Code (swtAutoSuggest) ngay trên thanh lệnh.
//   2. Thanh gợi ý 2 tầng (Tầng 1: Danh sách thả xuống; Tầng 2: Gợi ý hoàn chỉnh cả câu inline + nút Tab).
//   3. Nút "Lịch sử & Đối chiếu" trên header khung Output để mở cửa sổ CommandOutputCompareForm.
// Lưu ý: Nút Stop (CK03) đã có sẵn trong Form1.cs (InitializeStopButton / btnStop_Click).

using NetOps.Shared;

namespace NetOps.Desktop;

partial class Form1
{
    // [CK05] Cụm control thanh tiêu đề của vùng nhập lệnh (chứa lblCommand + nút Top lệnh + Switch bật/tắt gợi ý)
    private TableLayoutPanel pnlCommandHeaderCk05 = null!; // [CK05]
    private AntdUI.Button btnTopCommands = null!; // [CK05]
    private Panel pnlSuggestToggleCk05 = null!; // [CK05]
    private AntdUI.Label lblSuggestToggleCk05 = null!; // [CK05]
    private AntdUI.Switch swtAutoSuggest = null!; // [CK05]

    // [CK05] Vùng chứa ô nhập lệnh + 2 tầng gợi ý kiểu VS Code
    private TableLayoutPanel pnlCommandAssistHostCk05 = null!; // [CK05]
    private AntdUI.Panel pnlInlineSuggestionCk05 = null!; // [CK05] Tầng 2: Gợi ý cả câu (inline / ghost-text)
    private AntdUI.Label lblInlineGhostSuggestion = null!; // [CK05]
    private AntdUI.Button btnAcceptInlineSuggestion = null!; // [CK05]
    private AntdUI.Panel pnlSuggestionDropdownCk05 = null!; // [CK05] Tầng 1: Danh sách thả xuống
    private AntdUI.Label lblSuggestionHeaderCk05 = null!; // [CK05]
    private AntdUI.Button btnCloseSuggestionsCk05 = null!; // [CK05]
    private ListBox lstCommandSuggestions = null!; // [CK05]

    // [CK05] Nút mở cửa sổ lịch sử & đối chiếu Output đặt trên header khung Output
    private AntdUI.Button btnCompareOutput = null!; // [CK05]

    // [CK05] Lưu tạm câu lệnh hoàn chỉnh của tầng 2 để nối logic ở Bước 4
    private string? _inlineGhostFullCommandCk05; // [CK05]

    // [CK05] Bọc hiển thị 1 dòng gợi ý trong ListBox (hiện kèm số lần chạy & OS, nhưng giữ nguyên Command gốc)
    private sealed record CommandSuggestionItem_Ck05(string Command, int ExecutionCount, string OsPlatform)
    {
        public override string ToString() => $"{Command}   ({ExecutionCount}x · {OsPlatform})";
    }

    // [CK05] Token hủy dùng cho Debounce khi gõ phím & tránh ghi đè text gây kích hoạt lại TextChanged
    private CancellationTokenSource? _suggestDebounceCtsCk05; // [CK05]
    private bool _suppressSuggestOnceCk05; // [CK05]

    // [CK05] Suy luận OS chuẩn của CK04 ("Windows" | "Linux" | "macOS" | null) từ Agent đang chọn
    private string? ResolveSelectedAgentOs_Ck05()
    {
        var agentId = txtAgentId.Text.Trim();
        var osDesc = _agents.FirstOrDefault(a => string.Equals(a.AgentId, agentId, StringComparison.Ordinal))?.OsDescription;
        if (string.IsNullOrWhiteSpace(osDesc))
            return null;

        if (osDesc.Contains("Windows", StringComparison.OrdinalIgnoreCase)) return "Windows";
        if (osDesc.Contains("Linux", StringComparison.OrdinalIgnoreCase)) return "Linux";
        if (osDesc.Contains("macOS", StringComparison.OrdinalIgnoreCase)
            || osDesc.Contains("Darwin", StringComparison.OrdinalIgnoreCase))
            return "macOS";

        return null;
    }

    // [CK05] Đổ danh sách TopCommandDto vào Tầng 1 (ListBox)
    private void PopulateSuggestionList_Ck05(IReadOnlyList<TopCommandDto> items, string headerText)
    {
        lstCommandSuggestions.BeginUpdate();
        lstCommandSuggestions.Items.Clear();
        foreach (var item in items)
            lstCommandSuggestions.Items.Add(new CommandSuggestionItem_Ck05(item.NormalizedCommand, item.ExecutionCount, item.OsPlatform));
        if (lstCommandSuggestions.Items.Count > 0)
            lstCommandSuggestions.SelectedIndex = 0;
        lstCommandSuggestions.EndUpdate();

        SetSuggestionDropdownVisible_Ck05(items.Count > 0, headerText);
    }

    // [CK05] Chèn lệnh đã chọn vào txtCommand mà không làm bật lại popup gợi ý
    private void ApplySuggestedCommand_Ck05(string commandText)
    {
        if (string.IsNullOrWhiteSpace(commandText))
            return;

        _suggestDebounceCtsCk05?.Cancel();
        _suppressSuggestOnceCk05 = true;
        try
        {
            txtCommand.Text = commandText;
            txtCommand.SelectionStart = commandText.Length;
        }
        finally
        {
            _suppressSuggestOnceCk05 = false;
        }

        SetInlineSuggestionVisible_Ck05(false);
        SetSuggestionDropdownVisible_Ck05(false);
        txtCommand.Focus();
    }

    // [CK05] Hàm hỗ trợ scale kích thước theo DPI màn hình (chuẩn 96 DPI)
    private int ScaleCk05(int px) => (int)Math.Round(px * (DeviceDpi / 96F)); // [CK05]
    private float ScaleFCk05(float px) => px * (DeviceDpi / 96F); // [CK05]

    // [CK05] Khởi tạo toàn bộ giao diện CK05 trên Form1 mà không sửa Form1.Designer.cs
    private void InitializeCommandAssistUi()
    {
        BuildCommandHeaderBar_Ck05();
        BuildCommandAssistHost_Ck05();
        BuildCompareOutputButton_Ck05();
        // [CK05] Dùng toán tử ?. vì InitializeCommandAssistUi() chạy trong constructor Form1() trước khi _hubConnection được khởi tạo
        UpdateCommandAssistConnectionState_Ck05(_hubConnection?.State == Microsoft.AspNetCore.SignalR.Client.HubConnectionState.Connected);
    }

    // [CK05] Gắn nút "Top lệnh" và công tắc "Gợi ý" vào dòng tiêu đề "02 SHELL COMMAND" (Row 5 của commandLayout)
    private void BuildCommandHeaderBar_Ck05()
    {
        commandLayout.SuspendLayout();

        commandLayout.RowStyles[5].Height = ScaleFCk05(30F);
        commandLayout.Controls.Remove(lblCommand);

        pnlCommandHeaderCk05 = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Padding = new Padding(0),
            ColumnCount = 3,
            RowCount = 1,
            BackColor = Color.Transparent
        };
        pnlCommandHeaderCk05.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        pnlCommandHeaderCk05.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScaleFCk05(86F)));
        pnlCommandHeaderCk05.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScaleFCk05(98F)));
        pnlCommandHeaderCk05.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        lblCommand.Dock = DockStyle.Fill;
        lblCommand.Margin = new Padding(0);

        btnTopCommands = new AntdUI.Button
        {
            Name = "btnTopCommands",
            Text = "Top lệnh",
            Dock = DockStyle.Fill,
            Margin = new Padding(ScaleCk05(4), ScaleCk05(2), ScaleCk05(6), ScaleCk05(2)),
            Radius = 6,
            Cursor = Cursors.Hand,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            BorderWidth = 1F,
            DefaultBack = Color.FromArgb(248, 250, 252),
            DefaultBorderColor = Color.FromArgb(207, 216, 229),
            ForeColor = Color.FromArgb(37, 99, 235),
            BackHover = Color.FromArgb(239, 246, 255),
            Enabled = false,
            AccessibleName = "Top commands by OS"
        };
        btnTopCommands.Click += btnTopCommands_Click_Ck05;

        pnlSuggestToggleCk05 = new Panel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            BackColor = Color.Transparent
        };

        var suggestToggleLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0),
            BackColor = Color.Transparent
        };
        suggestToggleLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        suggestToggleLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScaleFCk05(44F)));
        suggestToggleLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        lblSuggestToggleCk05 = new AntdUI.Label
        {
            Name = "lblSuggestToggleCk05",
            Text = "Gợi ý",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(98, 115, 138),
            TextAlign = ContentAlignment.MiddleRight,
            TextMultiLine = false
        };

        swtAutoSuggest = new AntdUI.Switch
        {
            Name = "swtAutoSuggest",
            Checked = true,
            Size = new Size(ScaleCk05(40), ScaleCk05(20)),
            Anchor = AnchorStyles.Right,
            Margin = new Padding(ScaleCk05(4), 0, 0, 0),
            Cursor = Cursors.Hand,
            AccessibleName = "Toggle VS Code style command suggestions"
        };
        swtAutoSuggest.CheckedChanged += swtAutoSuggest_CheckedChanged_Ck05;

        suggestToggleLayout.Controls.Add(lblSuggestToggleCk05, 0, 0);
        suggestToggleLayout.Controls.Add(swtAutoSuggest, 1, 0);
        pnlSuggestToggleCk05.Controls.Add(suggestToggleLayout);

        pnlCommandHeaderCk05.Controls.Add(lblCommand, 0, 0);
        pnlCommandHeaderCk05.Controls.Add(btnTopCommands, 1, 0);
        pnlCommandHeaderCk05.Controls.Add(pnlSuggestToggleCk05, 2, 0);

        commandLayout.Controls.Add(pnlCommandHeaderCk05, 0, 5);
        commandLayout.ResumeLayout(true);
    }

    // [CK05] Bọc txtCommand trong pnlCommandAssistHostCk05 để gắn thêm 2 tầng gợi ý ở ngay bên dưới
    private void BuildCommandAssistHost_Ck05()
    {
        commandLayout.SuspendLayout();
        commandLayout.Controls.Remove(txtCommand);

        pnlCommandAssistHostCk05 = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Padding = new Padding(0),
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Color.Transparent
        };
        pnlCommandAssistHostCk05.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        pnlCommandAssistHostCk05.RowStyles.Add(new RowStyle(SizeType.Percent, 100F)); // Row 0: txtCommand
        pnlCommandAssistHostCk05.RowStyles.Add(new RowStyle(SizeType.Absolute, 0F));   // Row 1: Tầng 2 (Inline ghost)
        pnlCommandAssistHostCk05.RowStyles.Add(new RowStyle(SizeType.Absolute, 0F));   // Row 2: Tầng 1 (Dropdown list)

        txtCommand.Dock = DockStyle.Fill;
        txtCommand.Margin = new Padding(0);
        txtCommand.TextChanged += txtCommand_TextChanged_Ck05;
        txtCommand.KeyDown += txtCommand_KeyDown_Ck05;

        // --- Tầng 2: Gợi ý hoàn chỉnh cả câu (Inline / Ghost-text bar) ---
        pnlInlineSuggestionCk05 = new AntdUI.Panel
        {
            Name = "pnlInlineSuggestionCk05",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, ScaleCk05(4), 0, 0),
            Padding = new Padding(ScaleCk05(8), ScaleCk05(2), ScaleCk05(6), ScaleCk05(2)),
            Radius = 6,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(191, 219, 254),
            Back = Color.FromArgb(239, 246, 255),
            Visible = false
        };

        var inlineLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0),
            BackColor = Color.Transparent
        };
        inlineLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        inlineLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScaleFCk05(52F)));
        inlineLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        lblInlineGhostSuggestion = new AntdUI.Label
        {
            Name = "lblInlineGhostSuggestion",
            Text = string.Empty,
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Consolas", 9F, FontStyle.Italic),
            ForeColor = Color.FromArgb(59, 130, 246),
            TextAlign = ContentAlignment.MiddleLeft,
            TextMultiLine = false,
            AutoEllipsis = true
        };

        btnAcceptInlineSuggestion = new AntdUI.Button
        {
            Name = "btnAcceptInlineSuggestion",
            Text = "Tab",
            Dock = DockStyle.Fill,
            Margin = new Padding(ScaleCk05(4), ScaleCk05(2), 0, ScaleCk05(2)),
            Radius = 5,
            Cursor = Cursors.Hand,
            Font = new Font("Segoe UI", 8F, FontStyle.Bold),
            Type = AntdUI.TTypeMini.Primary,
            BackColor = Color.FromArgb(37, 99, 235),
            BackHover = Color.FromArgb(29, 78, 216),
            AccessibleName = "Accept inline command suggestion"
        };
        btnAcceptInlineSuggestion.Click += btnAcceptInlineSuggestion_Click_Ck05;

        inlineLayout.Controls.Add(lblInlineGhostSuggestion, 0, 0);
        inlineLayout.Controls.Add(btnAcceptInlineSuggestion, 1, 0);
        pnlInlineSuggestionCk05.Controls.Add(inlineLayout);

        // --- Tầng 1: Danh sách gợi ý thả xuống (Dropdown / Popup list) ---
        pnlSuggestionDropdownCk05 = new AntdUI.Panel
        {
            Name = "pnlSuggestionDropdownCk05",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, ScaleCk05(4), 0, 0),
            Padding = new Padding(ScaleCk05(8), ScaleCk05(4), ScaleCk05(8), ScaleCk05(6)),
            Radius = 8,
            BorderWidth = 1F,
            BorderColor = Color.FromArgb(207, 216, 229),
            Back = Color.White,
            Visible = false
        };

        var dropdownLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        dropdownLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        dropdownLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, ScaleFCk05(24F)));
        dropdownLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var dropdownHeader = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0),
            BackColor = Color.White
        };
        dropdownHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        dropdownHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScaleFCk05(24F)));
        dropdownHeader.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        lblSuggestionHeaderCk05 = new AntdUI.Label
        {
            Name = "lblSuggestionHeaderCk05",
            Text = "Gợi ý lệnh (↑↓ · Enter · Esc)",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = new Font("Segoe UI", 8F, FontStyle.Bold),
            ForeColor = Color.FromArgb(100, 116, 139),
            TextAlign = ContentAlignment.MiddleLeft,
            TextMultiLine = false,
            AutoEllipsis = true
        };

        btnCloseSuggestionsCk05 = new AntdUI.Button
        {
            Name = "btnCloseSuggestionsCk05",
            Text = "×",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Radius = 4,
            Cursor = Cursors.Hand,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            DefaultBack = Color.White,
            DefaultBorderColor = Color.Transparent,
            BorderWidth = 0F,
            ForeColor = Color.FromArgb(100, 116, 139),
            BackHover = Color.FromArgb(241, 245, 249),
            AccessibleName = "Close command suggestions"
        };
        btnCloseSuggestionsCk05.Click += btnCloseSuggestionsCk05_Click;

        dropdownHeader.Controls.Add(lblSuggestionHeaderCk05, 0, 0);
        dropdownHeader.Controls.Add(btnCloseSuggestionsCk05, 1, 0);

        lstCommandSuggestions = new ListBox
        {
            Name = "lstCommandSuggestions",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, ScaleCk05(2), 0, 0),
            BorderStyle = BorderStyle.None,
            BackColor = Color.White,
            ForeColor = Color.FromArgb(30, 41, 59),
            Font = new Font("Consolas", 9.5F),
            IntegralHeight = false
        };
        lstCommandSuggestions.DoubleClick += lstCommandSuggestions_DoubleClick_Ck05;
        lstCommandSuggestions.KeyDown += lstCommandSuggestions_KeyDown_Ck05;

        dropdownLayout.Controls.Add(dropdownHeader, 0, 0);
        dropdownLayout.Controls.Add(lstCommandSuggestions, 0, 1);
        pnlSuggestionDropdownCk05.Controls.Add(dropdownLayout);

        pnlCommandAssistHostCk05.Controls.Add(txtCommand, 0, 0);
        pnlCommandAssistHostCk05.Controls.Add(pnlInlineSuggestionCk05, 0, 1);
        pnlCommandAssistHostCk05.Controls.Add(pnlSuggestionDropdownCk05, 0, 2);

        commandLayout.Controls.Add(pnlCommandAssistHostCk05, 0, 6);
        commandLayout.ResumeLayout(true);
    }

    // [CK05] Thêm nút "Lịch sử & Đối chiếu" cạnh nút Copy & Clear trên header khung Output
    private void BuildCompareOutputButton_Ck05()
    {
        outputHeader.SuspendLayout();

        btnCompareOutput = new AntdUI.Button
        {
            Name = "btnCompareOutput",
            Text = "Lịch sử & Đối chiếu",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, ScaleCk05(6), ScaleCk05(4), ScaleCk05(6)),
            Radius = 7,
            Cursor = Cursors.Hand,
            ColorScheme = AntdUI.TAMode.Dark,
            DefaultBack = Color.FromArgb(20, 33, 54),
            DefaultBorderColor = Color.FromArgb(44, 61, 85),
            BorderWidth = 1F,
            ForeColor = Color.FromArgb(194, 207, 225),
            BackHover = Color.FromArgb(34, 51, 77),
            ForeHover = Color.FromArgb(255, 255, 255),
            Font = new Font("Segoe UI", 9F),
            Enabled = false,
            TabIndex = 4,
            AccessibleName = "Open command history and output comparison"
        };
        btnCompareOutput.Click += btnCompareOutput_Click_Ck05;

        outputHeader.Controls.Clear();
        outputHeader.ColumnStyles.Clear();
        outputHeader.ColumnCount = 5;
        outputHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScaleFCk05(34F)));
        outputHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        outputHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScaleFCk05(154F)));
        outputHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScaleFCk05(88F)));
        outputHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScaleFCk05(82F)));

        btnCopy.TabIndex = 5;
        btnClear.TabIndex = 6;

        outputHeader.Controls.Add(lblTerminalIcon, 0, 0);
        outputHeader.Controls.Add(lblResult, 1, 0);
        outputHeader.Controls.Add(btnCompareOutput, 2, 0);
        outputHeader.Controls.Add(btnCopy, 3, 0);
        outputHeader.Controls.Add(btnClear, 4, 0);

        outputHeader.ResumeLayout(true);
    }

    // [CK05] Đồng bộ trạng thái bật/tắt các nút CK05 theo kết nối SignalR
    private void UpdateCommandAssistConnectionState_Ck05(bool connected)
    {
        if (btnTopCommands is not null && !btnTopCommands.IsDisposed)
            btnTopCommands.Enabled = connected;

        if (btnCompareOutput is not null && !btnCompareOutput.IsDisposed)
            btnCompareOutput.Enabled = connected;

        if (!connected)
        {
            SetInlineSuggestionVisible_Ck05(false);
            SetSuggestionDropdownVisible_Ck05(false);
        }
    }

    // [CK05] Hiện/ẩn Tầng 2 (gợi ý cả câu inline) và tự co giãn chiều cao hàng
    private void SetInlineSuggestionVisible_Ck05(bool visible, string? fullCommand = null)
    {
        if (pnlCommandAssistHostCk05 is null || pnlInlineSuggestionCk05 is null || pnlInlineSuggestionCk05.IsDisposed)
            return;

        _inlineGhostFullCommandCk05 = visible ? fullCommand : null;
        lblInlineGhostSuggestion.Text = visible && !string.IsNullOrWhiteSpace(fullCommand)
            ? $"Gợi ý cả câu (Tab): {fullCommand}"
            : string.Empty;

        pnlInlineSuggestionCk05.Visible = visible && !string.IsNullOrWhiteSpace(fullCommand);
        pnlCommandAssistHostCk05.RowStyles[1].Height = pnlInlineSuggestionCk05.Visible ? ScaleFCk05(32F) : 0F;
    }

    // [CK05] Hiện/ẩn Tầng 1 (danh sách gợi ý thả xuống) và tự co giãn chiều cao hàng
    private void SetSuggestionDropdownVisible_Ck05(bool visible, string? headerText = null)
    {
        if (pnlCommandAssistHostCk05 is null || pnlSuggestionDropdownCk05 is null || pnlSuggestionDropdownCk05.IsDisposed)
            return;

        if (!string.IsNullOrWhiteSpace(headerText))
            lblSuggestionHeaderCk05.Text = headerText;

        pnlSuggestionDropdownCk05.Visible = visible;
        pnlCommandAssistHostCk05.RowStyles[2].Height = visible ? ScaleFCk05(138F) : 0F;
    }

    // [CK05] Stub sự kiện nút Top lệnh — sẽ ghép gọi API /api/commands/top ở Bước 3
    // [CK05] Tải danh sách Top lệnh theo OS của Agent đang chọn
    private async void btnTopCommands_Click_Ck05(object? sender, EventArgs e)
    {
        if (_hubConnection?.State != Microsoft.AspNetCore.SignalR.Client.HubConnectionState.Connected)
        {
            SetStatus("Vui lòng kết nối Server trước khi tải Top lệnh.", true);
            return;
        }

        var os = ResolveSelectedAgentOs_Ck05();
        btnTopCommands.Loading = true;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var items = await _commandHistoryClient.GetTopCommandsAsync(os, agentId: null, limit: 12, cts.Token);
            if (IsDisposed) return;

            if (items.Count == 0)
            {
                SetSuggestionDropdownVisible_Ck05(false);
                SetStatus(os is null
                    ? "Chưa có dữ liệu Top lệnh trên Server."
                    : $"Chưa có dữ liệu Top lệnh cho hệ điều hành {os}.");
                return;
            }

            var header = os is null
                ? "Top lệnh hay dùng (Tất cả OS · Double-click hoặc Enter)"
                : $"Top lệnh {os} (Double-click hoặc Enter để chèn)";
            PopulateSuggestionList_Ck05(items, header);
            SetStatus($"Đã tải {items.Count} Top lệnh{(os is null ? "" : $" ({os})")}.");
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed) SetStatus("Tải Top lệnh quá thời gian chờ.", true);
        }
        catch (Exception ex)
        {
            if (!IsDisposed) SetStatus($"Không thể tải Top lệnh: {ex.Message}", true);
        }
        finally
        {
            if (!IsDisposed) btnTopCommands.Loading = false;
        }
    }

    // [CK05] Công tắc bật/tắt hoàn toàn tính năng gợi ý 2 tầng kiểu VS Code
    private void swtAutoSuggest_CheckedChanged_Ck05(object? sender, AntdUI.BoolEventArgs e)
    {
        if (!e.Value)
        {
            _suggestDebounceCtsCk05?.Cancel();
            SetInlineSuggestionVisible_Ck05(false);
            SetSuggestionDropdownVisible_Ck05(false);
            SetStatus("Đã tắt gợi ý lệnh thông minh.");
        }
        else
        {
            SetStatus("Đã bật gợi ý lệnh thông minh.");
            if (!string.IsNullOrWhiteSpace(txtCommand.Text))
                txtCommand_TextChanged_Ck05(txtCommand, EventArgs.Empty);
        }
    }

    // [CK05] Gõ phím trong ô lệnh: Debounce 250ms + gọi /api/commands/autocomplete cập nhật cả 2 tầng
    private async void txtCommand_TextChanged_Ck05(object? sender, EventArgs e)
    {
        if (_suppressSuggestOnceCk05)
            return;

        _suggestDebounceCtsCk05?.Cancel();
        _suggestDebounceCtsCk05?.Dispose();
        _suggestDebounceCtsCk05 = null;

        var query = txtCommand.Text.Trim();
        if (!swtAutoSuggest.Checked
            || _hubConnection?.State != Microsoft.AspNetCore.SignalR.Client.HubConnectionState.Connected
            || string.IsNullOrEmpty(query))
        {
            SetInlineSuggestionVisible_Ck05(false);
            if (!swtAutoSuggest.Checked || string.IsNullOrEmpty(query))
                SetSuggestionDropdownVisible_Ck05(false);
            return;
        }

        var cts = new CancellationTokenSource();
        _suggestDebounceCtsCk05 = cts;
        var token = cts.Token;

        try
        {
            await Task.Delay(250, token);
            if (IsDisposed || token.IsCancellationRequested || !swtAutoSuggest.Checked)
                return;

            var os = ResolveSelectedAgentOs_Ck05();
            var suggestions = await _commandHistoryClient.GetAutocompleteAsync(query, os, agentId: null, limit: 8, token);
            if (IsDisposed || token.IsCancellationRequested || !swtAutoSuggest.Checked)
                return;

            // Tầng 1: Danh sách gợi ý thả xuống
            PopulateSuggestionList_Ck05(suggestions, $"Gợi ý lệnh ({suggestions.Count} · ↑↓ · Enter · Esc)");

            // Tầng 2: Gợi ý cả câu hoàn chỉnh (ưu tiên lệnh bắt đầu bằng chuỗi đang gõ và khác chuỗi hiện tại)
            var inlineCandidate = suggestions.FirstOrDefault(s =>
                s.NormalizedCommand.StartsWith(query, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(s.NormalizedCommand, query, StringComparison.OrdinalIgnoreCase))
                ?? suggestions.FirstOrDefault(s => !string.Equals(s.NormalizedCommand, query, StringComparison.OrdinalIgnoreCase));

            SetInlineSuggestionVisible_Ck05(inlineCandidate is not null, inlineCandidate?.NormalizedCommand);
        }
        catch (OperationCanceledException)
        {
            // Người dùng vừa gõ phím mới hoặc đã tắt công tắc Gợi ý — bỏ qua request cũ
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
                SetStatus($"Lỗi tải gợi ý lệnh: {ex.Message}", true);
        }
    }

    // [CK05] Điều hướng Tầng 1 (↑↓ / Enter / Esc) trực tiếp từ ô nhập lệnh
    private void txtCommand_KeyDown_Ck05(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            SetInlineSuggestionVisible_Ck05(false);
            SetSuggestionDropdownVisible_Ck05(false);
            e.SuppressKeyPress = true;
            return;
        }

        if (!pnlSuggestionDropdownCk05.Visible || lstCommandSuggestions.Items.Count == 0)
            return;

        if (e.KeyCode == Keys.Down)
        {
            lstCommandSuggestions.SelectedIndex = Math.Min(lstCommandSuggestions.SelectedIndex + 1, lstCommandSuggestions.Items.Count - 1);
            e.SuppressKeyPress = true;
        }
        else if (e.KeyCode == Keys.Up)
        {
            lstCommandSuggestions.SelectedIndex = Math.Max(lstCommandSuggestions.SelectedIndex - 1, 0);
            e.SuppressKeyPress = true;
        }
        else if (e.KeyCode == Keys.Enter && !e.Control && lstCommandSuggestions.SelectedItem is CommandSuggestionItem_Ck05 selected)
        {
            ApplySuggestedCommand_Ck05(selected.Command);
            e.SuppressKeyPress = true;
        }
    }

    // [CK05] Bấm nút "Tab" trên thanh Tầng 2 để hoàn tất cả câu lệnh
    private void btnAcceptInlineSuggestion_Click_Ck05(object? sender, EventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_inlineGhostFullCommandCk05))
            ApplySuggestedCommand_Ck05(_inlineGhostFullCommandCk05);
    }

    // [CK05] Chọn lệnh từ danh sách gợi ý Tầng 1 bằng double-click
    private void lstCommandSuggestions_DoubleClick_Ck05(object? sender, EventArgs e)
    {
        if (lstCommandSuggestions.SelectedItem is CommandSuggestionItem_Ck05 selected)
            ApplySuggestedCommand_Ck05(selected.Command);
    }

    // [CK05] Nhấn Enter/Esc khi đang focus trong lstCommandSuggestions
    private void lstCommandSuggestions_KeyDown_Ck05(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter && lstCommandSuggestions.SelectedItem is CommandSuggestionItem_Ck05 selected)
        {
            ApplySuggestedCommand_Ck05(selected.Command);
            e.Handled = true;
            e.SuppressKeyPress = true;
        }
        else if (e.KeyCode == Keys.Escape)
        {
            SetSuggestionDropdownVisible_Ck05(false);
            txtCommand.Focus();
            e.Handled = true;
        }
    }

    // [CK05] Đóng danh sách gợi ý Tầng 1 khi bấm nút ×
    private void btnCloseSuggestionsCk05_Click(object? sender, EventArgs e)
    {
        SetSuggestionDropdownVisible_Ck05(false);
    }

    // [CK05] Mở cửa sổ lịch sử & đối chiếu Output và truyền CommandHistoryApiClient
    private void btnCompareOutput_Click_Ck05(object? sender, EventArgs e)
    {
        using var dialog = new CommandOutputCompareForm(_commandHistoryClient, txtAgentId.Text.Trim());
        dialog.ShowDialog(this);
    }
}
// === [CK05] END ===

using Microsoft.AspNetCore.SignalR.Client;
using NetOps.Shared;

namespace NetOps.Desktop;

/// <summary>
/// [BỔ SUNG - CK07] Hộp thoại HITL Runbook cho tác vụ quét & dọn rác ổ cứng an toàn:
/// - Tự động chạy quét Dry-run ngay khi mở hộp thoại để hiển thị chi tiết từng thư mục whitelist và số MB ước tính giải phóng.
/// - Yêu cầu quản trị viên tích chọn mục cần dọn và xác nhận hộp thoại cảnh báo trước khi gửi lệnh xóa thực tế.
/// - Tự động gửi Reject nếu quản trị viên đóng hoặc từ chối đề xuất.
/// </summary>
public sealed class DiskCleanupDialog : AntdUI.Window
{
    private readonly HubConnection _hub;
    private readonly AgentSummary _agent;
    private DiskCleanupProposalDto? _proposal;

    private readonly AntdUI.Label lblSummary;
    private readonly AntdUI.Label lblBeforeFree;
    private readonly AntdUI.Label lblReclaimEst;
    private readonly CheckedListBox clbTargets;
    private readonly AntdUI.Button btnRescan;
    private readonly AntdUI.Button btnApprove;
    private readonly AntdUI.Button btnReject;

    public DiskCleanupDialog(HubConnection hub, AgentSummary agent)
    {
        _hub = hub;
        _agent = agent;

        Text = $"Safe Disk Cleanup (HITL Runbook) — {agent.Hostname}";
        Size = new Size(760, 520);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.FromArgb(243, 246, 250);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(20)
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52F));  // Thanh tiêu đề
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 64F));  // Thẻ thống kê dung lượng trước / ước tính giải phóng
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));  // Danh sách thư mục whitelist cho phép tích chọn
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36F));  // Dòng trạng thái hướng dẫn HITL
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));  // Thanh nút thao tác

        var titleBar = new AntdUI.PageHeader
        {
            Dock = DockStyle.Fill,
            Text = "Safe Disk Cleanup (Dry-Run & HITL Approval)",
            SubText = $"{agent.Hostname} ({agent.IpAddress})",
            BackColor = Color.FromArgb(16, 28, 48),
            ForeColor = Color.White,
            ColorScheme = AntdUI.TAMode.Dark,
            ShowButton = true
        };

        var kpiPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 8, 0, 8)
        };
        kpiPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        kpiPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));

        lblBeforeFree = new AntdUI.Label
        {
            Dock = DockStyle.Fill,
            Text = "Current Free Space: Scanning...",
            Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(30, 41, 59)
        };

        lblReclaimEst = new AntdUI.Label
        {
            Dock = DockStyle.Fill,
            Text = "Estimated Reclaimable: Scanning...",
            Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(22, 163, 74)
        };

        kpiPanel.Controls.Add(lblBeforeFree, 0, 0);
        kpiPanel.Controls.Add(lblReclaimEst, 1, 0);

        clbTargets = new CheckedListBox
        {
            Dock = DockStyle.Fill,
            CheckOnClick = true,
            Font = new Font("Consolas", 9.5F),
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };

        lblSummary = new AntdUI.Label
        {
            Dock = DockStyle.Fill,
            Text = "Running dry-run scan on whitelisted directories only. No files have been deleted yet.",
            Font = new Font("Segoe UI", 9F),
            ForeColor = Color.FromArgb(71, 85, 105)
        };

        var btnBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            Margin = new Padding(0)
        };

        btnApprove = new AntdUI.Button
        {
            Text = "Approve & Clean Now",
            Width = 175,
            Height = 36,
            Radius = 7,
            Type = AntdUI.TTypeMini.Primary,
            BackColor = Color.FromArgb(22, 163, 74),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            Enabled = false,
            Cursor = Cursors.Hand
        };
        btnApprove.Click += async (_, _) => await ApproveCleanupAsync();

        btnReject = new AntdUI.Button
        {
            Text = "Reject / Close",
            Width = 120,
            Height = 36,
            Radius = 7,
            Margin = new Padding(8, 0, 8, 0),
            Cursor = Cursors.Hand
        };
        btnReject.Click += async (_, _) => await RejectAndCloseAsync();

        btnRescan = new AntdUI.Button
        {
            Text = "Re-scan (Dry-Run)",
            Width = 140,
            Height = 36,
            Radius = 7,
            Cursor = Cursors.Hand
        };
        btnRescan.Click += async (_, _) => await RunDryRunScanAsync();

        btnBar.Controls.Add(btnApprove);
        btnBar.Controls.Add(btnReject);
        btnBar.Controls.Add(btnRescan);

        root.Controls.Add(titleBar, 0, 0);
        root.Controls.Add(kpiPanel, 0, 1);
        root.Controls.Add(clbTargets, 0, 2);
        root.Controls.Add(lblSummary, 0, 3);
        root.Controls.Add(btnBar, 0, 4);
        Controls.Add(root);
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        // Tự động chạy pha 1 (Dry-run) ngay khi cửa sổ hiển thị
        await RunDryRunScanAsync();
    }

    /// <summary>
    /// Pha 1: Gọi Server thực hiện quét Dry-run trên Agent và hiển thị danh sách thư mục rác whitelist.
    /// </summary>
    private async Task RunDryRunScanAsync()
    {
        btnRescan.Loading = true;
        btnApprove.Enabled = false;
        clbTargets.Items.Clear();
        lblSummary.ForeColor = Color.FromArgb(71, 85, 105);
        lblSummary.Text = "Scanning whitelisted temporary directories (Dry-run)...";

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(35));
            _proposal = await _hub.InvokeAsync<DiskCleanupProposalDto>(
                "RequestDiskCleanupDryRun",
                _agent.AgentId,
                true,
                cts.Token);

            lblBeforeFree.Text = $"Current Free Space: {MetricsFormatter.FormatBytes(_proposal.DiskFreeBytesBefore)}";
            lblReclaimEst.Text = $"Estimated Reclaimable: {MetricsFormatter.FormatBytes(_proposal.EstimatedReclaimBytes)}";

            foreach (var target in _proposal.Targets)
            {
                var label = $"[{target.TargetKey}] {target.DisplayName} — {MetricsFormatter.FormatBytes(target.ReclaimableBytes)} ({target.FileCount} files) | {target.ResolvedPath}";
                int idx = clbTargets.Items.Add(new TargetListItem(target, label));

                // Tự động tích sẵn những thư mục tồn tại và có dung lượng rác > 0
                if (target.Exists && target.ReclaimableBytes > 0)
                    clbTargets.SetItemChecked(idx, true);
            }

            bool hasReclaimable = _proposal.EstimatedReclaimBytes > 0;
            btnApprove.Enabled = hasReclaimable;
            lblSummary.Text = hasReclaimable
                ? $"Proposal {_proposal.ProposalId:N} created. Review checked folders and click 'Approve & Clean Now' to execute."
                : "No eligible temporary files found in whitelisted directories.";
        }
        catch (Exception ex)
        {
            lblSummary.ForeColor = Color.FromArgb(185, 28, 28);
            lblSummary.Text = $"Dry-run scan failed: {ex.Message}";
        }
        finally
        {
            btnRescan.Loading = false;
        }
    }

    /// <summary>
    /// Pha 2: Yêu cầu xác nhận lần cuối từ con người (HITL) trước khi gửi lệnh phê duyệt xuống Server.
    /// </summary>
    private async Task ApproveCleanupAsync()
    {
        if (_proposal is null) return;

        var selectedKeys = clbTargets.CheckedItems
            .OfType<TargetListItem>()
            .Select(x => x.Target.TargetKey)
            .ToList();

        if (selectedKeys.Count == 0)
        {
            MessageBox.Show(this, "Vui lòng chọn ít nhất 1 thư mục rác hợp lệ trong danh sách whitelist.", "HITL Validation");
            return;
        }

        long selectedBytes = clbTargets.CheckedItems
            .OfType<TargetListItem>()
            .Sum(x => x.Target.ReclaimableBytes);

        // Hộp thoại xác nhận Human-in-the-Loop bắt buộc trước khi xóa dữ liệu thật
        var confirm = MessageBox.Show(
            this,
            $"Xác nhận phê duyệt HITL Runbook?\n\n" +
            $"• Máy trạm: {_agent.Hostname} ({_agent.IpAddress})\n" +
            $"• Số mục whitelist đã chọn: {selectedKeys.Count}\n" +
            $"• Dung lượng dự kiến giải phóng: {MetricsFormatter.FormatBytes(selectedBytes)}\n\n" +
            $"Hệ thống sẽ tiến hành xóa vĩnh viễn các tệp tạm trong các thư mục whitelist này.",
            "Confirm Disk Cleanup (HITL)",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning);

        if (confirm != DialogResult.Yes)
            return;

        btnApprove.Loading = true;
        btnRescan.Enabled = false;
        lblSummary.ForeColor = Color.FromArgb(37, 99, 235);
        lblSummary.Text = "Executing approved disk cleanup on Agent...";

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(65));
            var completed = await _hub.InvokeAsync<DiskCleanupProposalDto>(
                "ApproveDiskCleanupProposal",
                _proposal.ProposalId,
                selectedKeys,
                cts.Token);

            _proposal = completed;
            btnApprove.Enabled = false;
            lblBeforeFree.Text = $"Free Space After: {MetricsFormatter.FormatBytes(completed.DiskFreeBytesAfter ?? completed.DiskFreeBytesBefore)}";
            lblReclaimEst.Text = $"Actual Reclaimed: {MetricsFormatter.FormatBytes(completed.ActualReclaimBytes ?? 0)}";
            lblSummary.ForeColor = Color.FromArgb(22, 163, 74);
            lblSummary.Text = completed.SummaryMessage ?? "Cleanup completed successfully.";
        }
        catch (Exception ex)
        {
            lblSummary.ForeColor = Color.FromArgb(185, 28, 28);
            lblSummary.Text = $"Cleanup execution failed: {ex.Message}";
        }
        finally
        {
            btnApprove.Loading = false;
            btnRescan.Enabled = true;
        }
    }

    /// <summary>
    /// Nếu đề xuất đang ở trạng thái PendingApproval mà người dùng bấm Reject/Close, ghi nhận trạng thái Rejected trên Server.
    /// </summary>
    private async Task RejectAndCloseAsync()
    {
        if (_proposal is not null && string.Equals(_proposal.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                await _hub.InvokeAsync("RejectDiskCleanupProposal", _proposal.ProposalId, "Cancelled by operator on Desktop.");
            }
            catch
            {
            }
        }
        Close();
    }

    private sealed record TargetListItem(DiskCleanupTargetDto Target, string Label)
    {
        public override string ToString() => Label;
    }
}
namespace NetOps.Server.Services;

/// <summary>
/// Kiểm tra nhanh các mẫu lệnh phá hủy hệ thống/ổ đĩa trước khi đưa vào hàng đợi (CK08).
/// Không chặn xóa file/thư mục con thông thường và không chặn shutdown/reboot.
/// </summary>
public static class CommandGuard
{
    private static readonly string[] ProtectedRoots =
        ["/", "/*", "~", "~/*", "$home", "/etc", "/usr", "/var", "/bin", "/sbin", "/boot", "/root", "/home"];

    public static string? GetBlockedReason(string? commandText)
    {
        if (string.IsNullOrWhiteSpace(commandText))
            return null;

        // Gom nhiều khoảng trắng/xuống dòng về 1 dấu cách và đổi sang chữ thường để dễ kiểm tra bằng mắt.
        var cmd = string.Join(' ', commandText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .ToLowerInvariant();
        var tokens = cmd.Split([' ', '"', '\'', ';', '&', '|'], StringSplitOptions.RemoveEmptyEntries);

        if (cmd.Contains(":(){") && cmd.Contains(":|:&"))
            return "Phát hiện mẫu fork bomb gây treo máy.";

        if (tokens.Contains("--no-preserve-root"))
            return "Chặn lệnh xóa bỏ qua bảo vệ thư mục gốc.";

        if (tokens.Any(t => t.StartsWith("mkfs") || t is "mke2fs" or "wipefs" or "diskpart" or "diskpart.exe"))
            return "Chặn lệnh format hoặc phân vùng ổ đĩa.";

        if (tokens.Contains("format") && tokens.Any(t => t.Length == 2 && char.IsLetter(t[0]) && t[1] == ':'))
            return "Chặn lệnh format ổ đĩa Windows.";

        if (tokens.Contains("dd") && tokens.Any(t => t.StartsWith("of=/dev/") && t != "of=/dev/null"))
            return "Chặn lệnh dd ghi trực tiếp lên thiết bị /dev.";

        var hasRecursiveFlag = tokens.Any(t => t == "--recursive" || (t.StartsWith('-') && !t.StartsWith("--") && t.Contains('r')));
        if (tokens.Contains("rm") && hasRecursiveFlag && tokens.Any(t => ProtectedRoots.Contains(t == "/" ? "/" : t.TrimEnd('/'))))
            return "Chặn lệnh xóa đệ quy nhằm vào thư mục gốc hệ thống.";

        var hasWindowsDelete = tokens.Any(t => t is "remove-item" or "ri" or "del" or "erase" or "rd" or "rmdir");
        var hasWinRecursive = tokens.Any(t => t is "-r" or "-recurse" or "/s" || t.StartsWith("/s/"));
        if (hasWindowsDelete && hasWinRecursive && tokens.Any(t => t is "c:\\" or "c:\\*" or "c:\\windows" or "d:\\" or "d:\\*"))
            return "Chặn lệnh xóa đệ quy nhằm vào gốc ổ đĩa Windows.";

        return null;
    }
}

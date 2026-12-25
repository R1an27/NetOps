// === [CK12] START ===
// File cấu hình dữ liệu phát hành cho Trang tải NetOps v2 (docs/index.html).
// Bạn CHỈ cần cập nhật các trường đánh dấu TODO [CK12] ở Bước 5 sau khi phát hành lên GitHub Releases.

window.NETOPS_RELEASE_CONFIG = {
  // Đồng bộ từ Directory.Build.props (<Version>0.1.0-preview.1</Version>)
  version: "0.1.0-preview.1",

  // TODO [CK12]: Thay bằng Tag thật của bản phát hành trên GitHub Releases (ví dụ: "v0.1.0-preview.1")
  releaseTag: "v0.1.0-preview.1",

  // TODO [CK12]: Cập nhật ngày phát hành thật (ví dụ: "26/12/2026")
  publishedDate: "26/12/2026",

  // Kho lưu trữ và đường dẫn tải trực tiếp từ GitHub Releases
  githubRepoUrl: "https://github.com/R1an27/NetOps",
  releasePageUrl: "https://github.com/R1an27/NetOps/releases/latest",

  // TODO [CK12]: Giữ "/releases/latest/download" để luôn trỏ bản mới nhất,
  // hoặc khóa cứng theo tag: "https://github.com/R1an27/NetOps/releases/download/v0.1.0-preview.1"
  releaseDownloadBaseUrl: "https://github.com/R1an27/NetOps/releases/latest/download",

  // TODO [CK12]: Đường dẫn tới ảnh mã QR tùy chọn (ví dụ: "assets/qr-netops-download.png").
  // Để rỗng "" thì trang tự vẽ mã QR SVG chuẩn ISO/IEC 18004 bằng assets/qr-svg.js (hoạt động 100% offline).
  qrImagePath: "",

  // URL mặc định mã hóa trong QR khi mở cục bộ (file:// hoặc localhost).
  // Khi triển khai tĩnh trên VM qua HTTPS (hoặc domain công khai), download-app.js tự dùng window.location.origin + window.location.pathname.
  qrTargetUrl: "https://download.r1antech.online/",

  // Danh sách 4 gói phát hành chuẩn (Desktop CK12 + 3 gói Agent CK11) khớp 1-1 với file SHA256SUMS
  assets: [
    {
      id: "desktop-setup",
      fileName: "NetOps-Desktop-Setup.exe",
      displayName: "NetOps Desktop Setup",
      platform: "Windows 10/11 (x64)",
      kind: "desktop",
      description: "Bộ cài Desktop một chạm (Inno Setup, self-contained win-x64). Không cần cài .NET 10 Runtime.",
      // TODO [CK12]: Điền dung lượng thực tế sau khi build (ví dụ: "~68 MB")
      sizeLabel: "~49.5 MB",
      // TODO [CK12]: Dán chuỗi SHA-256 64 ký tự hex từ artifacts\release\SHA256SUMS
      sha256: "78dc02594a1755c289a22c94b17f027668ebe655d94b371de7ba1e289c755514"
    },
    {
      id: "agent-win-zip",
      fileName: "netops-agent-win-x64.zip",
      displayName: "NetOps Agent (Windows ZIP)",
      platform: "Windows 10/11 (x64)",
      kind: "agent",
      description: "Gói đầy đủ gồm NetOps.Agent.exe (self-contained) + script install-agent-windows.ps1 cài Windows Service quyền thấp.",
      // TODO [CK12]: Điền dung lượng thực tế từ artifacts\release\
      sizeLabel: "~31.3 MB",
      // TODO [CK12]: Dán chuỗi SHA-256 64 ký tự hex từ artifacts\release\SHA256SUMS
      sha256: "4c260b1b307062eae2b6f99d33127022685e955aa819773eff92a1a14e4eb718"
    },
    {
      id: "agent-win-exe",
      fileName: "netops-agent-win-x64.exe",
      displayName: "NetOps Agent (Windows Binary)",
      platform: "Windows 10/11 (x64)",
      kind: "agent",
      description: "Tệp thực thi đơn tự chứa (single-file) dùng cho script cài đặt/nâng cấp tự động trên Windows.",
      // TODO [CK12]: Điền dung lượng thực tế từ artifacts\release\
      sizeLabel: "~73.1 MB",
      // TODO [CK12]: Dán chuỗi SHA-256 64 ký tự hex từ artifacts\release\SHA256SUMS
      sha256: "8791bbede01aa54952c4b4413089a9748ee0bf5bf85f40ca51e21afe514cc8f6"
    },
    {
      id: "agent-linux-x64",
      fileName: "netops-agent-linux-x64",
      displayName: "NetOps Agent (Linux Binary)",
      platform: "Linux x86_64 (Ubuntu 24.04)",
      kind: "agent",
      description: "Tệp thực thi tự chứa cho Linux x64, tích hợp sẵn với script deploy/install-agent.sh (systemd service).",
      // TODO [CK12]: Điền dung lượng thực tế từ artifacts\release\
      sizeLabel: "~72.2 MB",
      // TODO [CK12]: Dán chuỗi SHA-256 64 ký tự hex từ artifacts\release\SHA256SUMS
      sha256: "9b7a2ffdcde7169e5c52d46329217bffd470ad64cb2b858fbc13abc5eec43afc"
    }
  ]
};
// === [CK12] END ===

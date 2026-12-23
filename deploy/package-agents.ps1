# [CK11] Script đóng gói bộ cài sạch NetOps.Agent cho Windows x64 và Linux x64 (self-contained, không cần .NET SDK)
param(
    [string]$OutputDir = "artifacts\release"
)

# Dừng ngay lập tức nếu bất kỳ lệnh publish/copy nào bị lỗi
$ErrorActionPreference = "Stop"

# Xác định đường dẫn gốc repository từ vị trí thư mục deploy\
$RepoRoot   = Resolve-Path (Join-Path $PSScriptRoot "..")
$AgentProj  = Join-Path $RepoRoot "src\NetOps.Agent\NetOps.Agent.csproj"
$OutRoot    = Join-Path $RepoRoot $OutputDir
$WinStage   = Join-Path $OutRoot "stage-win-x64"
$LinuxStage = Join-Path $OutRoot "stage-linux-x64"

# Xóa bản đóng gói cũ để đảm bảo thư mục phát hành hoàn toàn sạch
if (Test-Path $OutRoot) { Remove-Item $OutRoot -Recurse -Force }
New-Item -ItemType Directory -Path $WinStage, $LinuxStage -Force | Out-Null

Write-Host "[1/4] Dang publish NetOps.Agent cho Windows x64 (self-contained single-file)..."
dotnet publish $AgentProj -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None `
    -o $WinStage

Write-Host "[2/4] Dang publish NetOps.Agent cho Linux x64 (Ubuntu 24.04, self-contained single-file)..."
dotnet publish $AgentProj -c Release -r linux-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None `
    -o $LinuxStage

Write-Host "[3/4] Dang tao goi phat hanh sach (KHONG chua agent-id.txt hay client-secret.txt)..."
# Copy file binary lẻ đặt đúng tên asset mà install-agent.sh và install-agent-windows.ps1 sẽ tải
Copy-Item (Join-Path $WinStage "NetOps.Agent.exe") (Join-Path $OutRoot "netops-agent-win-x64.exe")
Copy-Item (Join-Path $LinuxStage "NetOps.Agent")   (Join-Path $OutRoot "netops-agent-linux-x64")

# Đóng gói file ZIP tiện lợi cho Windows (gồm binary + script cài đặt Windows)
$WinBundle = Join-Path $OutRoot "bundle-win"
New-Item -ItemType Directory -Path $WinBundle -Force | Out-Null
Copy-Item (Join-Path $WinStage "NetOps.Agent.exe")             (Join-Path $WinBundle "NetOps.Agent.exe")
Copy-Item (Join-Path $PSScriptRoot "install-agent-windows.ps1") (Join-Path $WinBundle "install-agent-windows.ps1")
Compress-Archive -Path "$WinBundle\*" -DestinationPath (Join-Path $OutRoot "netops-agent-win-x64.zip") -Force

# Dọn sạch các thư mục trung gian
Remove-Item $WinStage, $LinuxStage, $WinBundle -Recurse -Force

Write-Host "[4/4] Dang sinh file kiem tra toan ven SHA256SUMS (chuan LF cho ca Windows va Linux)..."
$assets = @("netops-agent-win-x64.exe", "netops-agent-win-x64.zip", "netops-agent-linux-x64")
$checksumLines = foreach ($name in $assets) {
    $hash = (Get-FileHash -Path (Join-Path $OutRoot $name) -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $name"  # Đúng chuẩn 2 dấu cách giữa hash và tên file của lệnh sha256sum
}
# Ghi file UTF-8 không BOM, xuống dòng LF (\n) để lệnh sha256sum trên Linux đọc thẳng không lỗi
[System.IO.File]::WriteAllText(
    (Join-Path $OutRoot "SHA256SUMS"),
    ($checksumLines -join "`n") + "`n",
    [System.Text.UTF8Encoding]::new($false))

Write-Host "`nHoan tat dong goi tai: $OutRoot"
Get-ChildItem $OutRoot | Format-Table Name, Length

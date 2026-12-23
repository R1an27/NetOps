# [CK11 - N12] Script cài đặt / nâng cấp / gỡ sạch NetOps Agent trên Windows 10/11 (không cần .NET SDK)
# Chạy bằng PowerShell quyền Administrator:
#   - Cài đặt / nâng cấp : .\install-agent-windows.ps1
#   - Gỡ cài đặt (giữ ID): .\install-agent-windows.ps1 -Uninstall
#   - Gỡ sạch toàn bộ    : .\install-agent-windows.ps1 -Uninstall -Purge
param(
    [string]$InstallDir = "C:\Program Files\NetOpsAgent",
    [string]$DataDir    = "C:\ProgramData\NetOps\Agent",
    [string]$ServiceName = "NetOpsAgent",
    [string]$HubUrl     = "https://api.r1antech.online/hubs/agents",
    [string]$TokenUrl   = "",
    [string]$ReleaseUrl = "https://github.com/R1an27/NetOps/releases/latest/download",
    [switch]$Uninstall,
    [switch]$Purge
)

$ErrorActionPreference = "Stop"

# [1] Kiểm tra quyền Administrator (bắt buộc để tạo Windows Service và đặt ACL trên ProgramData)
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Write-Error "LOI: Vui long mo PowerShell bang quyen Administrator (Run as Administrator)."
    exit 1
}

# [2] Chế độ gỡ cài đặt (-Uninstall)
if ($Uninstall) {
    Write-Host "Dang go cai dat $ServiceName..."
    if (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) {
        Stop-Service -Name $ServiceName -Force -ErrorAction SilentlyContinue
        sc.exe delete $ServiceName | Out-Null
        Start-Sleep -Seconds 2
    }
    # Đảm bảo không còn tiến trình NetOps.Agent nào chạy sót
    Get-Process -Name "NetOps.Agent" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

    if (Test-Path $InstallDir) {
        Remove-Item -Path $InstallDir -Recurse -Force
    }

    if ($Purge -and (Test-Path $DataDir)) {
        Remove-Item -Path $DataDir -Recurse -Force
        Write-Host "Da xoa sach thu muc du lieu $DataDir (-Purge)."
    } else {
        Write-Host "Da go xong! Thu muc du lieu $DataDir duoc giu lai (them -Purge neu muon xoa han)."
    }
    exit 0
}

# [3] Lấy file NetOps.Agent.exe (ưu tiên file đi kèm trong ZIP; nếu không có thì tải từ GitHub Releases + kiểm SHA256)
$ExePath = Join-Path $InstallDir "NetOps.Agent.exe"
$LocalExe = Join-Path $PSScriptRoot "NetOps.Agent.exe"
$TempDir = Join-Path $env:TEMP ("netops-install-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $TempDir -Force | Out-Null

try {
    if (Test-Path $LocalExe) {
        Write-Host "Dang dung file NetOps.Agent.exe co san canh script..."
        $SourceExe = $LocalExe
    } else {
        $AssetName = "netops-agent-win-x64.exe"
        $DownloadedExe = Join-Path $TempDir $AssetName
        Write-Host "Dang tai $AssetName tu $ReleaseUrl..."
        Invoke-WebRequest -Uri "$ReleaseUrl/$AssetName" -OutFile $DownloadedExe -UseBasicParsing

        # Tải SHA256SUMS (nếu có) và kiểm tra toàn vẹn tệp tải về trước khi cài
        try {
            $SumFile = Join-Path $TempDir "SHA256SUMS"
            Invoke-WebRequest -Uri "$ReleaseUrl/SHA256SUMS" -OutFile $SumFile -UseBasicParsing
            $expectedLine = Get-Content $SumFile | Where-Object { $_ -match "\s+$AssetName$" } | Select-Object -First 1
            if ($expectedLine) {
                $expectedHash = ($expectedLine -split '\s+')[0].ToLowerInvariant()
                $actualHash   = (Get-FileHash -Path $DownloadedExe -Algorithm SHA256).Hash.ToLowerInvariant()
                if ($expectedHash -ne $actualHash) {
                    throw "Sai lech SHA-256! Ky vong $expectedHash nhung nhan duoc $actualHash."
                }
                Write-Host "Kiem tra SHA-256 thanh cong: $actualHash"
            }
        } catch {
            Write-Warning "Khong tai/kiem tra duoc SHA256SUMS: $_"
        }

        $SourceExe = $DownloadedExe
    }

    # [4] Dừng dịch vụ cũ (nếu đang nâng cấp), chép binary mới vào Program Files
    if (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) {
        Stop-Service -Name $ServiceName -Force -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 2
    }

    New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
    Copy-Item -Path $SourceExe -Destination $ExePath -Force

    # [5] Tạo thư mục dữ liệu chuẩn C:\ProgramData\NetOps\Agent và khóa quyền ACL
    # Chỉ cho Administrators, SYSTEM và tài khoản dịch vụ quyền thấp LOCAL SERVICE truy cập (chặn user thường đọc secret)
    New-Item -ItemType Directory -Path $DataDir -Force | Out-Null
    icacls $DataDir /inheritance:r /grant:r "Administrators:(OI)(CI)F" "NT AUTHORITY\SYSTEM:(OI)(CI)F" "NT AUTHORITY\LOCAL SERVICE:(OI)(CI)M" | Out-Null

    # [6] Đăng ký Windows Service chạy quyền thấp (NT AUTHORITY\LocalService) và tự phục hồi khi gặp lỗi
    if (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) {
        sc.exe delete $ServiceName | Out-Null
        Start-Sleep -Seconds 2
    }

    sc.exe create $ServiceName `
        binPath= "`"$ExePath`"" `
        obj= "NT AUTHORITY\LocalService" `
        start= auto `
        DisplayName= "NetOps Monitoring & Remote Agent" | Out-Null
    sc.exe description $ServiceName "Dich vu chay ngam thu thap chi so he thong, gom log va thuc thi lenh NetOps." | Out-Null
    # Tự động khởi động lại sau 5s -> 10s -> 30s nếu dịch vụ crash
    sc.exe failure $ServiceName reset= 86400 actions= restart/5000/restart/10000/restart/30000 | Out-Null

    # [7] Gắn biến môi trường riêng cho Windows Service qua Registry (Windows SCM tự nạp trước khi Agent chạy)
    $svcEnv = @(
        "NETOPS_DATA_DIR=$DataDir",
        "NETOPS_HUB_URL=$HubUrl"
    )
    if (-not [string]::IsNullOrWhiteSpace($TokenUrl)) {
        $svcEnv += "NETOPS_TOKEN_URL=$TokenUrl"
    }
    Set-ItemProperty -Path "HKLM:\SYSTEM\CurrentControlSet\Services\$ServiceName" -Name "Environment" -Type MultiString -Value $svcEnv

    # [8] Kiểm tra client-secret.txt (không đóng gói sẵn secret chung trong bộ cài!)
    $SecretFile = Join-Path $DataDir "client-secret.txt"
    if (-not (Test-Path $SecretFile) -or [string]::IsNullOrWhiteSpace((Get-Content $SecretFile -Raw -ErrorAction SilentlyContinue))) {
        # Sinh/đọc agent-id.txt tại đúng $DataDir để in cho Admin cấp quyền trên Keycloak
        $env:NETOPS_DATA_DIR = $DataDir
        $agentId = (& $ExePath --show-id).Trim()
        # Áp lại ACL để đảm bảo file agent-id.txt mới sinh thuộc quyền LOCAL SERVICE đọc được
        icacls $DataDir /grant "NT AUTHORITY\LOCAL SERVICE:(OI)(CI)M" | Out-Null

        Write-Host ""
        Write-Host "Da cai dat service $ServiceName thanh cong (chua khoi dong vi chua co secret)."
        Write-Host "  1. Cap Client ID trong Keycloak : $agentId"
        Write-Host "  2. Luu Client Secret vao file   : $SecretFile"
        Write-Host "  3. Khoi dong service bang lenh  : Start-Service $ServiceName"
        exit 0
    }

    # Đã có secret -> khởi chạy ngay dịch vụ
    Start-Service -Name $ServiceName
    Get-Service -Name $ServiceName
    Write-Host "`nCai dat & khoi dong $ServiceName thanh cong!"
}
finally {
    if (Test-Path $TempDir) { Remove-Item -Path $TempDir -Recurse -Force -ErrorAction SilentlyContinue }
}

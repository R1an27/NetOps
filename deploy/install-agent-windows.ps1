param(
    [string]$InstallDir = "C:\Program Files\NetOpsAgent",
    [string]$ServiceName = "NetOpsAgent"
)

$ExePath = Join-Path $InstallDir "NetOps.Agent.exe"

# 1. Đóng gói NetOps.Agent thành file thực thi Windows x64
dotnet publish ..\src\NetOps.Agent\NetOps.Agent.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o $InstallDir

# 2. Đồng bộ danh tính & secret sang thư mục của tài khoản hệ thống (LocalSystem)
$UserDataDir = "$env:LOCALAPPDATA\NetOps\Agent"
$SystemDataDir = "C:\Windows\System32\config\systemprofile\AppData\Local\NetOps\Agent"
New-Item -ItemType Directory -Force -Path $SystemDataDir | Out-Null

if (Test-Path $UserDataDir) {
    Copy-Item "$UserDataDir\*" -Destination $SystemDataDir -Force
}

# 3. Gỡ dịch vụ cũ nếu tồn tại và đăng ký Windows Service tự bật cùng hệ điều hành
if (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) {
    sc.exe stop $ServiceName | Out-Null
    sc.exe delete $ServiceName | Out-Null
    Start-Sleep -Seconds 2
}

sc.exe create $ServiceName binPath= "`"$ExePath`"" start= auto DisplayName= "NetOps Monitoring & Remote Agent"
sc.exe description $ServiceName "Dich vu chay ngam thu thap chi so he thong va thuc thi lenh NetOps."
sc.exe failure $ServiceName reset= 86400 actions= restart/5000/restart/10000/restart/30000

# 4. Khởi chạy ngay lập tức
sc.exe start $ServiceName
Get-Service -Name $ServiceName

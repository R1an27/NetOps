# Lưu trữ bền vững với PostgreSQL (`netops` DB)

## 1. Tách biệt hai cơ sở dữ liệu

Cùng dùng chung container `postgres:16-alpine` trong [`compose.yaml`](../compose.yaml), nhưng **tách hoàn toàn database và tài khoản**:

- **`keycloak` (user `keycloak`):** phục vụ riêng máy chủ định danh Keycloak.
- **`netops` (user `netops`):** phục vụ riêng `NetOps.Server` thông qua `ConnectionStrings:netopsdb`. Role `netops` chỉ có quyền trên database `netops`, bị thu hồi quyền `CONNECT` vào database `keycloak`.

## 2. 7 bảng nghiệp vụ cốt lõi (`snake_case`)

| Bảng | Vai trò | Task sử dụng |
| --- | --- | --- |
| `agents` | Danh bạ Agent đã đăng ký (tự nạp lại khi Server restart) | CK01, CK08, CK11 |
| `command_executions` | Lịch sử lệnh đã chạy, thời gian, exit code và Output (`<= 128 KB`) | CK04, CK08, CK11 |
| `alert_rules` | Quy tắc ngưỡng cảnh báo CPU/RAM/Disk và mất kết nối | CK06, CK10 |
| `alert_events` | Sự kiện cảnh báo theo vòng đời `Firing -> Acknowledged -> Resolved` | CK06, CK08, CK10 |
| `disk_cleanup_proposals` | Đề xuất dọn ổ cứng kèm `dry_run_targets_json` và giờ hẹn Admin duyệt | CK07, CK08, CK10 |
| `audit_logs` | Nhật ký kiểm toán thao tác quản trị (`details_json`) | CK04, CK08, CK11 |
| `agent_log_entries` | Nhật ký `WARN/ERROR` đa máy và đánh dấu IP brute-force SSH | CK09, CK10 |

## 3. Khởi tạo & nâng cấp trên VM

1. **Triển khai mới (volume `postgres_data` trống):** `compose.yaml` tự gắn [`infra/postgres/init/01-create-netops-db.sh`](../infra/postgres/init/01-create-netops-db.sh) vào `/docker-entrypoint-initdb.d/` để tạo sẵn role và database `netops`.
2. **Nâng cấp VM đã có dữ liệu Keycloak sẵn:** thêm `NETOPS_DB_USER` và `NETOPS_DB_PASSWORD` vào `.env`, rồi chạy một lần:

```sh
sh infra/postgres/ensure-netops-db.sh
```

3. **EF Core migrations:** mặc định `Database:AutoMigrate=true` sẽ tự áp dụng migration khi `NetOps.Server` khởi động có `ConnectionStrings:netopsdb`. Khi chạy offline/unit test không cấu hình chuỗi kết nối này, Server tự bỏ qua bước migration. Khi cần chạy tay:

```powershell
dotnet tool run dotnet-ef database update --project src/NetOps.Server/NetOps.Server.csproj
```

## 4. Diễn tập sao lưu & khôi phục (`pg_dump` / `pg_restore`)

Sao lưu cả hai database `netops` và `keycloak` kèm `SHA256SUMS`:

```sh
sh infra/postgres/backup-db.sh --target all
```

Khôi phục kiểm chứng sang database staging (không ghi đè database đang chạy):

```sh
sh infra/postgres/restore-db.sh \
  --file backups/postgres/<timestamp>/netops-<timestamp>.dump \
  --db netops_restore_test \
  --recreate
```

# Tài liệu API CK04 — Lịch sử lệnh, Output đối chiếu, Top lệnh & Autocomplete (cho CK05)

Tài liệu này mô tả 4 REST API cốt lõi của **CK04** trên `NetOps.Server` để `NetOps.Desktop` (**CK05**) tích hợp:
- Cửa sổ **lịch sử thực thi & đối chiếu Output** (`OutputText` / `ErrorOutputText`, trạng thái, exit code, cờ cắt ngưỡng 128 KB).
- Nút **Top lệnh** hay dùng nhất theo hệ điều hành.
- Thanh gợi ý lệnh **Autocomplete** từ lịch sử thực thi theo hệ điều hành (`Windows` / `Linux`).

> **Xác thực chung:** Tất cả endpoint yêu cầu `Authorization: Bearer <access_token>` (OIDC PKCE từ Keycloak realm `netops`) và policy `RunCommands` (`NetOpsAdmin`, `NetOpsOperator`). Thiếu token trả `401 Unauthorized`; thiếu quyền (`NetOpsViewer` hoặc xem lệnh người khác) trả `403 Forbidden`; chưa cấu hình `ConnectionStrings:netopsdb` trả `503 Service Unavailable`.

---

## 1. Tra cứu lịch sử thực thi lệnh (`GET /api/commands/history`)

- **Phân tách dữ liệu theo quyền:**
  - `NetOpsOperator`: chỉ xem được các lệnh do **chính mình gửi** (tham số `requestedByUserId` bị bỏ qua).
  - `NetOpsAdmin`: xem toàn bộ lệnh và có thể lọc theo `requestedByUserId`.
- **Query parameters (tùy chọn):**
  - `agentId`, `os` (`Windows` | `Linux` | `macOS` | `Unknown` | `All`), `status` (`Queued` | `Running` | `Completed` | `Failed` | `TimedOut` | `Cancelled` | `AgentOffline` | `Interrupted`), `search` (tìm trong `CommandText`, `NormalizedCommand`, `AgentId`), `requestedByUserId` (chỉ Admin), `page` (mặc định `1`), `pageSize` (`1..100`, mặc định `20`).
- **Response `200 OK`:** `PagedResultDto<CommandExecutionSummaryDto>` (`items`, `page`, `pageSize`, `totalCount`).

## 2. Xem chi tiết & Output đối chiếu (`GET /api/commands/{commandId}`)

- **Mã lỗi:** `404 Not Found` (không tồn tại) hoặc `403 Forbidden` (`NetOpsOperator` truy cập lệnh của người khác).
- **Response `200 OK` (`CommandExecutionDetailDto`):**
```json
{
  "commandId": "9f1c2e7a3b4c4d8eab1234567890abcd",
  "agentId": "win-lab-01",
  "executionChannel": "Agent",
  "commandText": "df -h",
  "normalizedCommand": "df -h",
  "osPlatform": "Linux",
  "requestedByUserId": "5a91f3...",
  "requestedByUsername": "vuong",
  "status": "Completed",
  "exitCode": 0,
  "timeoutSeconds": 60,
  "outputText": "/dev/sda1  40G  18G  20G  48% /\n",
  "errorOutputText": "",
  "outputBytes": 34,
  "isOutputTruncated": false,
  "createdAtUtc": "2026-12-09T15:00:00Z",
  "startedAtUtc": "2026-12-09T15:00:01Z",
  "completedAtUtc": "2026-12-09T15:00:01Z"
}
```
> Nếu `isOutputTruncated == true`, UI CK05 cần thông báo output đã cắt gọn tại mức tối đa **128 KB UTF-8**.

## 3. Top lệnh theo OS (`GET /api/commands/top`)

- **Query parameters:** `os`, `agentId`, `limit` (`1..50`, mặc định `10`). Operator chỉ thống kê trên lịch sử của chính mình; Admin thống kê toàn hệ thống.
- **Response `200 OK` (`List<TopCommandDto>`):** `{ normalizedCommand, osPlatform, executionCount, successCount, lastUsedAtUtc }`.

## 4. Gợi ý Autocomplete từ lịch sử (`GET /api/commands/autocomplete`)

- **Query parameters:** `q` (chuỗi đang gõ), `os`, `agentId`, `limit` (`1..20`, mặc định `10`). Ưu tiên lệnh bắt đầu bằng `q`, sau đó tới lệnh chứa `q`, sắp xếp theo tần suất dùng.
- **Response `200 OK` (`List<CommandSuggestionDto>`):** `{ commandText, normalizedCommand, osPlatform, executionCount, lastUsedAtUtc }`.

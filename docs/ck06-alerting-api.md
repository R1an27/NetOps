# Tài liệu API CK06 — Quản lý Quy tắc, Sự kiện Cảnh báo & SignalR (cho CK10)

Tài liệu này mô tả 6 REST API cốt lõi và sự kiện SignalR của **CK06** trên `NetOps.Server` để `NetOps.Desktop` (**CK10**) tích hợp.

> **Xác thực & RBAC:** Tất cả REST endpoint yêu cầu `Authorization: Bearer <access_token>` (OIDC PKCE từ Keycloak realm `netops`). Thiếu token trả `401 Unauthorized`; thiếu quyền trả `403 Forbidden`; chưa cấu hình `ConnectionStrings:netopsdb` trả `503 Service Unavailable`.

---

## 1. Quản lý Alert Rules & Events

| Endpoint | Quyền | Chức năng | Response / Mã lỗi |
|---|---|---|---|
| `GET /api/alerts/rules` | `ReadMetrics` | Lấy danh sách rule theo tên | `200 OK` (`List<AlertRuleDto>`) |
| `POST /api/alerts/rules` | `AdminOnly` | Tạo rule mới (kèm ghi `audit_logs`) | `201 Created` / `400 Bad Request` |
| `PUT /api/alerts/rules/{id}` | `AdminOnly` | Cập nhật rule (nếu `isEnabled = false`, tự `Resolved` các event đang mở của rule) | `200 OK` / `404` / `400` |
| `DELETE /api/alerts/rules/{id}` | `AdminOnly` | Xóa rule & tự `Resolved` mọi event đang mở (không để mồ côi) | `204 No Content` / `404` |
| `GET /api/alerts/events` | `ReadMetrics` | Tra cứu lịch sử event (`agentId`, `status`, `severity`, `metricType`, `page`, `pageSize`) | `200 OK` (`PagedResultDto<AlertEventDto>`) |
| `POST /api/alerts/events/{id}/acknowledge` | `RunCommands` | Chuyển `Firing -> Acknowledged` nguyên tử (tắt nhắc lại Telegram/Discord, lưu `audit_logs`, đẩy SignalR) | `200 OK` / `404` / `409 Conflict` (nếu đã `Resolved`) |

**Validation cho `UpsertAlertRuleRequest`:**
- `name`: 1–200 ký tự; `agentId`: `null` (toàn hệ thống) hoặc ID tồn tại trong `agents`.
- `metricType`: `"cpu_percent"` | `"memory_percent"` (ngưỡng `(0, 100]`), `"disk_free_gb"` (ngưỡng `>= 0`), `"agent_offline"` (ngưỡng `>= 1` giây).
- `operator`: `"GreaterThan"` | `"GreaterThanOrEqual"` | `"LessThan"` | `"LessThanOrEqual"`.
- `forDurationSeconds`: `0..86400`; `severity`: `"Info"` | `"Warning"` | `"Critical"`.

---

## 2. Sự kiện SignalR Realtime (`/hubs/netops`)

Khi Desktop kết nối `/hubs/netops` với quyền `ReadMetrics` (`NetOpsAdmin`, `NetOpsOperator`, `NetOpsViewer`), Server tự đưa vào group `"netops-alerts"` và phát sự kiện `"AlertNotification"` với payload `AlertNotificationDto` (`eventType`: `"Fired"` | `"Reminder"` | `"Acknowledged"` | `"Resolved"`, `alert`: `AlertEventDto`, `sentAtUtc`).

---

## 3. Cấu hình Telegram & Discord (bảo mật secret)

Không commit token/webhook thật vào mã nguồn. Khai báo qua `.env` (khi chạy Docker Compose):
```ini
ALERT_TELEGRAM_BOT_TOKEN=
ALERT_TELEGRAM_CHAT_ID=
ALERT_DISCORD_WEBHOOK_URL=
```
Hoặc `dotnet user-secrets` ở máy dev (`Alerting:Telegram:BotToken`, `Alerting:Telegram:ChatId`, `Alerting:Discord:WebhookUrl`).

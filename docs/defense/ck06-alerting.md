# Tài liệu Bảo vệ Cuối kỳ — CK06: Hệ thống Cảnh báo Ngưỡng, Mất kết nối & Thông báo (Bản tối giản .NET 10)

## 1. Sơ đồ luồng dữ liệu

```mermaid
flowchart LR
    A["NetOps.Agent"] -->|"Heartbeat 5s"| ACM["AgentConnectionManager\n(Active + _lastSeenUtc)"]
    MON["AlertMonitorService\n(BackgroundService + PeriodicTimer 10s)"] -->|"Đọc metric tươi / stale / lastSeen"| ACM
    MON <-->|"1. Sync LastSeen 60s\n2. Rules + Open AlertEvents"| DB[("PostgreSQL\nalert_rules, alert_events, agents, audit_logs")]
    MON -->|"Fired / Reminder / Resolved"| NOTIF["AlertNotificationService\n(HttpClient timeout 5s, no retry)"]
    NOTIF -->|"SignalR Group netops-alerts"| DESK["NetOps.Desktop (CK10)"]
    NOTIF -->|"HTTPS POST song song"| EXT["Telegram Bot / Discord Webhook"]
    DESK -->|"REST /api/alerts/*"| API["AlertEndpoints\n(MapGroup + ExecutionStrategy tx)"]
    API <--> DB
```

---

## 2. File, Class, Method & Phạm vi dòng thực tế

| File (tổng dòng) | Class / Thành phần trọng tâm | Dòng | Vai trò |
|---|---|---:|---|
| [AlertDtos.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Shared/AlertDtos.cs) (85) | `AlertRuleDto`, `UpsertAlertRuleRequest` (DataAnnotations), `AlertEventDto`, `AlertNotificationDto` | L8–85 | Hợp đồng JSON + ràng buộc input cho CK10 |
| [AlertingOptions.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Services/AlertingOptions.cs) (39) | `AlertingOptions`, `TelegramAlertOptions`, `DiscordAlertOptions` | L6–39 | Cấu hình chu kỳ 10s, stale 30s, grace 35s, cooldown 300s |
| [AlertNotificationService.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Services/AlertNotificationService.cs) (99) | `NotifyAsync`, `PostWebhookAsync`, `Dispose` | L39–98 | Đẩy SignalR group + POST song song Telegram/Discord bằng `HttpClient` riêng (timeout 5s, không retry, không log URL/token) |
| [AlertMonitorService.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Services/AlertMonitorService.cs) (274) | `ExecuteAsync`, `EnsureDefaultRulesAsync`, `EvaluateOnceAsync`, `EvaluateOffline`, `EvaluateResource`, `ApplyThresholdResult` | L28–273 | Gộp `BackgroundService` + engine đánh giá có `SemaphoreSlim` chống chạy chồng, sync `LastSeenUtc`, xử lý `ForDuration`/`Stale`/`Cooldown` |
| [AlertEndpoints.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Endpoints/AlertEndpoints.cs) (278) | `MapAlertEndpoints`, `ValidateRuleAsync` | L14–277 | 6 REST API (`/rules`, `/events`, `/acknowledge` tôn trọng `rule.NotifyDesktop`) dùng `NetOpsDbContext` scoped, `ExecuteUpdateAsync` + transaction tường minh & `RequireDbFilter` (`503`) |
| [AgentConnectionManager.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Services/AgentConnectionManager.cs) (160) | `_lastSeenUtc`, `TimeProvider`, `TryGetLastSeenUtc` | L31–119 | Lưu mốc heartbeat phục vụ tính offline > 30s và unit test thời gian xác định |
| [NetOpsHub.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Hubs/NetOpsHub.cs) (194) | `OnConnectedAsync` | L43–59 | Kiểm tra policy `"ReadMetrics"` qua `IAuthorizationService` trước khi thêm vào `"netops-alerts"` |
| [Program.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Program.cs) (445) & [appsettings.json](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/appsettings.json) (31) | DI + `Logging:System.Net.Http.HttpClient:Warning` | L90–96, 437 | Đăng ký dịch vụ CK06 và chặn logger HttpClient in URL chứa secret |
| [.env.example](file:///c:/Users/vuong/Documents/NetOps/.env.example) (20) & [compose.yaml](file:///c:/Users/vuong/Documents/NetOps/compose.yaml) (111) | `ALERT_TELEGRAM_*`, `ALERT_DISCORD_WEBHOOK_URL` | L88–90 | Truyền webhook bí mật qua biến môi trường Docker |
| [AlertingTests.cs](file:///c:/Users/vuong/Documents/NetOps/tests/NetOps.Server.Tests/AlertingTests.cs) (422) & [NetOpsDatabaseTests.cs](file:///c:/Users/vuong/Documents/NetOps/tests/NetOps.Server.Tests/NetOpsDatabaseTests.cs) (482) | 6 ca test CK06 + test PostgreSQL 16 (khi set `NETOPS_TEST_POSTGRES`) | L16–481 | Kiểm thử `ForDuration`, `StartupGrace`, stale, spam/acknowledge/trùng lặp, bảo vệ secret, RBAC, rule delete & 503 |

---

## 3. Lý do chọn giải pháp & Giới hạn còn tồn tại

1. **Gộp `BackgroundService` + Evaluation Engine thành 1 class `AlertMonitorService` và tách CRUD sang `AlertEndpoints` dùng `NetOpsDbContext`:** Giảm từ ~1,279 dòng xuống một nửa, không lặp code, đồng thời vá race condition giữa vòng đánh giá và `Acknowledge` bằng `SemaphoreSlim` + `ExecuteUpdateAsync` trong transaction.
2. **`AlertNotificationService` tự quản lý `HttpClient` riêng thay vì `IHttpClientFactory`:** Vì `NetOps.ServiceDefaults` bật mặc định `AddStandardResilienceHandler()` (tự retry HTTP) và `IHttpClientFactory` log URL ở mức `Information` có thể làm lộ BotToken Telegram/Discord URL. Dùng `HttpClient` riêng vừa tắt retry mù quáng vừa giữ log sạch.
3. **Giới hạn đã biết:**
   - Mốc đếm `_breachSinceUtc` nằm trong RAM: nếu Server restart, bộ đếm `ForDurationSeconds` tính lại từ đầu (nhưng các event đang `Firing`/`Acknowledged` trong PostgreSQL vẫn được giữ nguyên để không bắn trùng).
   - Hiện mới kiểm thử tự động trên SQLite in-memory; kiểm thử PostgreSQL 16 thực tế chưa chạy được trên máy dev do Docker Desktop đang tắt (xem mục 4).

---

## 4. Khó khăn thực tế, Build / Run / Test & Thứ tự đọc code

- **Bẫy EF Core `HasDefaultValue(30)` khi `POST /api/alerts/rules` với `ForDurationSeconds = 0` hoặc `IsEnabled = false`:** Dùng transaction tường minh (`CreateExecutionStrategy` + `ChangeTracker.Clear()` + `BeginTransactionAsync`) để ghi lại giá trị thực trước khi commit mà không sửa migration `InitialNetOpsSchema`.
- **Lệnh kiểm tra:**
  ```powershell
  dotnet build NetOps.sln
  dotnet test tests/NetOps.Server.Tests/NetOps.Server.Tests.csproj --no-build
  dotnet tool run dotnet-ef migrations has-pending-model-changes --project src/NetOps.Server/NetOps.Server.csproj --no-build
  ```

**Thứ tự đọc code:**
1. [AlertDtos.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Shared/AlertDtos.cs) & [AlertingOptions.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Services/AlertingOptions.cs)
2. [AlertNotificationService.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Services/AlertNotificationService.cs) & [NetOpsHub.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Hubs/NetOpsHub.cs)
3. [AlertMonitorService.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Services/AlertMonitorService.cs)
4. [AlertEndpoints.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Endpoints/AlertEndpoints.cs) → [AlertingTests.cs](file:///c:/Users/vuong/Documents/NetOps/tests/NetOps.Server.Tests/AlertingTests.cs)

# Tài liệu Bảo vệ Cuối kỳ — CK04: Lưu trữ Lịch sử Lệnh, Output 128 KB, Top lệnh & Audit (Bản tối giản .NET 10)

## 1. Sơ đồ luồng dữ liệu

```mermaid
flowchart LR
    D["NetOps.Desktop"] -->|"1. SubmitCommand / StopCommand"| HUB["NetOpsHub (/hubs/netops)"]
    HUB -->|"2a. Queued + audit_logs (1 SaveChangesAsync)"| DB[("PostgreSQL\ncommand_executions & audit_logs")]
    HUB -->|"2b. RunCommandMessage (giữ nguyên CommandText gốc)"| RMQ["RabbitMQ\nagent-commands-queue"]
    RMQ -->|"3. Consume"| CON["CommandConsumer"]
    CON -->|"4a. Offline/Send lỗi -> FinishWithErrorAsync"| DB
    CON -->|"4b. ReceiveCommand -> ExecuteUpdateAsync(Running)"| A["NetOps.Agent"]
    A -->|"5. SendCommandOutput chunks"| AH["AgentHubService (/hubs/agents)"]
    AH -->|"6a. Realtime CommandOutputReceived"| D
    AH -->|"6b. AppendOutputChunk (RAM <= 128 KB UTF-8)"| BUF["CommandHistoryService (_buffers)"]
    AH -->|"7. IsCompleted / Disconnect -> FinishCommandAsync"| DB
```

---

## 2. File, Class, Method & Phạm vi dòng thực tế

| File (tổng dòng) | Class / Method trọng tâm | Dòng | Vai trò |
|---|---|---:|---|
| [CommandHistoryDtos.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Shared/CommandHistoryDtos.cs) (74) | `PagedResultDto<T>`, `CommandExecutionSummaryDto`, `CommandExecutionDetailDto`, `TopCommandDto`, `CommandSuggestionDto` | L6–74 | Hợp đồng JSON trả cho Desktop (CK05) |
| [AuditDbExtensions.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Data/AuditDbExtensions.cs) (67) | `GetUserId`, `GetUsername`, `IsAdminAsync`, `ResolvePrimaryRoleAsync`, `AddAuditLog` | L12–66 | Tận dụng `IAuthorizationService` (policy Keycloak) và ghi `audit_logs` cùng `DbContext` |
| [CommandHistoryService.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Services/CommandHistoryService.cs) (318) | `NormalizeCommand`, `TruncateUtf8`, `RecordSubmittedAsync`, `MarkDispatchedAsync`, `AppendOutputChunk`, `CompleteFromAgentAsync`, `MarkConnectionDisconnectedAsync`, `RecoverInterruptedOnStartupAsync`, `FinishCommandAsync` | L42–317 | Quản lý RAM buffer `<= 128 KB UTF-8` (có TTL tự dọn), giữ nguyên `CommandText` gốc, ghi `Queued`/`Running`/trạng thái kết thúc, thu hồi `Interrupted` lúc khởi động |
| [CommandHistoryEndpoints.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Endpoints/CommandHistoryEndpoints.cs) (183) | `MapCommandHistoryEndpoints`, `RequireDbFilter`, `BuildScopedQueryAsync`, `QueryGroupedStatsAsync` | L17–182 | 4 REST API `/api/commands/{history, {commandId}, top, autocomplete}` dùng `NetOpsDbContext` trực tiếp qua `IDbContextFactory` |
| [NetOpsHub.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Hubs/NetOpsHub.cs) (194) | `SubmitCommand`, `StopCommand` | L65–193 | Ghi `Queued` + audit (`CommandSubmitted` / `CommandQueueFailed`), gắn `RequestedByUserId` vào `CommandRoute`, chặn Operator dừng lệnh của người khác |
| [CommandConsumer.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Consumers/CommandConsumer.cs) (116) | `Consume`, `NotifyTerminalErrorAsync` | L32–115 | Đẩy lệnh xuống Agent (1 lần, không retry mù quáng), cập nhật `Running` / `AgentOffline` / `Failed` |
| [AgentHubService.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Services/AgentHubService.cs) (151) | `SendCommandOutput`, `OnDisconnectedAsync` | L88–150 | Chuyển tiếp realtime về Desktop, gom buffer RAM, luôn dọn đúng lệnh của `Context.ConnectionId` khi disconnect |
| [DatabaseServiceExtensions.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Data/DatabaseServiceExtensions.cs) (71) | `InitializeNetOpsDatabaseAsync` | L59–70 | Gọi `RecoverInterruptedOnStartupAsync` đóng các lệnh dở từ phiên Server trước |
| [Program.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Program.cs) (445) | Policy `AdminOnly`, DI & `MapCommandHistoryEndpoints` | L77–96, 436 | Đăng ký phân quyền và nhóm endpoint CK04 |
| [TestInfrastructure.cs](file:///c:/Users/vuong/Documents/NetOps/tests/NetOps.Server.Tests/TestInfrastructure.cs) (165) & [CommandHistoryTests.cs](file:///c:/Users/vuong/Documents/NetOps/tests/NetOps.Server.Tests/CommandHistoryTests.cs) (296) | 5 test chính | L14–257 | Kiểm thử cắt UTF-8, gom chunk, fast reconnect, chống giả mạo Agent, RBAC & 503 khi thiếu DB |

---

## 3. Lý do chọn giải pháp & Giới hạn còn tồn tại

1. **Gom chunk trong RAM (`_buffers`) và chỉ flush DB 1 lần khi kết thúc:** Giữ stream SignalR mượt cho Desktop, tránh ghi PostgreSQL từng dòng.
   - *Giới hạn:* Nếu Server bị tắt đột ngột (`SIGKILL`/mất điện) khi lệnh đang chạy, phần output còn nằm trong RAM chưa flush sẽ mất; khi bật lại `RecoverInterruptedOnStartupAsync` chuyển trạng thái lệnh sang `Interrupted` bằng 1 lệnh `ExecuteUpdateAsync`.
2. **Dùng `IAuthorizationService` & `ExecuteUpdateAsync` của ASP.NET Core / EF Core 10:** Xóa bỏ lớp parse JSON `realm_access` viết tay và 4 hàm xả buffer trùng lặp trước đây.
3. **Cắt UTF-8 theo byte biên (`TruncateUtf8`):** Xử lý đúng cả ký tự tiếng Việt 3 byte lẫn emoji 4 byte trong ngân sách chung `128 * 1024` byte cho `Stdout + Stderr`.
4. **Không retry mù quáng lệnh SignalR trong `CommandConsumer`:** Nếu `SendAsync("ReceiveCommand")` lỗi, Consumer đánh dấu `Failed` và báo Desktop ngay thay vì ném lỗi cho MassTransit thử lại 3 lần (tránh chạy lặp lệnh có side-effect).

---

## 4. Khó khăn thực tế & Cách khắc phục

- **Minimal APIs suy diễn `IDbContextFactory<NetOpsDbContext>?` thành `[FromBody]` khi chạy offline:** Khi Server khởi động không có `ConnectionStrings:netopsdb`, DI không đăng ký `IDbContextFactory`. Minimal APIs báo `InvalidOperationException` ở mọi GET endpoint nếu thiếu `[FromServices]`. Khắc phục bằng cách gắn `[FromServices]` cho tham số `dbFactory` để `RequireDbFilter` chạy trước và trả chuẩn `503 Service Unavailable`.
- **Chiếm quyền/giả mạo `CommandOutput` khi `CommandRoute` hết TTL:** Bổ sung kiểm tra `buffer.AgentId == agentId` và `entity.AgentId == expectedAgentId && entity.CompletedAtUtc is null` ngay trong `CommandHistoryService`.

---

## 5. Cấu hình, Build, Run, Test & Thứ tự đọc code

```powershell
dotnet build NetOps.sln
dotnet test tests/NetOps.Server.Tests/NetOps.Server.Tests.csproj --no-build
dotnet tool run dotnet-ef migrations has-pending-model-changes --project src/NetOps.Server/NetOps.Server.csproj --no-build
```

**Thứ tự đọc code (từ trên xuống theo vòng đời 1 lệnh):**
1. [CommandHistoryDtos.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Shared/CommandHistoryDtos.cs) & [AuditDbExtensions.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Data/AuditDbExtensions.cs)
2. [NetOpsHub.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Hubs/NetOpsHub.cs) → [CommandConsumer.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Consumers/CommandConsumer.cs) → [AgentHubService.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Services/AgentHubService.cs)
3. [CommandHistoryService.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Services/CommandHistoryService.cs)
4. [CommandHistoryEndpoints.cs](file:///c:/Users/vuong/Documents/NetOps/src/NetOps.Server/Endpoints/CommandHistoryEndpoints.cs) → [CommandHistoryTests.cs](file:///c:/Users/vuong/Documents/NetOps/tests/NetOps.Server.Tests/CommandHistoryTests.cs)

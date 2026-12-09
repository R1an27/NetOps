using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NetOps.Server.Data;
using NetOps.Server.Data.Entities;
using NetOps.Server.Services;
using NetOps.Shared;

namespace NetOps.Server.Endpoints;

/// <summary>
/// Các REST endpoint tối giản cho CK06 & tích hợp CK10: quản lý AlertRule, tra cứu AlertEvent và Acknowledge.
/// </summary>
public static class AlertEndpoints
{
    public static IEndpointRouteBuilder MapAlertEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/alerts")
            .AddEndpointFilter(CommandHistoryEndpoints.RequireDbFilter);

        group.MapGet("/rules", async (
            [FromServices] IDbContextFactory<NetOpsDbContext>? dbFactory, CancellationToken ct = default) =>
        {
            await using var db = await dbFactory!.CreateDbContextAsync(ct);
            var rules = await db.AlertRules.AsNoTracking()
                .OrderBy(x => x.Name)
                .Select(x => new AlertRuleDto(
                    x.Id, x.Name, x.AgentId, x.MetricType, x.Operator, x.ThresholdValue,
                    x.ForDurationSeconds, x.Severity, x.NotifyDesktop, x.NotifyExternal,
                    x.IsEnabled, x.CreatedBy, x.CreatedAtUtc, x.UpdatedAtUtc))
                .ToListAsync(ct);

            return Results.Ok(rules);
        }).WithName("GetAlertRules").RequireAuthorization("ReadMetrics");

        group.MapPost("/rules", async (
            UpsertAlertRuleRequest request, ClaimsPrincipal user, IAuthorizationService auth,
            [FromServices] IDbContextFactory<NetOpsDbContext>? dbFactory, TimeProvider time, CancellationToken ct = default) =>
        {
            await using var db = await dbFactory!.CreateDbContextAsync(ct);
            var (agentId, error) = await ValidateRuleAsync(db, request, ct);
            if (error is not null) return Results.BadRequest(new { error });

            var now = time.GetUtcNow().UtcDateTime;
            var actorRole = await auth.ResolvePrimaryRoleAsync(user);
            var entity = new AlertRuleEntity
            {
                Id = Guid.NewGuid(),
                Name = request.Name.Trim(),
                AgentId = agentId,
                MetricType = request.MetricType.Trim(),
                Operator = request.Operator.Trim(),
                ThresholdValue = request.ThresholdValue,
                ForDurationSeconds = request.ForDurationSeconds,
                Severity = request.Severity.Trim(),
                NotifyDesktop = request.NotifyDesktop,
                NotifyExternal = request.NotifyExternal,
                IsEnabled = request.IsEnabled,
                CreatedBy = user.GetUsername(user.GetUserId()),
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            // Dùng transaction rõ ràng để xử lý EF Core HasDefaultValue(30/true) và ghi audit_logs nguyên tử.
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                db.AlertRules.Add(entity);
                db.AddAuditLog(user, actorRole, "AlertRuleCreated", "AlertRule", entity.Id.ToString(),
                    details: new { entity.Name, entity.MetricType, entity.Operator, entity.ThresholdValue, entity.AgentId });
                await db.SaveChangesAsync(ct);

                if (entity.ForDurationSeconds != request.ForDurationSeconds || entity.NotifyDesktop != request.NotifyDesktop
                    || entity.NotifyExternal != request.NotifyExternal || entity.IsEnabled != request.IsEnabled)
                {
                    entity.ForDurationSeconds = request.ForDurationSeconds;
                    entity.NotifyDesktop = request.NotifyDesktop;
                    entity.NotifyExternal = request.NotifyExternal;
                    entity.IsEnabled = request.IsEnabled;
                    await db.SaveChangesAsync(ct);
                }

                await tx.CommitAsync(ct);
            });

            return Results.Created($"/api/alerts/rules/{entity.Id}", ToRuleDto(entity));
        }).WithName("CreateAlertRule").RequireAuthorization("AdminOnly");

        group.MapPut("/rules/{id:guid}", async (
            Guid id, UpsertAlertRuleRequest request, ClaimsPrincipal user, IAuthorizationService auth,
            [FromServices] IDbContextFactory<NetOpsDbContext>? dbFactory, TimeProvider time, CancellationToken ct = default) =>
        {
            await using var db = await dbFactory!.CreateDbContextAsync(ct);
            var entity = await db.AlertRules.FindAsync([id], ct);
            if (entity is null) return Results.NotFound();

            var (agentId, error) = await ValidateRuleAsync(db, request, ct);
            if (error is not null) return Results.BadRequest(new { error });

            var now = time.GetUtcNow().UtcDateTime;
            entity.Name = request.Name.Trim();
            entity.AgentId = agentId;
            entity.MetricType = request.MetricType.Trim();
            entity.Operator = request.Operator.Trim();
            entity.ThresholdValue = request.ThresholdValue;
            entity.ForDurationSeconds = request.ForDurationSeconds;
            entity.Severity = request.Severity.Trim();
            entity.NotifyDesktop = request.NotifyDesktop;
            entity.NotifyExternal = request.NotifyExternal;
            entity.IsEnabled = request.IsEnabled;
            entity.UpdatedAtUtc = now;

            if (!entity.IsEnabled)
            {
                var openEvents = await db.AlertEvents
                    .Where(x => x.RuleId == id && (x.Status == "Firing" || x.Status == "Acknowledged"))
                    .ToListAsync(ct);
                foreach (var ev in openEvents) { ev.Status = "Resolved"; ev.ResolvedAtUtc = now; }
            }

            var actorRole = await auth.ResolvePrimaryRoleAsync(user);
            db.AddAuditLog(user, actorRole, "AlertRuleUpdated", "AlertRule", entity.Id.ToString(),
                details: new { entity.Name, entity.IsEnabled, entity.ThresholdValue });
            await db.SaveChangesAsync(ct);

            return Results.Ok(ToRuleDto(entity));
        }).WithName("UpdateAlertRule").RequireAuthorization("AdminOnly");

        group.MapDelete("/rules/{id:guid}", async (
            Guid id, ClaimsPrincipal user, IAuthorizationService auth,
            [FromServices] IDbContextFactory<NetOpsDbContext>? dbFactory, TimeProvider time, CancellationToken ct = default) =>
        {
            await using var db = await dbFactory!.CreateDbContextAsync(ct);
            var entity = await db.AlertRules.FindAsync([id], ct);
            if (entity is null) return Results.NotFound();

            var now = time.GetUtcNow().UtcDateTime;
            var openEvents = await db.AlertEvents
                .Where(x => x.RuleId == id && (x.Status == "Firing" || x.Status == "Acknowledged"))
                .ToListAsync(ct);
            foreach (var ev in openEvents) { ev.Status = "Resolved"; ev.ResolvedAtUtc = now; }

            var actorRole = await auth.ResolvePrimaryRoleAsync(user);
            db.AddAuditLog(user, actorRole, "AlertRuleDeleted", "AlertRule", id.ToString(), details: new { name = entity.Name });
            db.AlertRules.Remove(entity);
            await db.SaveChangesAsync(ct);

            return Results.NoContent();
        }).WithName("DeleteAlertRule").RequireAuthorization("AdminOnly");

        group.MapGet("/events", async (
            [FromServices] IDbContextFactory<NetOpsDbContext>? dbFactory,
            string? agentId, string? status, string? severity, string? metricType,
            int page = 1, int pageSize = 20, CancellationToken ct = default) =>
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 100);

            await using var db = await dbFactory!.CreateDbContextAsync(ct);
            var query = db.AlertEvents.AsNoTracking();

            if (!string.IsNullOrWhiteSpace(agentId)) query = query.Where(x => x.AgentId == agentId.Trim());
            if (CommandHistoryEndpoints.NormalizeExact(status, "Firing", "Acknowledged", "Resolved") is { } st)
                query = query.Where(x => x.Status == st);
            if (CommandHistoryEndpoints.NormalizeExact(severity, "Info", "Warning", "Critical") is { } sev)
                query = query.Where(x => x.Severity == sev);
            if (CommandHistoryEndpoints.NormalizeExact(metricType, "cpu_percent", "memory_percent", "disk_free_gb", "agent_offline") is { } mt)
                query = query.Where(x => x.MetricType == mt);

            var totalCount = await query.CountAsync(ct);
            var items = await query
                .OrderByDescending(x => x.FiredAtUtc)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(x => new AlertEventDto(
                    x.Id, x.RuleId, x.Rule != null ? x.Rule.Name : null, x.AgentId, x.Agent != null ? x.Agent.Hostname : null,
                    x.MetricType, x.MetricValue, x.ThresholdValue, x.Status, x.Severity, x.Summary,
                    x.FiredAtUtc, x.LastNotifiedAtUtc, x.AcknowledgedBy, x.AcknowledgedAtUtc, x.ResolvedAtUtc))
                .ToListAsync(ct);

            return Results.Ok(new PagedResultDto<AlertEventDto>(items, page, pageSize, totalCount));
        }).WithName("GetAlertEvents").RequireAuthorization("ReadMetrics");

        group.MapPost("/events/{id:guid}/acknowledge", async (
            Guid id, ClaimsPrincipal user, IAuthorizationService auth,
            [FromServices] IDbContextFactory<NetOpsDbContext>? dbFactory,
            AlertNotificationService notifier, TimeProvider time, CancellationToken ct = default) =>
        {
            await using var db = await dbFactory!.CreateDbContextAsync(ct);
            var now = time.GetUtcNow().UtcDateTime;
            var username = user.GetUsername(user.GetUserId());
            var actorRole = await auth.ResolvePrimaryRoleAsync(user);
            var updated = 0;

            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                updated = await db.AlertEvents
                    .Where(x => x.Id == id && x.Status == "Firing")
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(x => x.Status, "Acknowledged")
                        .SetProperty(x => x.AcknowledgedBy, username)
                        .SetProperty(x => x.AcknowledgedAtUtc, now), ct);

                if (updated > 0)
                {
                    db.AddAuditLog(user, actorRole, "AlertEventAcknowledged", "AlertEvent", id.ToString(), correlationId: id.ToString());
                    await db.SaveChangesAsync(ct);
                }

                await tx.CommitAsync(ct);
            });

            var ev = await db.AlertEvents.AsNoTracking()
                .Where(x => x.Id == id)
                .Select(x => new AlertEventDto(
                    x.Id, x.RuleId, x.Rule != null ? x.Rule.Name : null, x.AgentId, x.Agent != null ? x.Agent.Hostname : null,
                    x.MetricType, x.MetricValue, x.ThresholdValue, x.Status, x.Severity, x.Summary,
                    x.FiredAtUtc, x.LastNotifiedAtUtc, x.AcknowledgedBy, x.AcknowledgedAtUtc, x.ResolvedAtUtc))
                .FirstOrDefaultAsync(ct);

            if (ev is null) return Results.NotFound();
            if (updated == 0 && ev.Status == "Resolved")
                return Results.Conflict(new { error = "Sự kiện cảnh báo đã ở trạng thái Resolved." });

            if (updated > 0)
            {
                var notifyDesktop = ev.RuleId is null || await db.AlertRules.AsNoTracking()
                    .Where(r => r.Id == ev.RuleId)
                    .Select(r => r.NotifyDesktop)
                    .FirstOrDefaultAsync(ct);

                await notifier.NotifyAsync(
                    new AlertNotificationDto("Acknowledged", ev, now), notifyDesktop, notifyExternal: false, ct);
            }

            return Results.Ok(ev);
        }).WithName("AcknowledgeAlertEvent").RequireAuthorization("RunCommands");

        return app;
    }

    private static async Task<(string? AgentId, string? Error)> ValidateRuleAsync(
        NetOpsDbContext db, UpsertAlertRuleRequest request, CancellationToken ct)
    {
        var results = new List<ValidationResult>();
        if (!Validator.TryValidateObject(request, new ValidationContext(request), results, validateAllProperties: true))
            return (null, results[0].ErrorMessage ?? "Dữ liệu rule không hợp lệ.");

        if (!double.IsFinite(request.ThresholdValue))
            return (null, "ThresholdValue phải là số hữu hạn.");

        var metricError = request.MetricType.Trim() switch
        {
            "cpu_percent" or "memory_percent" when request.ThresholdValue is <= 0 or > 100
                => "Ngưỡng CPU/RAM (%) phải nằm trong khoảng (0, 100].",
            "disk_free_gb" when request.ThresholdValue < 0 => "Ngưỡng Disk trống (GB) phải >= 0.",
            "agent_offline" when request.ThresholdValue < 1 => "Ngưỡng mất kết nối (giây) phải >= 1.",
            _ => null
        };
        if (metricError is not null) return (null, metricError);

        var agentId = string.IsNullOrWhiteSpace(request.AgentId) ? null : request.AgentId.Trim();
        if (agentId is not null && !await db.Agents.AnyAsync(x => x.AgentId == agentId, ct))
            return (null, $"Không tìm thấy Agent '{agentId}'.");

        return (agentId, null);
    }

    private static AlertRuleDto ToRuleDto(AlertRuleEntity x) => new(
        x.Id, x.Name, x.AgentId, x.MetricType, x.Operator, x.ThresholdValue,
        x.ForDurationSeconds, x.Severity, x.NotifyDesktop, x.NotifyExternal,
        x.IsEnabled, x.CreatedBy, x.CreatedAtUtc, x.UpdatedAtUtc);
}

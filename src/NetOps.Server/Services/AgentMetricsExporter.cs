using System.Diagnostics.Metrics;
using NetOps.Shared;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;

namespace NetOps.Server.Services;

/// <summary>
/// Xuất định kỳ CPU, RAM, Disk, Network và tuổi heartbeat của các Agent sang Prometheus qua OTLP nội bộ.
/// </summary>
public sealed class AgentMetricsExporter : IHostedService, IDisposable
{
    private static readonly TimeSpan HeartbeatStaleAfter = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StartupGrace = TimeSpan.FromSeconds(35);

    private readonly AgentConnectionManager _connectionManager;
    private readonly TimeProvider _time;
    private readonly DateTime _startedAtUtc;
    private readonly Meter _meter = new("NetOps.Agent", "1.0.0");
    private readonly MeterProvider _meterProvider;
    private int _disposed;

    public AgentMetricsExporter(
        AgentConnectionManager connectionManager,
        IConfiguration configuration,
        ILogger<AgentMetricsExporter> logger,
        TimeProvider? timeProvider = null)
    {
        _connectionManager = connectionManager;
        _time = timeProvider ?? TimeProvider.System;
        _startedAtUtc = _time.GetUtcNow().UtcDateTime;

        _meter.CreateObservableGauge<double>(
            name: "system_cpu_utilization_percent",
            observeValues: () => ObserveMetrics<double>(c => c.LatestHeartbeat!.CpuUsagePercent),
            unit: "%",
            description: "Ty le su dung CPU hien tai");

        _meter.CreateObservableGauge<long>(
            name: "system_memory_used_bytes",
            observeValues: () => ObserveMetrics<long>(c => c.LatestHeartbeat!.MemoryUsedBytes),
            unit: "By",
            description: "Dung luong RAM he thong dang su dung");

        _meter.CreateObservableGauge<long>(
            name: "system_memory_total_bytes",
            observeValues: () => ObserveMetrics<long>(c => c.Info.TotalMemoryBytes > 0 ? c.Info.TotalMemoryBytes : null),
            description: "Tong dung luong RAM vat ly cua Agent");

        _meter.CreateObservableGauge<long>(
            name: "system_disk_free_bytes",
            observeValues: () => ObserveMetrics<long>(c => c.LatestHeartbeat!.DiskFreeBytes),
            unit: "By",
            description: "Dung luong o dia he dieu hanh con trong");

        // CK02: Không đặt unit "KB/s" để Prometheus OTLP không đổi tên metric thành *_KB_per_second
        _meter.CreateObservableGauge<double>(
            name: "system_network_rx_kbps",
            observeValues: () => ObserveMetrics<double>(c => c.LatestHeartbeat!.NetworkRxKbps),
            description: "Toc do tai xuong mang (KB/s)");

        _meter.CreateObservableGauge<double>(
            name: "system_network_tx_kbps",
            observeValues: () => ObserveMetrics<double>(c => c.LatestHeartbeat!.NetworkTxKbps),
            description: "Toc do tai len mang (KB/s)");

        _meter.CreateObservableGauge<double>(
            name: "netops_agent_last_heartbeat_age_seconds",
            observeValues: ObserveHeartbeatAges,
            description: "So giay ke tu lan nhan heartbeat gan nhat cua tung Agent");

        var otlpEndpoint = BuildPrometheusOtlpEndpoint(configuration);
        _meterProvider = Sdk.CreateMeterProviderBuilder()
            .ConfigureResource(r => r.AddService("NetOps.Server.AgentMetrics"))
            .AddMeter(_meter.Name)
            .AddOtlpExporter((options, readerOptions) =>
            {
                options.Endpoint = otlpEndpoint;
                options.Protocol = OtlpExportProtocol.HttpProtobuf;
                readerOptions.PeriodicExportingMetricReaderOptions.ExportIntervalMilliseconds = 5000;
            })
            .Build();

        logger.LogInformation("Da bat OTLP exporter cho Agent metrics toi {Endpoint}.", otlpEndpoint);
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Dispose();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _meterProvider.Dispose();
        _meter.Dispose();
    }

    public static string ResolvePrometheusBaseUrl(IConfiguration configuration)
    {
        var url = configuration["Prometheus:BaseUrl"];
        return string.IsNullOrWhiteSpace(url) ? "http://localhost:9090" : url.Trim();
    }

    private static Uri BuildPrometheusOtlpEndpoint(IConfiguration configuration)
    {
        var baseUrl = ResolvePrometheusBaseUrl(configuration).TrimEnd('/') + "/";
        return new Uri(new Uri(baseUrl), "api/v1/otlp/v1/metrics");
    }

    public IEnumerable<Measurement<T>> ObserveMetrics<T>(Func<AgentConnection, T?> selector)
        where T : struct
    {
        var cutoff = _time.GetUtcNow().UtcDateTime - HeartbeatStaleAfter;
        var results = new List<Measurement<T>>();

        foreach (var conn in _connectionManager.GetActiveConnections())
        {
            if (conn.LatestHeartbeat is not null && conn.LastHeartbeatUtc >= cutoff && selector(conn) is { } value)
            {
                results.Add(new Measurement<T>(value, new KeyValuePair<string, object?>("host_id", conn.AgentId)));
            }
        }

        return results;
    }

    public IEnumerable<Measurement<double>> ObserveHeartbeatAges()
    {
        var utcNow = _time.GetUtcNow().UtcDateTime;
        var pastGrace = utcNow - _startedAtUtc >= StartupGrace;
        var results = new List<Measurement<double>>();

        foreach (var agent in _connectionManager.GetAgents())
        {
            if (_connectionManager.TryGetConnection(agent.AgentId, out var conn) && conn is not null)
            {
                var age = Math.Max(0.0, (utcNow - conn.LastHeartbeatUtc).TotalSeconds);
                results.Add(new Measurement<double>(Math.Round(age, 1), new KeyValuePair<string, object?>("host_id", agent.AgentId)));
            }
            else if (pastGrace)
            {
                var lastSeen = _connectionManager.TryGetLastSeenUtc(agent.AgentId, out var seen) && seen > _startedAtUtc
                    ? seen : _startedAtUtc;
                var age = Math.Max(0.0, (utcNow - lastSeen).TotalSeconds);
                results.Add(new Measurement<double>(Math.Round(age, 1), new KeyValuePair<string, object?>("host_id", agent.AgentId)));
            }
        }

        return results;
    }
}

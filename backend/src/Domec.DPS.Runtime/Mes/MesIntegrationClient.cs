using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Communication.Abstractions.Mes;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Runtime.Mes;

/// <summary>
/// 通用 MES 集成 HTTP 客户端实现。
/// 集成轻量级工业断路器（Circuit Breaker）与重试退避机制：
/// 1. Closed: 正常调用，连续失败达到门限（默认 3 次）后进入 Open 熔断；
/// 2. Open: 快速失败（0ms 返回 null），不发起网络 I/O，并发布 Warning 级告警；
/// 3. Half-Open: 冷却窗口（默认 30s，带指数退避）结束后单飞试探，试探成功自动闭合并复位告警。
/// </summary>
public sealed partial class MesIntegrationClient : IMesIntegrationClient
{
    public const string MesDegradedAlarmId = "ALM-SYS-MES-DEGRADED";
    public const string MesDegradedAlarmCode = MesAlarmCodes.MesCommunicationDegraded;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient httpClient;
    private readonly ISystemConfigReader systemConfigReader;
    private readonly ILogger<MesIntegrationClient> logger;
    private readonly IAlarmStore? alarmStore;
    private readonly IRuntimeVersionClock? versionClock;
    private readonly TimeProvider timeProvider;

    // 断路器状态与线程安全锁
    private readonly object circuitLock = new();
    private CircuitBreakerState state = CircuitBreakerState.Closed;
    private int consecutiveFailures;
    private DateTimeOffset circuitOpenUntil = DateTimeOffset.MinValue;
    private TimeSpan currentCooldown = TimeSpan.FromSeconds(30);
    private int halfOpenInFlight;

    // 默认配置常数
    private const int DefaultFailureThreshold = 3;
    private const int DefaultCooldownSeconds = 30;
    private const int DefaultMaxCooldownSeconds = 300;

    public CircuitBreakerState State
    {
        get
        {
            lock (circuitLock)
            {
                return state;
            }
        }
    }

    public int ConsecutiveFailures
    {
        get
        {
            lock (circuitLock)
            {
                return consecutiveFailures;
            }
        }
    }

    public DateTimeOffset CircuitOpenUntil
    {
        get
        {
            lock (circuitLock)
            {
                return circuitOpenUntil;
            }
        }
    }

    public MesIntegrationClient(
        ISystemConfigReader systemConfigReader,
        ILogger<MesIntegrationClient> logger,
        HttpClient? httpClient = null,
        IAlarmStore? alarmStore = null,
        IRuntimeVersionClock? versionClock = null,
        TimeProvider? timeProvider = null)
    {
        this.systemConfigReader = systemConfigReader ?? throw new ArgumentNullException(nameof(systemConfigReader));
        this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
        this.httpClient = httpClient ?? new HttpClient();
        this.alarmStore = alarmStore;
        this.versionClock = versionClock;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async ValueTask<MesBarcodeResolution?> ResolveBarcodeAsync(
        string barcode,
        decimal? grossWeightKg = null,
        decimal? netWeightKg = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(barcode))
        {
            return null;
        }

        var enabledStr = await systemConfigReader.GetValueAsync("Mes.Integration.Enabled", cancellationToken).ConfigureAwait(false);
        var enabled = string.Equals(enabledStr, "true", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(enabledStr, "1", StringComparison.Ordinal);
        if (!enabled)
        {
            LogMesDisabled(logger);
            return null;
        }

        var baseUrl = await systemConfigReader.GetValueAsync("Mes.Integration.BaseUrl", cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            LogMesBaseUrlEmpty(logger);
            return null;
        }

        // 1. 断路器准入判定：若处于熔断状态且未到期，直接 0ms 快速失败
        var now = timeProvider.GetUtcNow();
        if (!TryAcquireExecutionPermission(now, out var isTrialProbe))
        {
            LogMesCircuitBreakerFastFail(logger, barcode, circuitOpenUntil);
            return null;
        }

        var apiKey = await systemConfigReader.GetValueAsync("Mes.Integration.ApiKey", cancellationToken).ConfigureAwait(false);
        var secretKey = await systemConfigReader.GetValueAsync("Mes.Integration.SecretKey", cancellationToken).ConfigureAwait(false);
        var timeoutStr = await systemConfigReader.GetValueAsync("Mes.Integration.TimeoutMs", cancellationToken).ConfigureAwait(false);
        var timeoutMs = int.TryParse(timeoutStr, out var t) && t > 0 ? t : 3000;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromMilliseconds(timeoutMs));

        bool callSucceeded = false;
        try
        {
            var requestUri = new Uri(new Uri(baseUrl.TrimEnd('/') + "/"), "api/v1/material/resolve");
            using var request = new HttpRequestMessage(HttpMethod.Post, requestUri);

            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                request.Headers.Add("X-Api-Key", apiKey.Trim());
            }
            if (!string.IsNullOrWhiteSpace(secretKey))
            {
                request.Headers.Add("X-Secret-Key", secretKey.Trim());
            }

            var requestBody = new
            {
                barcode = barcode.Trim(),
                grossWeightKg,
                netWeightKg,
            };
            request.Content = new StringContent(JsonSerializer.Serialize(requestBody, JsonOptions), System.Text.Encoding.UTF8, "application/json");

            var response = await httpClient.SendAsync(request, cts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                int statusCode = (int)response.StatusCode;
                LogMesHttpNonSuccess(logger, statusCode, barcode);

                // 服务端错误（5xx）或请求超时（408）计入断路器失败；业务级未找到（404/400）不触发熔断
                if (statusCode >= 500 || statusCode == 408)
                {
                    await RecordFailureAsync(isTrialProbe, $"HTTP-{statusCode}", cancellationToken).ConfigureAwait(false);
                }
                else if (isTrialProbe)
                {
                    // 在半开单飞试探中，收到 404 或 400 等业务级非成功响应，说明网络及服务端存活健康
                    // 应恢复闭合为 Closed，并标记试探成功，避免永久滞留 HalfOpen 串行化状态
                    await RecordSuccessAsync(isTrialProbe, cancellationToken).ConfigureAwait(false);
                    callSucceeded = true;
                }
                return null;
            }

            var responseJson = await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(responseJson))
            {
                await RecordSuccessAsync(isTrialProbe, cancellationToken).ConfigureAwait(false);
                callSucceeded = true;
                return null;
            }

            var resolution = JsonSerializer.Deserialize<MesBarcodeResolution>(responseJson, JsonOptions);
            await RecordSuccessAsync(isTrialProbe, cancellationToken).ConfigureAwait(false);
            callSucceeded = true;
            return resolution is { Success: true } ? resolution : null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogMesTimeout(logger, timeoutMs, barcode);
            await RecordFailureAsync(isTrialProbe, $"Timeout-{timeoutMs}ms", cancellationToken).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogMesError(logger, barcode, ex.Message, ex);
            await RecordFailureAsync(isTrialProbe, ex.GetType().Name, cancellationToken).ConfigureAwait(false);
            return null;
        }
        finally
        {
            // 防御性保障：若在半开试探中发生异常或被取消，安全复位试探保护锁
            if (isTrialProbe && !callSucceeded)
            {
                ReleaseTrialProbeLock();
            }
        }
    }

    public async ValueTask<MesWorkOrderLabelsResult> QueryWorkOrderLabelsAsync(
        string workOrderCode,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(workOrderCode))
        {
            return new MesWorkOrderLabelsResult(false, 400, "生产单号不能为空。", []);
        }

        var enabledStr = await systemConfigReader.GetValueAsync("Mes.Integration.Enabled", cancellationToken).ConfigureAwait(false);
        var enabled = string.Equals(enabledStr, "true", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(enabledStr, "1", StringComparison.Ordinal);
        if (!enabled)
        {
            return new MesWorkOrderLabelsResult(false, 503, "MES 集成未启用，请在系统配置中开启 Mes.Integration.Enabled。", []);
        }

        var baseUrl = await systemConfigReader.GetValueAsync("Mes.Integration.BaseUrl", cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return new MesWorkOrderLabelsResult(false, 500, "MES 基础接口地址（Mes.Integration.BaseUrl）未配置。", []);
        }

        var now = timeProvider.GetUtcNow();
        if (!TryAcquireExecutionPermission(now, out var isTrialProbe))
        {
            return new MesWorkOrderLabelsResult(false, 503, "MES 客户端断路器已熔断，暂缓拉取工单条码。", []);
        }

        var endpointTemplate = await systemConfigReader.GetValueAsync("Mes.Integration.WorkOrderLabelsEndpoint", cancellationToken).ConfigureAwait(false);
        var relativePath = string.IsNullOrWhiteSpace(endpointTemplate)
            ? $"api/v1/work-orders/{Uri.EscapeDataString(workOrderCode.Trim())}/labels"
            : endpointTemplate.Trim()
                .Replace("{workOrderCode}", Uri.EscapeDataString(workOrderCode.Trim()), StringComparison.OrdinalIgnoreCase)
                .TrimStart('/');

        var apiKey = await systemConfigReader.GetValueAsync("Mes.Integration.ApiKey", cancellationToken).ConfigureAwait(false);
        var secretKey = await systemConfigReader.GetValueAsync("Mes.Integration.SecretKey", cancellationToken).ConfigureAwait(false);
        var timeoutStr = await systemConfigReader.GetValueAsync("Mes.Integration.TimeoutMs", cancellationToken).ConfigureAwait(false);
        var timeoutMs = int.TryParse(timeoutStr, out var t) && t > 0 ? t : 5000;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromMilliseconds(timeoutMs));

        bool callSucceeded = false;
        try
        {
            var requestUri = new Uri(new Uri(baseUrl.TrimEnd('/') + "/"), relativePath);
            using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                request.Headers.Add("X-Api-Key", apiKey.Trim());
            }
            if (!string.IsNullOrWhiteSpace(secretKey))
            {
                request.Headers.Add("X-Secret-Key", secretKey.Trim());
            }

            var response = await httpClient.SendAsync(request, cts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var statusCode = (int)response.StatusCode;
                if (statusCode >= 500 || statusCode == 408)
                {
                    await RecordFailureAsync(isTrialProbe, $"HTTP-{statusCode}", cancellationToken).ConfigureAwait(false);
                }
                else if (isTrialProbe)
                {
                    await RecordSuccessAsync(isTrialProbe, cancellationToken).ConfigureAwait(false);
                    callSucceeded = true;
                }
                return new MesWorkOrderLabelsResult(false, statusCode, $"MES 返回 HTTP {statusCode}。", []);
            }

            var responseJson = await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            var parsed = string.IsNullOrWhiteSpace(responseJson)
                ? null
                : JsonSerializer.Deserialize<MesWorkOrderLabelsResult>(responseJson, JsonOptions);
            await RecordSuccessAsync(isTrialProbe, cancellationToken).ConfigureAwait(false);
            callSucceeded = true;
            return parsed ?? new MesWorkOrderLabelsResult(true, 200, "查询成功（无数据）。", []);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            await RecordFailureAsync(isTrialProbe, $"Timeout-{timeoutMs}ms", cancellationToken).ConfigureAwait(false);
            return new MesWorkOrderLabelsResult(false, 408, $"MES 工单条码查询超时 ({timeoutMs}ms)。", []);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await RecordFailureAsync(isTrialProbe, ex.GetType().Name, cancellationToken).ConfigureAwait(false);
            return new MesWorkOrderLabelsResult(false, 500, $"MES 工单条码查询异常: {ex.Message}", []);
        }
        finally
        {
            if (isTrialProbe && !callSucceeded)
            {
                ReleaseTrialProbeLock();
            }
        }
    }

    public async ValueTask<bool> PingAsync(CancellationToken cancellationToken = default)
    {
        var enabledStr = await systemConfigReader.GetValueAsync("Mes.Integration.Enabled", cancellationToken).ConfigureAwait(false);
        var enabled = string.Equals(enabledStr, "true", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(enabledStr, "1", StringComparison.Ordinal);
        if (!enabled)
        {
            return false;
        }

        var baseUrl = await systemConfigReader.GetValueAsync("Mes.Integration.BaseUrl", cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return false;
        }

        // 熔断中且未到冷却期，快速返回 false，避免 HMI 轮询每 2s 阻塞
        var now = timeProvider.GetUtcNow();
        lock (circuitLock)
        {
            if (state == CircuitBreakerState.Open && now < circuitOpenUntil)
            {
                return false;
            }
        }

        try
        {
            var pingUri = new Uri(new Uri(baseUrl.TrimEnd('/') + "/"), "health");
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            using var response = await httpClient.GetAsync(pingUri, cts.Token).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                // Ping 成功亦协助熔断器提前自愈闭合与复位告警
                await RecordSuccessAsync(isTrialProbe: true, cancellationToken).ConfigureAwait(false);
                return true;
            }

            // 探测失败（非 2xx 响应），应用指数退避推进冷却时间，确保后续轮询快速失败
            await RecordFailureAsync(isTrialProbe: true, $"HTTP-{(int)response.StatusCode}", cancellationToken).ConfigureAwait(false);
            return false;
        }
        catch (Exception ex)
        {
            // 超时或网络异常导致探测失败，应用指数退避推进冷却时间，确保后续轮询快速失败
            await RecordFailureAsync(isTrialProbe: true, ex.GetType().Name, cancellationToken).ConfigureAwait(false);
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<MesReportResult> ReportWeightAsync(
        WeightReportRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var enabledStr = await systemConfigReader.GetValueAsync("Mes.Integration.Enabled", cancellationToken).ConfigureAwait(false);
        var enabled = string.Equals(enabledStr, "true", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(enabledStr, "1", StringComparison.Ordinal);
        if (!enabled)
        {
            return MesReportResult.Failed(503, "MES 集成已停用");
        }

        var baseUrl = await systemConfigReader.GetValueAsync("Mes.Integration.BaseUrl", cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return MesReportResult.Failed(500, "MES 基础接口地址未配置");
        }

        var now = timeProvider.GetUtcNow();
        if (!TryAcquireExecutionPermission(now, out var isTrialProbe))
        {
            return MesReportResult.Failed(503, "MES 客户端断路器已熔断，暂缓发送");
        }

        var apiKey = await systemConfigReader.GetValueAsync("Mes.Integration.ApiKey", cancellationToken).ConfigureAwait(false);
        var secretKey = await systemConfigReader.GetValueAsync("Mes.Integration.SecretKey", cancellationToken).ConfigureAwait(false);
        var timeoutStr = await systemConfigReader.GetValueAsync("Mes.Integration.TimeoutMs", cancellationToken).ConfigureAwait(false);
        var timeoutMs = int.TryParse(timeoutStr, out var t) && t > 0 ? t : 3000;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromMilliseconds(timeoutMs));

        bool callSucceeded = false;
        try
        {
            var requestUri = new Uri(new Uri(baseUrl.TrimEnd('/') + "/"), "api/v1/weight/report");
            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, requestUri);

            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                httpRequest.Headers.Add("X-Api-Key", apiKey.Trim());
            }
            if (!string.IsNullOrWhiteSpace(secretKey))
            {
                httpRequest.Headers.Add("X-Secret-Key", secretKey.Trim());
            }
            httpRequest.Headers.Add("X-Idempotency-Key", request.Barcode);

            httpRequest.Content = new StringContent(
                JsonSerializer.Serialize(request, JsonOptions),
                System.Text.Encoding.UTF8,
                "application/json");

            var response = await httpClient.SendAsync(httpRequest, cts.Token).ConfigureAwait(false);
            var statusCode = (int)response.StatusCode;

            if (response.IsSuccessStatusCode || statusCode == 409)
            {
                await RecordSuccessAsync(isTrialProbe, cancellationToken).ConfigureAwait(false);
                callSucceeded = true;
                return MesReportResult.Ok(statusCode, statusCode == 409 ? "该称重已完成报工 (幂等已确认)" : "称重报工成功");
            }

            if (statusCode >= 500 || statusCode == 408)
            {
                await RecordFailureAsync(isTrialProbe, $"HTTP-{statusCode}", cancellationToken).ConfigureAwait(false);
            }
            else if (isTrialProbe)
            {
                await RecordSuccessAsync(isTrialProbe, cancellationToken).ConfigureAwait(false);
                callSucceeded = true;
            }

            var errBody = await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            return MesReportResult.Failed(statusCode, $"MES 报工服务端返回错误 ({statusCode}): {errBody}");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            await RecordFailureAsync(isTrialProbe, $"Timeout-{timeoutMs}ms", cancellationToken).ConfigureAwait(false);
            return MesReportResult.Failed(408, $"MES 称重报工请求超时 ({timeoutMs}ms)");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await RecordFailureAsync(isTrialProbe, ex.GetType().Name, cancellationToken).ConfigureAwait(false);
            return MesReportResult.Failed(500, $"MES 称重报工通信异常: {ex.Message}");
        }
        finally
        {
            if (isTrialProbe && !callSucceeded)
            {
                ReleaseTrialProbeLock();
            }
        }
    }

    /// <inheritdoc />
    public async Task<MesReportResult> ReportPalletCompletionAsync(
        PalletReportRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var enabledStr = await systemConfigReader.GetValueAsync("Mes.Integration.Enabled", cancellationToken).ConfigureAwait(false);
        var enabled = string.Equals(enabledStr, "true", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(enabledStr, "1", StringComparison.Ordinal);
        if (!enabled)
        {
            return MesReportResult.Failed(503, "MES 集成已停用");
        }

        var baseUrl = await systemConfigReader.GetValueAsync("Mes.Integration.BaseUrl", cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return MesReportResult.Failed(500, "MES 基础接口地址未配置");
        }

        var now = timeProvider.GetUtcNow();
        if (!TryAcquireExecutionPermission(now, out var isTrialProbe))
        {
            return MesReportResult.Failed(503, "MES 客户端断路器已熔断，暂缓发送");
        }

        var apiKey = await systemConfigReader.GetValueAsync("Mes.Integration.ApiKey", cancellationToken).ConfigureAwait(false);
        var secretKey = await systemConfigReader.GetValueAsync("Mes.Integration.SecretKey", cancellationToken).ConfigureAwait(false);
        var timeoutStr = await systemConfigReader.GetValueAsync("Mes.Integration.TimeoutMs", cancellationToken).ConfigureAwait(false);
        var timeoutMs = int.TryParse(timeoutStr, out var t) && t > 0 ? t : 3000;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromMilliseconds(timeoutMs));

        bool callSucceeded = false;
        try
        {
            var requestUri = new Uri(new Uri(baseUrl.TrimEnd('/') + "/"), "api/v1/pallet/report");
            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, requestUri);

            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                httpRequest.Headers.Add("X-Api-Key", apiKey.Trim());
            }
            if (!string.IsNullOrWhiteSpace(secretKey))
            {
                httpRequest.Headers.Add("X-Secret-Key", secretKey.Trim());
            }
            httpRequest.Headers.Add("X-Idempotency-Key", request.PalletCode);

            httpRequest.Content = new StringContent(
                JsonSerializer.Serialize(request, JsonOptions),
                System.Text.Encoding.UTF8,
                "application/json");

            var response = await httpClient.SendAsync(httpRequest, cts.Token).ConfigureAwait(false);
            var statusCode = (int)response.StatusCode;

            if (response.IsSuccessStatusCode || statusCode == 409)
            {
                await RecordSuccessAsync(isTrialProbe, cancellationToken).ConfigureAwait(false);
                callSucceeded = true;
                return MesReportResult.Ok(statusCode, statusCode == 409 ? "该托盘已完成报工 (幂等已确认)" : "托盘完工报工成功");
            }

            if (statusCode >= 500 || statusCode == 408)
            {
                await RecordFailureAsync(isTrialProbe, $"HTTP-{statusCode}", cancellationToken).ConfigureAwait(false);
            }
            else if (isTrialProbe)
            {
                await RecordSuccessAsync(isTrialProbe, cancellationToken).ConfigureAwait(false);
                callSucceeded = true;
            }

            var errBody = await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            return MesReportResult.Failed(statusCode, $"MES 托盘报工服务端返回错误 ({statusCode}): {errBody}");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            await RecordFailureAsync(isTrialProbe, $"Timeout-{timeoutMs}ms", cancellationToken).ConfigureAwait(false);
            return MesReportResult.Failed(408, $"MES 托盘完工报工请求超时 ({timeoutMs}ms)");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await RecordFailureAsync(isTrialProbe, ex.GetType().Name, cancellationToken).ConfigureAwait(false);
            return MesReportResult.Failed(500, $"MES 托盘完工报工通信异常: {ex.Message}");
        }
        finally
        {
            if (isTrialProbe && !callSucceeded)
            {
                ReleaseTrialProbeLock();
            }
        }
    }

    private bool TryAcquireExecutionPermission(DateTimeOffset now, out bool isTrialProbe)
    {
        lock (circuitLock)
        {
            switch (state)
            {
                case CircuitBreakerState.Closed:
                    isTrialProbe = false;
                    return true;

                case CircuitBreakerState.Open:
                    if (now >= circuitOpenUntil)
                    {
                        // 冷却期到期，转入半开试探
                        state = CircuitBreakerState.HalfOpen;
                        halfOpenInFlight = 1;
                        isTrialProbe = true;
                        LogCircuitStateChanged(logger, CircuitBreakerState.Open, CircuitBreakerState.HalfOpen, "冷却期届满，放行单个试探请求");
                        return true;
                    }
                    isTrialProbe = false;
                    return false;

                case CircuitBreakerState.HalfOpen:
                    if (halfOpenInFlight == 0)
                    {
                        halfOpenInFlight = 1;
                        isTrialProbe = true;
                        return true;
                    }
                    // 已有试探请求在途，其余并发请求快速降级
                    isTrialProbe = false;
                    return false;

                default:
                    isTrialProbe = false;
                    return true;
            }
        }
    }

    private void ReleaseTrialProbeLock()
    {
        lock (circuitLock)
        {
            if (state == CircuitBreakerState.HalfOpen)
            {
                halfOpenInFlight = 0;
            }
        }
    }

    private async ValueTask RecordSuccessAsync(bool isTrialProbe, CancellationToken ct)
    {
        bool shouldResetAlarm = false;
        lock (circuitLock)
        {
            if (state is CircuitBreakerState.HalfOpen or CircuitBreakerState.Open)
            {
                var previousState = state;
                state = CircuitBreakerState.Closed;
                consecutiveFailures = 0;
                currentCooldown = TimeSpan.FromSeconds(DefaultCooldownSeconds);
                halfOpenInFlight = 0;
                shouldResetAlarm = true;
                LogCircuitStateChanged(logger, previousState, CircuitBreakerState.Closed, "试探/探测成功，MES 通信自愈闭合");
            }
            else if (state == CircuitBreakerState.Closed)
            {
                if (consecutiveFailures > 0)
                {
                    consecutiveFailures = 0;
                }
            }
        }

        if (shouldResetAlarm)
        {
            await ClearAlarmAsync(ct).ConfigureAwait(false);
        }
    }

    private async ValueTask RecordFailureAsync(bool isTrialProbe, string failureReason, CancellationToken ct)
    {
        bool shouldRaiseAlarm = false;
        TimeSpan activeCooldown = TimeSpan.Zero;

        lock (circuitLock)
        {
            var now = timeProvider.GetUtcNow();

            if (state is CircuitBreakerState.HalfOpen or CircuitBreakerState.Open)
            {
                // 半开试探或开启探测失败，保持/退回 Open，应用指数退避推进冷却时间
                var previousState = state;
                state = CircuitBreakerState.Open;
                halfOpenInFlight = 0;

                var nextSec = Math.Min(currentCooldown.TotalSeconds * 2, DefaultMaxCooldownSeconds);
                currentCooldown = TimeSpan.FromSeconds(nextSec);
                circuitOpenUntil = now + currentCooldown;
                activeCooldown = currentCooldown;
                shouldRaiseAlarm = true;

                LogCircuitStateChanged(logger, previousState, CircuitBreakerState.Open,
                    $"探测/试探失败（{failureReason}），应用指数退避，下次冷却时长: {activeCooldown.TotalSeconds}s");
            }
            else if (state == CircuitBreakerState.Closed)
            {
                consecutiveFailures++;
                LogMesFailureCount(logger, consecutiveFailures, DefaultFailureThreshold, failureReason);

                if (consecutiveFailures >= DefaultFailureThreshold)
                {
                    state = CircuitBreakerState.Open;
                    currentCooldown = TimeSpan.FromSeconds(DefaultCooldownSeconds);
                    circuitOpenUntil = now + currentCooldown;
                    activeCooldown = currentCooldown;
                    shouldRaiseAlarm = true;

                    LogCircuitStateChanged(logger, CircuitBreakerState.Closed, CircuitBreakerState.Open,
                        $"连续失败 {consecutiveFailures} 次达到门限 {DefaultFailureThreshold}，触发断路器熔断，冷却时长: {activeCooldown.TotalSeconds}s");
                }
            }
        }

        if (shouldRaiseAlarm)
        {
            await RaiseAlarmAsync(failureReason, activeCooldown, ct).ConfigureAwait(false);
        }
    }

    private async ValueTask RaiseAlarmAsync(string reason, TimeSpan cooldown, CancellationToken ct)
    {
        if (alarmStore is null) return;

        try
        {
            var now = timeProvider.GetUtcNow();
            var record = new AlarmRecord(
                AlarmId: MesDegradedAlarmId,
                Code: MesDegradedAlarmCode,
                Severity: "Warning",
                Message: $"MES 接口通信异常或进入熔断保护（原因: {reason}，冷却: {cooldown.TotalSeconds}s），条码富化已降级为本地自治放行模式。",
                Source: "MES-CLIENT",
                RaisedAt: now,
                AcknowledgedAt: null,
                AcknowledgedBy: null,
                ResetAt: null,
                ResetBy: null,
                State: AlarmStates.Active,
                Version: 1);

            var cursor = CreateCursor();
            await alarmStore.RaiseAsync(record, cursor, ct).ConfigureAwait(false);
            LogMesAlarmRaised(logger, record.Code, record.Message);
        }
        catch (Exception ex)
        {
            LogAlarmOperationError(logger, "发布告警", ex.Message);
        }
    }

    private async ValueTask ClearAlarmAsync(CancellationToken ct)
    {
        if (alarmStore is null) return;

        try
        {
            var existing = await alarmStore.FindAsync(MesDegradedAlarmId, ct).ConfigureAwait(false);
            if (existing is not null && existing.State != AlarmStates.Reset)
            {
                var cursor = CreateCursor();
                var resetRecord = existing with
                {
                    State = AlarmStates.Reset,
                    ResetAt = timeProvider.GetUtcNow(),
                    ResetBy = "SYSTEM-MES-RECOVERED",
                    Version = existing.Version + 1,
                };

                await alarmStore.UpdateAsync(resetRecord, existing.Version, cursor, ct).ConfigureAwait(false);
                LogMesAlarmCleared(logger, resetRecord.Code);
            }
        }
        catch (Exception ex)
        {
            LogAlarmOperationError(logger, "自动复位告警", ex.Message);
        }
    }

    private RuntimeEventCursor CreateCursor()
    {
        if (versionClock is not null)
        {
            var (snapshotVer, streamSeq) = versionClock.Advance();
            return new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVer, streamSeq);
        }
        return new RuntimeEventCursor("mes-client", 0, 0);
    }

    [LoggerMessage(1101, LogLevel.Debug, "MES integration is disabled in system configs. Skipping barcode resolution.")]
    private static partial void LogMesDisabled(ILogger logger);

    [LoggerMessage(1102, LogLevel.Warning, "MES integration is enabled but Mes.Integration.BaseUrl is empty.")]
    private static partial void LogMesBaseUrlEmpty(ILogger logger);

    [LoggerMessage(1103, LogLevel.Warning, "MES server returned non-success HTTP status {StatusCode} for barcode '{Barcode}'.")]
    private static partial void LogMesHttpNonSuccess(ILogger logger, int statusCode, string barcode);

    [LoggerMessage(1104, LogLevel.Warning, "MES request timed out after {TimeoutMs}ms for barcode '{Barcode}'. Degrading to local mode.")]
    private static partial void LogMesTimeout(ILogger logger, int timeoutMs, string barcode);

    [LoggerMessage(1105, LogLevel.Warning, "Failed to call MES service for barcode '{Barcode}': {ErrorMessage}. Degrading to local mode.")]
    private static partial void LogMesError(ILogger logger, string barcode, string errorMessage, Exception ex);

    [LoggerMessage(1106, LogLevel.Warning, "MES circuit breaker is OPEN. Fast-failing barcode resolution for '{Barcode}'. Cooldown until {CooldownUntil}.")]
    private static partial void LogMesCircuitBreakerFastFail(ILogger logger, string barcode, DateTimeOffset cooldownUntil);

    [LoggerMessage(1107, LogLevel.Information, "MES circuit breaker state transitioned: {FromState} -> {ToState}. Detail: {Detail}")]
    private static partial void LogCircuitStateChanged(ILogger logger, CircuitBreakerState fromState, CircuitBreakerState toState, string detail);

    [LoggerMessage(1108, LogLevel.Warning, "MES request failed ({FailureReason}). Consecutive failures: {Current}/{Threshold}.")]
    private static partial void LogMesFailureCount(ILogger logger, int current, int threshold, string failureReason);

    [LoggerMessage(1109, LogLevel.Warning, "MES non-blocking local warning alarm raised: [{Code}] {Message}")]
    private static partial void LogMesAlarmRaised(ILogger logger, string code, string message);

    [LoggerMessage(1110, LogLevel.Information, "MES local warning alarm auto-reset: [{Code}]")]
    private static partial void LogMesAlarmCleared(ILogger logger, string code);

    [LoggerMessage(1111, LogLevel.Error, "Failed to perform alarm store operation '{Operation}': {ErrorMessage}")]
    private static partial void LogAlarmOperationError(ILogger logger, string operation, string errorMessage);
}

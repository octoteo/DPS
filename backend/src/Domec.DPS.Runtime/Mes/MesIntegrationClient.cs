using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Commands;
using Domec.DPS.Communication.Abstractions.Mes;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Runtime.Mes;

/// <summary>
/// 通用 MES 集成 HTTP 客户端实现。
/// 基于 HttpClient 与 ISystemConfigReader 动态拉取 Mes.Integration.* 系统参数；
/// 严格遵守非阻塞安全原则，网络故障或超时时降级回落为 null，避免影响流水线物理节拍。
/// </summary>
public sealed partial class MesIntegrationClient : IMesIntegrationClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient httpClient;
    private readonly ISystemConfigReader systemConfigReader;
    private readonly ILogger<MesIntegrationClient> logger;

    public MesIntegrationClient(
        ISystemConfigReader systemConfigReader,
        ILogger<MesIntegrationClient> logger,
        HttpClient? httpClient = null)
    {
        this.systemConfigReader = systemConfigReader ?? throw new ArgumentNullException(nameof(systemConfigReader));
        this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
        this.httpClient = httpClient ?? new HttpClient();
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

        var apiKey = await systemConfigReader.GetValueAsync("Mes.Integration.ApiKey", cancellationToken).ConfigureAwait(false);
        var secretKey = await systemConfigReader.GetValueAsync("Mes.Integration.SecretKey", cancellationToken).ConfigureAwait(false);
        var timeoutStr = await systemConfigReader.GetValueAsync("Mes.Integration.TimeoutMs", cancellationToken).ConfigureAwait(false);
        var timeoutMs = int.TryParse(timeoutStr, out var t) && t > 0 ? t : 3000;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromMilliseconds(timeoutMs));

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
                LogMesHttpNonSuccess(logger, (int)response.StatusCode, barcode);
                return null;
            }

            var responseJson = await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(responseJson))
            {
                return null;
            }

            var resolution = JsonSerializer.Deserialize<MesBarcodeResolution>(responseJson, JsonOptions);
            return resolution is { Success: true } ? resolution : null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogMesTimeout(logger, timeoutMs, barcode);
            return null;
        }
        catch (Exception ex)
        {
            LogMesError(logger, barcode, ex.Message, ex);
            return null;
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

        try
        {
            var pingUri = new Uri(new Uri(baseUrl.TrimEnd('/') + "/"), "health");
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            using var response = await httpClient.GetAsync(pingUri, cts.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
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
}

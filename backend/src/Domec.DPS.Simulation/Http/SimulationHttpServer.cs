using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Simulation.Http;

/// <summary>
/// 模拟器内置轻量 HTTP 控制服务（基于 .NET 原生 HttpListener，零外部依赖）。
/// 仅限本地环回 127.0.0.1 监听，用于开发态前端工况遥控台与自动化测试在线注入/查询。
/// </summary>
public sealed class SimulationHttpServer : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    private readonly HttpListener _listener = new();
    private readonly SimulationHost _host;
    private readonly ILogger _logger;
    private readonly int _port;
    private readonly CancellationTokenSource _cts = new();
    private Task? _listenerLoop;
    private int _disposed;

    public int Port => _port;
    public string ServerUrl => $"http://127.0.0.1:{_port}/";

    public SimulationHttpServer(SimulationHost host, int port, ILogger logger)
    {
        _host = host;
        _port = port;
        _logger = logger;
        _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
    }

    public Task StartAsync()
    {
        try
        {
            _listener.Start();
            SimulationLog.HttpServerStarted(_logger, ServerUrl);
            _listenerLoop = Task.Run(ListenLoopAsync);
            return Task.CompletedTask;
        }
        catch (Exception exception)
        {
            SimulationLog.HttpServerStartFailed(_logger, _port, exception.Message);
            return Task.CompletedTask;
        }
    }

    private async Task ListenLoopAsync()
    {
        while (!_cts.IsCancellationRequested && _listener.IsListening)
        {
            try
            {
                var context = await _listener.GetContextAsync().ConfigureAwait(false);
                _ = Task.Run(() => HandleRequestSafeAsync(context));
            }
            catch (HttpListenerException) when (_cts.IsCancellationRequested)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (Exception exception)
            {
                if (!_cts.IsCancellationRequested)
                {
                    SimulationLog.HttpRequestFailed(_logger, exception.Message);
                }
            }
        }
    }

    private async Task HandleRequestSafeAsync(HttpListenerContext context)
    {
        try
        {
            // 处理 CORS 预检
            context.Response.Headers["Access-Control-Allow-Origin"] = "*";
            context.Response.Headers["Access-Control-Allow-Methods"] = "GET, POST, OPTIONS";
            context.Response.Headers["Access-Control-Allow-Headers"] = "Content-Type";

            if (string.Equals(context.Request.HttpMethod, "OPTIONS", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = (int)HttpStatusCode.NoContent;
                context.Response.Close();
                return;
            }

            var path = context.Request.Url?.AbsolutePath ?? "/";
            if (string.Equals(context.Request.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase))
            {
                await HandleGetAsync(path, context.Response).ConfigureAwait(false);
            }
            else if (string.Equals(context.Request.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase))
            {
                using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
                var body = await reader.ReadToEndAsync().ConfigureAwait(false);
                await HandlePostAsync(path, body, context.Response).ConfigureAwait(false);
            }
            else
            {
                context.Response.StatusCode = (int)HttpStatusCode.MethodNotAllowed;
                context.Response.Close();
            }
        }
        catch (Exception exception)
        {
            try
            {
                context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;
                var errBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { error = exception.Message }));
                context.Response.ContentType = "application/json; charset=utf-8";
                await context.Response.OutputStream.WriteAsync(errBytes).ConfigureAwait(false);
                context.Response.Close();
            }
            catch
            {
                // 忽略二次关闭异常
            }
        }
    }

    private async Task HandleGetAsync(string path, HttpListenerResponse response)
    {
        if (path.Equals("/api/sim/status", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/health", StringComparison.OrdinalIgnoreCase))
        {
            var status = _host.GetStatusDto();
            await WriteJsonResponseAsync(response, HttpStatusCode.OK, status).ConfigureAwait(false);
            return;
        }

        response.StatusCode = (int)HttpStatusCode.NotFound;
        response.Close();
    }

    private async Task HandlePostAsync(string path, string bodyJson, HttpListenerResponse response)
    {
        switch (path.ToLowerInvariant())
        {
            case "/api/sim/fault":
            {
                var payload = Deserialize<FaultRequestPayload>(bodyJson);
                if (payload is null || string.IsNullOrWhiteSpace(payload.DeviceId) || string.IsNullOrWhiteSpace(payload.Kind))
                {
                    await WriteJsonResponseAsync(response, HttpStatusCode.BadRequest, new { error = "缺少 deviceId 或 kind 参数" }).ConfigureAwait(false);
                    return;
                }

                var success = _host.TryInjectFault(payload.DeviceId, payload.Kind, payload.Parameter, out var message);
                await WriteJsonResponseAsync(response, success ? HttpStatusCode.OK : HttpStatusCode.BadRequest, new { success, message }).ConfigureAwait(false);
                return;
            }

            case "/api/sim/resume":
            {
                var payload = Deserialize<ResumeRequestPayload>(bodyJson);
                var success = _host.TryResumeFault(payload?.DeviceId, out var message);
                await WriteJsonResponseAsync(response, success ? HttpStatusCode.OK : HttpStatusCode.BadRequest, new { success, message }).ConfigureAwait(false);
                return;
            }

            case "/api/sim/set":
            {
                var payload = Deserialize<SetRequestPayload>(bodyJson);
                if (payload is null || string.IsNullOrWhiteSpace(payload.DeviceId) || string.IsNullOrWhiteSpace(payload.Path))
                {
                    await WriteJsonResponseAsync(response, HttpStatusCode.BadRequest, new { error = "缺少 deviceId 或 path 参数" }).ConfigureAwait(false);
                    return;
                }

                var success = _host.TrySetValue(payload.DeviceId, payload.Path, payload.Value ?? string.Empty, out var message);
                await WriteJsonResponseAsync(response, success ? HttpStatusCode.OK : HttpStatusCode.BadRequest, new { success, message }).ConfigureAwait(false);
                return;
            }

            case "/api/sim/restart":
            {
                var payload = Deserialize<RestartRequestPayload>(bodyJson);
                if (payload is null || string.IsNullOrWhiteSpace(payload.DeviceId))
                {
                    await WriteJsonResponseAsync(response, HttpStatusCode.BadRequest, new { error = "缺少 deviceId 参数" }).ConfigureAwait(false);
                    return;
                }

                var (success, message) = await _host.RestartDeviceAsync(payload.DeviceId).ConfigureAwait(false);
                await WriteJsonResponseAsync(response, success ? HttpStatusCode.OK : HttpStatusCode.BadRequest, new { success, message }).ConfigureAwait(false);
                return;
            }

            default:
                response.StatusCode = (int)HttpStatusCode.NotFound;
                response.Close();
                break;
        }
    }

    private static T? Deserialize<T>(string json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static async Task WriteJsonResponseAsync(HttpListenerResponse response, HttpStatusCode statusCode, object data)
    {
        response.StatusCode = (int)statusCode;
        response.ContentType = "application/json; charset=utf-8";
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(data, JsonOptions));
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
        response.Close();
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _cts.Cancel();
        try
        {
            if (_listener.IsListening)
            {
                _listener.Stop();
            }
            _listener.Close();
        }
        catch
        {
            // 忽略关闭异常
        }

        if (_listenerLoop is not null)
        {
            try
            {
                await _listenerLoop.ConfigureAwait(false);
            }
            catch
            {
                // 忽略退出异常
            }
        }
        _cts.Dispose();
    }

    public sealed record FaultRequestPayload(string DeviceId, string Kind, string? Parameter);
    public sealed record ResumeRequestPayload(string? DeviceId);
    public sealed record SetRequestPayload(string DeviceId, string Path, string? Value);
    public sealed record RestartRequestPayload(string DeviceId);
}

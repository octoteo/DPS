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
            throw;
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
            if (!context.Request.IsLocal)
            {
                context.Response.StatusCode = (int)HttpStatusCode.Forbidden;
                context.Response.Close();
                return;
            }

            var origin = context.Request.Headers["Origin"];
            if (!string.IsNullOrEmpty(origin))
            {
                if (IsAllowedDevOrigin(origin))
                {
                    context.Response.Headers["Access-Control-Allow-Origin"] = origin;
                    context.Response.Headers["Access-Control-Allow-Methods"] = "GET, POST, OPTIONS";
                    context.Response.Headers["Access-Control-Allow-Headers"] = "Content-Type";
                }
                else
                {
                    context.Response.StatusCode = (int)HttpStatusCode.Forbidden;
                    context.Response.Close();
                    return;
                }
            }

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
        if (path == "/" || path.Equals("/index.html", StringComparison.OrdinalIgnoreCase))
        {
            await WriteHtmlResponseAsync(response, IndexHtml).ConfigureAwait(false);
            return;
        }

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

    private static async Task WriteHtmlResponseAsync(HttpListenerResponse response, string html)
    {
        response.StatusCode = (int)HttpStatusCode.OK;
        response.ContentType = "text/html; charset=utf-8";
        var bytes = Encoding.UTF8.GetBytes(html);
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
        response.Close();
    }

    private async Task HandlePostAsync(string path, string bodyJson, HttpListenerResponse response)
    {
        switch (path.ToLowerInvariant())
        {
            case "/api/sim/fault":
            {
                if (!TryDeserialize<FaultRequestPayload>(bodyJson, out var payload, out var jsonError))
                {
                    await WriteJsonResponseAsync(response, HttpStatusCode.BadRequest, new { success = false, ok = false, error = jsonError }).ConfigureAwait(false);
                    return;
                }

                var kind = payload?.EffectiveKind;
                if (payload is null || string.IsNullOrWhiteSpace(payload.DeviceId) || string.IsNullOrWhiteSpace(kind))
                {
                    await WriteJsonResponseAsync(response, HttpStatusCode.BadRequest, new { success = false, ok = false, error = "缺少 deviceId 或 kind/faultType 参数" }).ConfigureAwait(false);
                    return;
                }

                try
                {
                    var (success, message) = await _host.InjectFaultAsync(payload.DeviceId, kind, payload.EffectiveParameter).ConfigureAwait(false);
                    await WriteJsonResponseAsync(response, success ? HttpStatusCode.OK : HttpStatusCode.BadRequest, new { success, ok = success, message, error = success ? null : message }).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is ArgumentException or OverflowException or FormatException)
                {
                    await WriteJsonResponseAsync(response, HttpStatusCode.BadRequest, new { success = false, ok = false, error = $"故障参数无效或超出范围: {ex.Message}" }).ConfigureAwait(false);
                }
                return;
            }

            case "/api/sim/resume":
            case "/api/sim/fault/resume":
            {
                if (!TryDeserialize<ResumeRequestPayload>(bodyJson, out var payload, out var jsonError))
                {
                    await WriteJsonResponseAsync(response, HttpStatusCode.BadRequest, new { success = false, ok = false, error = jsonError }).ConfigureAwait(false);
                    return;
                }

                var targetDevice = payload?.DeviceId;
                var isAll = payload?.All == true || string.Equals(targetDevice, "*", StringComparison.OrdinalIgnoreCase);

                if (string.IsNullOrWhiteSpace(targetDevice) && !isAll)
                {
                    await WriteJsonResponseAsync(response, HttpStatusCode.BadRequest, new { success = false, ok = false, error = "请指定待恢复的 deviceId，或显式指定 all: true（或 deviceId: '*'）恢复全部" }).ConfigureAwait(false);
                    return;
                }

                var (success, message) = await _host.ResumeFaultAsync(isAll ? null : targetDevice).ConfigureAwait(false);
                await WriteJsonResponseAsync(response, success ? HttpStatusCode.OK : HttpStatusCode.BadRequest, new { success, ok = success, message }).ConfigureAwait(false);
                return;
            }

            case "/api/sim/set":
            {
                if (!TryDeserialize<SetRequestPayload>(bodyJson, out var payload, out var jsonError))
                {
                    await WriteJsonResponseAsync(response, HttpStatusCode.BadRequest, new { success = false, ok = false, error = jsonError }).ConfigureAwait(false);
                    return;
                }

                if (payload is null || string.IsNullOrWhiteSpace(payload.DeviceId) || string.IsNullOrWhiteSpace(payload.Path))
                {
                    await WriteJsonResponseAsync(response, HttpStatusCode.BadRequest, new { success = false, error = "缺少 deviceId 或 path 参数" }).ConfigureAwait(false);
                    return;
                }

                var success = _host.TrySetValue(payload.DeviceId, payload.Path, payload.Value ?? string.Empty, out var message, payload.DataType);
                await WriteJsonResponseAsync(response, success ? HttpStatusCode.OK : HttpStatusCode.BadRequest, new { success, message }).ConfigureAwait(false);
                return;
            }

            case "/api/sim/restart":
            {
                if (!TryDeserialize<RestartRequestPayload>(bodyJson, out var payload, out var jsonError))
                {
                    await WriteJsonResponseAsync(response, HttpStatusCode.BadRequest, new { success = false, ok = false, error = jsonError }).ConfigureAwait(false);
                    return;
                }

                if (payload is null || string.IsNullOrWhiteSpace(payload.DeviceId))
                {
                    await WriteJsonResponseAsync(response, HttpStatusCode.BadRequest, new { success = false, error = "缺少 deviceId 参数" }).ConfigureAwait(false);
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

    private static bool TryDeserialize<T>(string json, out T? result, out string? error) where T : class
    {
        result = null;
        error = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            return true;
        }

        try
        {
            result = JsonSerializer.Deserialize<T>(json, JsonOptions);
            return true;
        }
        catch (JsonException ex)
        {
            error = $"JSON 格式错误: {ex.Message}";
            return false;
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

    private bool IsAllowedDevOrigin(string origin)
    {
        if (Uri.TryCreate(origin, UriKind.Absolute, out var uri))
        {
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            {
                return false;
            }

            var host = uri.Host;
            var isLocalHost = string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase);
            return isLocalHost && (uri.Port == 4173 || uri.Port == 5173 || uri.Port == _port);
        }

        return false;
    }

    public sealed record FaultRequestPayload(
        string DeviceId,
        string? Kind = null,
        string? FaultType = null,
        string? Parameter = null,
        int? DelayMs = null)
    {
        public string? EffectiveKind => !string.IsNullOrWhiteSpace(Kind) ? Kind : FaultType;

        public string? EffectiveParameter =>
            !string.IsNullOrWhiteSpace(Parameter)
                ? Parameter
                : DelayMs?.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public sealed record ResumeRequestPayload(string? DeviceId, bool? All = null);
    public sealed record SetRequestPayload(string DeviceId, string Path, string? Value, string? DataType = null);
    public sealed record RestartRequestPayload(string DeviceId);

    private const string IndexHtml = """
        <!DOCTYPE html>
        <html lang="zh-CN">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1.0">
        <title>Domec DPS - 设备模拟器独立控制台</title>
        <style>
          :root {
            --bg: #14171a;
            --card: #1f2328;
            --border: #30363d;
            --text: #f0f6fc;
            --muted: #8b949e;
            --primary: #388bfd;
            --success: #238636;
            --danger: #da3633;
            --warning: #d29922;
          }
          body {
            margin: 0;
            padding: 24px;
            background: var(--bg);
            color: var(--text);
            font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, Helvetica, Arial, sans-serif;
          }
          header {
            display: flex;
            justify-content: space-between;
            align-items: center;
            border-bottom: 1px solid var(--border);
            padding-bottom: 16px;
            margin-bottom: 20px;
          }
          h1 { margin: 0; font-size: 20px; display: flex; align-items: center; gap: 8px; }
          .tip-bar {
            background: #1c2738;
            border: 1px solid #388bfd;
            padding: 12px 18px;
            border-radius: 6px;
            margin-bottom: 20px;
            display: flex;
            justify-content: space-between;
            align-items: center;
            font-size: 14px;
          }
          .tip-bar a {
            color: #58a6ff;
            font-weight: bold;
            text-decoration: none;
          }
          .tip-bar a:hover { text-decoration: underline; }
          .grid {
            display: grid;
            grid-template-columns: repeat(auto-fill, minmax(320px, 1fr));
            gap: 16px;
          }
          .card {
            background: var(--card);
            border: 1px solid var(--border);
            border-radius: 8px;
            padding: 16px;
          }
          .card-head {
            display: flex;
            justify-content: space-between;
            align-items: center;
            margin-bottom: 12px;
          }
          .card-title { font-weight: bold; font-size: 16px; }
          .badge {
            font-size: 12px;
            padding: 2px 8px;
            border-radius: 12px;
            font-weight: 500;
          }
          .badge-ok { background: #238636; color: #fff; }
          .badge-warn { background: #9e6a03; color: #fff; }
          .badge-err { background: #da3633; color: #fff; }
          .proto-meta { font-family: monospace; font-size: 13px; color: var(--muted); margin-bottom: 14px; }
          .actions { display: flex; flex-wrap: wrap; gap: 8px; }
          button {
            background: #21262d;
            color: #c9d1d9;
            border: 1px solid #30363d;
            padding: 6px 12px;
            border-radius: 6px;
            cursor: pointer;
            font-size: 13px;
            transition: all 0.15s ease;
          }
          button:hover { background: #30363d; border-color: #8b949e; }
          button.primary { background: #238636; border-color: #2ea043; color: #fff; }
          button.primary:hover { background: #2ea043; }
          button.danger { background: #da3633; border-color: #f85149; color: #fff; }
          button.danger:hover { background: #b62324; }
          .msg-toast {
            margin-top: 14px;
            font-size: 13px;
            color: #58a6ff;
            min-height: 20px;
          }
        </style>
        </head>
        <body>
        <header>
          <div>
            <h1>⚡ Domec DPS 设备模拟器独立控制台</h1>
            <span style="color:var(--muted);font-size:13px;">轻量 HTTP 控制通道 · 端口 15000</span>
          </div>
          <button onclick="loadStatus()">🔄 刷新状态</button>
        </header>

        <div class="tip-bar">
          <span>💡 提示：DPS 完整生产业务界面运行在前端开发端口</span>
          <a href="http://127.0.0.1:4173" target="_blank">👉 前往 DPS 工作站界面 (http://127.0.0.1:4173)</a>
        </div>

        <div id="grid" class="grid">正在连接并加载设备状态...</div>

        <div id="toast" class="msg-toast"></div>

        <script>
        async function loadStatus() {
          try {
            const res = await fetch('/api/sim/status');
            const data = await res.json();
            renderDevices(data.devices || []);
          } catch(e) {
            document.getElementById('grid').innerHTML = '<div style="color:var(--danger)">无法连接到模拟器状态服务：' + e.message + '</div>';
          }
        }

        function renderDevices(devices) {
          const container = document.getElementById('grid');
          if(!devices.length) {
            container.innerHTML = '<div>无活动虚拟设备</div>';
            return;
          }
          container.innerHTML = devices.map(d => {
            const isFault = d.injectedFaults && d.injectedFaults.length > 0;
            const isRunning = d.running === true || (d.running === undefined && !isFault);
            const badge = isFault 
              ? '<span class="badge badge-err">故障 (' + d.injectedFaults.join(',') + ')</span>'
              : (isRunning ? '<span class="badge badge-ok">运行中</span>' : '<span class="badge badge-warn">已停机</span>');
            const isOpcUa = d.type === 'OpcUa';
            const restartBtn = isOpcUa ? `<button onclick="postAct('/api/sim/restart', {deviceId:'${d.id}'})">🔄 重启</button>` : '';
            return `
              <div class="card">
                <div class="card-head">
                  <span class="card-title">${d.id}</span>
                  ${badge}
                </div>
                <div class="proto-meta">${d.type} · 端口 ${d.port}</div>
                <div class="actions">
                  <button onclick="postAct('/api/sim/fault', {deviceId:'${d.id}', kind:'bad'})">⚡ 坏质量</button>
                  <button onclick="postAct('/api/sim/fault', {deviceId:'${d.id}', kind:'delay', parameter:'2000'})">⏱ 延迟2s</button>
                  <button class="danger" onclick="postAct('/api/sim/fault', {deviceId:'${d.id}', kind:'stop'})">🛑 停机</button>
                  <button class="primary" onclick="postAct('/api/sim/resume', {deviceId:'${d.id}'})">✔ 恢复</button>
                  ${restartBtn}
                </div>
              </div>
            `;
          }).join('');
        }

        async function postAct(url, payload) {
          const toast = document.getElementById('toast');
          toast.innerText = '正在执行指令...';
          try {
            const res = await fetch(url, {
              method: 'POST',
              headers: {'Content-Type': 'application/json'},
              body: JSON.stringify(payload)
            });
            const data = await res.json().catch(() => ({}));
            if (!res.ok || data.success === false || data.ok === false) {
              const msg = data.error || data.message || ('HTTP ' + res.status);
              throw new Error(msg);
            }
            toast.innerText = data.message || '操作成功完成！';
            setTimeout(() => { toast.innerText = ''; }, 3000);
            await loadStatus();
          } catch(e) {
            toast.innerText = '操作失败: ' + e.message;
          }
        }

        loadStatus();
        setInterval(loadStatus, 3000);
        </script>
        </body>
        </html>
        """;
}

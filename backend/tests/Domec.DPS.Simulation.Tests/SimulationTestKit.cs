using System.Net.Sockets;
using System.Text;

namespace Domec.DPS.Simulation.Tests;

/// <summary>模拟器测试辅助：等待条件 + 超时受控的 TCP 客户端读写。</summary>
internal static class SimulationTestKit
{
    public static async Task WaitForAsync(Func<bool> condition, TimeSpan? timeout = null, string? context = null)
    {
        using var cts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(10));
        while (!condition())
        {
            try
            {
                await Task.Delay(10, cts.Token);
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException($"等待超时：{context ?? condition.Method.Name}");
            }
        }
    }

    /// <summary>发送字节并读取响应（总超时 5s）；连接关闭返回空数组。</summary>
    public static async Task<byte[]> SendAndReceiveAsync(TcpClient client, ReadOnlyMemory<byte> payload, TimeSpan? timeout = null)
    {
        using var cts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(5));
        var stream = client.GetStream();
        await stream.WriteAsync(payload, cts.Token);
        await stream.FlushAsync(cts.Token);
        var buffer = new byte[4096];
        var read = await stream.ReadAsync(buffer, cts.Token);
        return buffer[..read];
    }

    /// <summary>发送一行 JSON 并读取一行应答（LineDelimitedJson 帧）。</summary>
    public static async Task<string> SendLineAndReceiveAsync(TcpClient client, string jsonLine, TimeSpan? timeout = null)
    {
        using var cts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(5));
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.UTF8.GetBytes(jsonLine + "\n"), cts.Token);
        await stream.FlushAsync(cts.Token);
        var line = new List<byte>();
        var chunk = new byte[1024];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, cts.Token);
            if (read == 0)
            {
                throw new IOException("连接在对端应答前关闭。");
            }

            for (var index = 0; index < read; index++)
            {
                if (chunk[index] == (byte)'\n')
                {
                    return Encoding.UTF8.GetString(line.ToArray());
                }

                line.Add(chunk[index]);
            }
        }
    }

    /// <summary>尝试连接端口（200ms 超时）。</summary>
    public static bool IsPortListening(int port)
    {
        try
        {
            using var client = new TcpClient();
            var asyncResult = client.BeginConnect("127.0.0.1", port, null, null);
            var connected = asyncResult.AsyncWaitHandle.WaitOne(TimeSpan.FromMilliseconds(200));
            if (connected && client.Connected)
            {
                client.EndConnect(asyncResult);
                return true;
            }

            return false;
        }
        catch (SocketException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }
}

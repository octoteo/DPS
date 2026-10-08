using System.Diagnostics;
using Domec.DPS.Simulation;
using Domec.DPS.Simulation.Http;
using Microsoft.Extensions.Logging;
using SimulationConfiguration = Domec.DPS.Simulation.Configuration.SimulationConfiguration;

namespace Domec.DPS.Simulation;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Contains("--help", StringComparer.OrdinalIgnoreCase) ||
            args.Contains("-h", StringComparer.OrdinalIgnoreCase))
        {
            PrintUsage();
            return 0;
        }

        var configPath = ResolveConfigPath(args);
        SimulationConfiguration configuration;
        try
        {
            configuration = SimulationConfiguration.Load(configPath);
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException)
        {
            WriteLog("ConfigurationError", exception.Message);
            PrintUsage();
            return 2;
        }

        using var shutdown = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            shutdown.Cancel();
        };

        using var loggerFactory = LoggerFactory.Create(builder =>
            builder.AddSimpleConsole(options =>
            {
                options.SingleLine = true;
                options.TimestampFormat = "O ";
            }).SetMinimumLevel(LogLevel.Information));
        var logger = loggerFactory.CreateLogger("Domec.DPS.Simulation");

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            WriteLog("FatalAppDomain", e.ExceptionObject?.ToString() ?? "Unknown unhandled exception");
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            WriteLog("FatalUnobservedTask", e.Exception?.ToString() ?? "Unknown unobserved task exception");
        };

        try
        {
            var stopwatch = Stopwatch.StartNew();
            await using var host = await SimulationHost.StartAsync(configuration, logger, shutdown.Token)
                .ConfigureAwait(false);
            WriteLog("Started", $"{configuration.Devices.Count} simulated devices from {configPath} in {stopwatch.ElapsedMilliseconds}ms.");

            var httpPort = ResolveHttpPort(args);
            SimulationHttpServer? httpServer = null;
            if (httpPort > 0)
            {
                httpServer = new SimulationHttpServer(host, httpPort, logger);
                await httpServer.StartAsync().ConfigureAwait(false);
            }

            try
            {
                var isHeadless = args.Contains("--headless", StringComparer.OrdinalIgnoreCase) || Console.IsInputRedirected;
                if (isHeadless)
                {
                    // 后台/服务化启动（stdin 不是交互控制台）：不读控制台，
                    // 仅 Ctrl+C / kill 触发停机。
                    await Task.Delay(Timeout.Infinite, shutdown.Token).ConfigureAwait(false);
                }
                else
                {
                    await host.RunConsoleAsync(shutdown.Token).ConfigureAwait(false);
                }

                WriteLog("Stopped", "Device simulator host exited.");
                return 0;
            }
            finally
            {
                if (httpServer is not null)
                {
                    await httpServer.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
        {
            WriteLog("Stopped", "Device simulator host cancelled by operator (Ctrl+C).");
            return 0;
        }
        catch (Exception exception)
        {
            WriteLog("Fatal", exception.ToString());
            return 10;
        }
    }

    private static string ResolveConfigPath(string[] args)
    {
        for (var index = 0; index < args.Length - 1; index++)
        {
            if (args[index].Equals("--config", StringComparison.OrdinalIgnoreCase))
            {
                return Path.GetFullPath(args[index + 1]);
            }
        }
        // 允许第一个位置参数直接作为配置路径（Start-Process ArgumentList 场景）。
        var positional = args.FirstOrDefault(arg => !arg.StartsWith('-'));
        if (positional is not null)
        {
            return Path.GetFullPath(positional);
        }
        return Path.Combine(AppContext.BaseDirectory, SimulationConfiguration.DefaultFileName);
    }

    private static int ResolveHttpPort(string[] args)
    {
        if (args.Contains("--no-http", StringComparer.OrdinalIgnoreCase))
        {
            return 0;
        }

        for (var index = 0; index < args.Length - 1; index++)
        {
            if (args[index].Equals("--http-port", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(args[index + 1], out var port))
            {
                return port;
            }
        }

        var env = Environment.GetEnvironmentVariable("DPS_SIM_HTTP_PORT");
        if (!string.IsNullOrWhiteSpace(env) && int.TryParse(env, out var envPort))
        {
            return envPort;
        }

        return 15000;
    }

    private static void PrintUsage() => Console.WriteLine(
        "Domec.DPS.Simulation [--config <simulation.json>] [--http-port <15000>] [--no-http]" + Environment.NewLine +
        "  开发/CI 用设备模拟器宿主（OPC UA / Modbus TCP / Custom TCP 三类虚拟设备，文档 #55 设备基线）。" + Environment.NewLine +
        "  默认配置文件为程序同目录 simulation.json；HTTP 控制服务默认监听 127.0.0.1:15000。" + Environment.NewLine +
        "  控制台命令：status/set/inject fault/resume/restart/quit。");

    private static void WriteLog(string eventName, string detail) => Console.WriteLine(
        "{0:O} event={1} detail={2}",
        DateTimeOffset.UtcNow,
        eventName,
        detail.ReplaceLineEndings(" "));
}


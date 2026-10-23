using System.Diagnostics;
using System.Globalization;

namespace Domec.DPS.KioskLauncher;

internal static class Program
{
    private const string InstanceMutexName = "Domec.DPS.KioskLauncher";

    public static async Task<int> Main(string[] args)
    {
        if (args.Contains("--help", StringComparer.OrdinalIgnoreCase))
        {
            PrintUsage();
            return 0;
        }

        KioskLauncherOptions options;
        try
        {
            options = KioskLauncherOptions.Parse(args);
        }
        catch (ArgumentException exception)
        {
            WriteLog("ConfigurationError", exception.Message);
            PrintUsage();
            return 2;
        }

        using var instanceMutex = new Mutex(initiallyOwned: true, InstanceMutexName, out var ownsMutex);
        if (!ownsMutex)
        {
            WriteLog("AlreadyRunning", "Another KioskLauncher instance is active in this Windows session.");
            return 3;
        }

        using var shutdown = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            shutdown.Cancel();
        };

        try
        {
            var edgePath = EdgeExecutableLocator.Resolve(options.EdgePath);
            Directory.CreateDirectory(options.ProfileDirectory);
            using var healthClient = CreateHealthClient();
            var supervisor = new KioskSupervisor(options, edgePath, healthClient);
            return await supervisor.RunAsync(shutdown.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
        {
            WriteLog("Stopped", "KioskLauncher stopped by an operator or service-control request.");
            return 0;
        }
        catch (Exception exception)
        {
            WriteLog("Fatal", exception.ToString());
            return 10;
        }
        finally
        {
            instanceMutex.ReleaseMutex();
        }
    }

    private static HttpClient CreateHealthClient()
    {
        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            ConnectTimeout = TimeSpan.FromSeconds(3),
        };
        return new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(5),
        };
    }

    private static void PrintUsage() => Console.WriteLine(
        "Domec.DPS.KioskLauncher [--url http://127.0.0.1:5080/] " +
        "[--health-url http://127.0.0.1:5080/health/service-ready] " +
        "[--edge-path <msedge.exe>] [--profile-directory <path>] " +
        "[--startup-timeout-seconds 180] [--restart-delay-seconds 2] " +
        "[--restart-window-seconds 300] [--max-restarts 10]");

    internal static void WriteLog(string eventName, string detail) => Console.WriteLine(
        "{0:O} event={1} detail={2}",
        DateTimeOffset.UtcNow,
        eventName,
        detail.ReplaceLineEndings(" "));
}

internal sealed record KioskLauncherOptions(
    Uri ApplicationUri,
    Uri HealthUri,
    string? EdgePath,
    string ProfileDirectory,
    TimeSpan StartupTimeout,
    TimeSpan RestartDelay,
    TimeSpan RestartWindow,
    int MaximumRestarts)
{
    public static KioskLauncherOptions Parse(string[] args)
    {
        var values = ParsePairs(args);
        var applicationUri = ParseLoopbackUri(
            Get(values, "--url") ?? Environment.GetEnvironmentVariable("DPS_KIOSK_URL") ??
            "http://127.0.0.1:5080/",
            "--url");
        var healthUri = ParseLoopbackUri(
            Get(values, "--health-url") ?? new Uri(applicationUri, "/health/service-ready").AbsoluteUri,
            "--health-url");
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var profileDirectory = Path.GetFullPath(
            Get(values, "--profile-directory") ??
            Path.Combine(programData, "Domec", "DPS", "Kiosk", "EdgeProfile"));

        return new KioskLauncherOptions(
            applicationUri,
            healthUri,
            Get(values, "--edge-path") ?? Environment.GetEnvironmentVariable("DPS_EDGE_PATH"),
            profileDirectory,
            TimeSpan.FromSeconds(ParseInteger(values, "--startup-timeout-seconds", 180, 10, 3_600)),
            TimeSpan.FromSeconds(ParseInteger(values, "--restart-delay-seconds", 2, 1, 60)),
            TimeSpan.FromSeconds(ParseInteger(values, "--restart-window-seconds", 300, 30, 3_600)),
            ParseInteger(values, "--max-restarts", 10, 1, 100));
    }

    private static Dictionary<string, string> ParsePairs(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < args.Length; index += 2)
        {
            if (index + 1 >= args.Length || !args[index].StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException($"Expected a --name value pair near argument {index + 1}.");
            }

            if (!values.TryAdd(args[index], args[index + 1]))
            {
                throw new ArgumentException($"Duplicate option '{args[index]}'.");
            }
        }

        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--url",
            "--health-url",
            "--edge-path",
            "--profile-directory",
            "--startup-timeout-seconds",
            "--restart-delay-seconds",
            "--restart-window-seconds",
            "--max-restarts",
        };
        var unknown = values.Keys.FirstOrDefault(key => !known.Contains(key));
        if (unknown is not null)
        {
            throw new ArgumentException($"Unknown option '{unknown}'.");
        }

        return values;
    }

    private static string? Get(IReadOnlyDictionary<string, string> values, string name) =>
        values.TryGetValue(name, out var value) ? value : null;

    private static int ParseInteger(
        IReadOnlyDictionary<string, string> values,
        string name,
        int defaultValue,
        int minimum,
        int maximum)
    {
        var raw = Get(values, name);
        if (raw is null)
        {
            return defaultValue;
        }

        if (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ||
            value < minimum || value > maximum)
        {
            throw new ArgumentException($"{name} must be an integer between {minimum} and {maximum}.");
        }

        return value;
    }

    private static Uri ParseLoopbackUri(string value, string optionName)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            !uri.IsLoopback ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new ArgumentException(
                $"{optionName} must be an absolute loopback HTTP(S) URI without credentials or a fragment.");
        }

        return uri;
    }
}

internal static class EdgeExecutableLocator
{
    public static string Resolve(string? configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            var fullPath = Path.GetFullPath(configuredPath);
            return File.Exists(fullPath)
                ? fullPath
                : throw new FileNotFoundException("The configured Microsoft Edge executable does not exist.", fullPath);
        }

        var candidates = new[]
        {
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Microsoft", "Edge", "Application", "msedge.exe"),
        };
        return candidates.FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException(
                "Microsoft Edge was not found. Configure --edge-path or DPS_EDGE_PATH.");
    }
}

internal sealed class KioskSupervisor(
    KioskLauncherOptions options,
    string edgePath,
    HttpClient healthClient)
{
    private readonly Queue<DateTimeOffset> _restartHistory = new();

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await WaitForServiceReadyAsync(cancellationToken).ConfigureAwait(false);
            RegisterRestartAttempt();
            if (_restartHistory.Count > options.MaximumRestarts)
            {
                Program.WriteLog(
                    "RestartBudgetExceeded",
                    $"Edge exited more than {options.MaximumRestarts} times within {options.RestartWindow}.");
                return 12;
            }

            using var edge = StartEdge();
            try
            {
                await edge.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
                Program.WriteLog("EdgeExited", $"pid={edge.Id} exitCode={edge.ExitCode}");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                TryTerminate(edge);
                throw;
            }

            await Task.Delay(options.RestartDelay, cancellationToken).ConfigureAwait(false);
        }

        return 0;
    }

    private async Task WaitForServiceReadyAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.StartupTimeout);
        var attempt = 0;
        while (true)
        {
            timeout.Token.ThrowIfCancellationRequested();
            attempt++;
            try
            {
                using var response = await healthClient.GetAsync(
                    options.HealthUri,
                    HttpCompletionOption.ResponseHeadersRead,
                    timeout.Token).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    Program.WriteLog("ServiceReady", $"uri={options.HealthUri} attempts={attempt}");
                    return;
                }
            }
            catch (HttpRequestException) when (!timeout.IsCancellationRequested)
            {
                // The Server is still starting or SCM is restarting it.
            }
            catch (TaskCanceledException) when (!timeout.IsCancellationRequested)
            {
                // One health request timed out; the overall startup budget remains authoritative.
            }

            await Task.Delay(TimeSpan.FromSeconds(1), timeout.Token).ConfigureAwait(false);
        }
    }

    private Process StartEdge()
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = edgePath,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("--kiosk");
        startInfo.ArgumentList.Add(options.ApplicationUri.AbsoluteUri);
        startInfo.ArgumentList.Add("--edge-kiosk-type=fullscreen");
        startInfo.ArgumentList.Add("--no-first-run");
        startInfo.ArgumentList.Add("--no-default-browser-check");
        startInfo.ArgumentList.Add("--disable-fre");
        startInfo.ArgumentList.Add("--disable-features=Translate");
        startInfo.ArgumentList.Add($"--user-data-dir={options.ProfileDirectory}");

        var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Microsoft Edge did not return a process handle.");
        Program.WriteLog("EdgeStarted", $"pid={process.Id} uri={options.ApplicationUri}");
        return process;
    }

    private void RegisterRestartAttempt()
    {
        var now = DateTimeOffset.UtcNow;
        var earliest = now - options.RestartWindow;
        while (_restartHistory.TryPeek(out var timestamp) && timestamp < earliest)
        {
            _restartHistory.Dequeue();
        }

        _restartHistory.Enqueue(now);
    }

    private static void TryTerminate(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(TimeSpan.FromSeconds(5));
            }
        }
        catch (InvalidOperationException)
        {
            // The process exited between HasExited and Kill.
        }
    }
}

using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Domec.DPS.KioskLauncher;

internal enum BrowserKind
{
    Edge,
    Chrome,
    Brave,
    Chromium,
    Firefox,
    GenericChromium,
}

internal sealed record BrowserInfo(
    string Name,
    string ExecutablePath,
    BrowserKind Kind);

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
            var browser = BrowserExecutableLocator.Resolve(options.BrowserPath);
            WriteLog("BrowserSelected", $"kind={browser.Kind} name={browser.Name} path={browser.ExecutablePath}");

            Directory.CreateDirectory(options.ProfileDirectory);
            using var healthClient = CreateHealthClient();
            using var supervisor = new KioskSupervisor(options, browser, healthClient);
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
        "[--browser-path <path>] [--edge-path <msedge.exe>] [--profile-directory <path>] " +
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
    string? BrowserPath,
    string ProfileDirectory,
    TimeSpan StartupTimeout,
    TimeSpan RestartDelay,
    TimeSpan RestartWindow,
    int MaximumRestarts)
{
    /// <summary>向后兼容别名：保留 EdgePath 访问器。</summary>
    public string? EdgePath => BrowserPath;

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

        var browserPath = Get(values, "--browser-path") ??
                          Get(values, "--edge-path") ??
                          Environment.GetEnvironmentVariable("DPS_BROWSER_PATH") ??
                          Environment.GetEnvironmentVariable("DPS_EDGE_PATH");

        return new KioskLauncherOptions(
            applicationUri,
            healthUri,
            browserPath,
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
            "--browser-path",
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

/// <summary>向后兼容别名定位器：保留 EdgeExecutableLocator 类型供已有单元测试与调用方使用。</summary>
internal static class EdgeExecutableLocator
{
    public static string Resolve(string? configuredPath) =>
        BrowserExecutableLocator.Resolve(configuredPath).ExecutablePath;
}

/// <summary>
/// 工业触控终端跨浏览器定位器：
/// 支持 Windows 注册表客户端智能探测、多目录标准路径扫描及显式路径指定。
/// </summary>
internal static class BrowserExecutableLocator
{
    public static BrowserInfo Resolve(string? configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            var fullPath = Path.GetFullPath(configuredPath);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("The configured browser executable does not exist.", fullPath);
            }

            var name = Path.GetFileNameWithoutExtension(fullPath);
            var kind = DetectBrowserKind(fullPath);
            return new BrowserInfo(name, fullPath, kind);
        }

        var detected = EnumerateInstalledBrowsers();
        if (detected.Count == 0)
        {
            throw new FileNotFoundException(
                "No supported browser was detected on this system. " +
                "Please install Microsoft Edge, Google Chrome, Brave, or Firefox, " +
                "or specify --browser-path / DPS_BROWSER_PATH.");
        }

        // 工业终端适配优先级：Edge > Chrome > Brave > Chromium > GenericChromium > Firefox
        return detected
            .OrderBy(b => b.Kind switch
            {
                BrowserKind.Edge => 1,
                BrowserKind.Chrome => 2,
                BrowserKind.Brave => 3,
                BrowserKind.Chromium => 4,
                BrowserKind.GenericChromium => 5,
                BrowserKind.Firefox => 6,
                _ => 10,
            })
            .First();
    }

    public static IReadOnlyList<BrowserInfo> EnumerateInstalledBrowsers()
    {
        var found = new Dictionary<string, BrowserInfo>(StringComparer.OrdinalIgnoreCase);

        // 1. 尝试从 Windows 注册表 StartMenuInternet 客户端枚举已注册的浏览器
        if (OperatingSystem.IsWindows())
        {
            try
            {
                EnumerateRegistryBrowsers(Registry.LocalMachine, @"SOFTWARE\Clients\StartMenuInternet", found);
                EnumerateRegistryBrowsers(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Clients\StartMenuInternet", found);
                EnumerateRegistryBrowsers(Registry.CurrentUser, @"Software\Clients\StartMenuInternet", found);
            }
            catch
            {
                // 忽略注册表访问受限环境异常
            }
        }

        // 2. 合并扫描经典 Program Files / LocalAppData 默认安装路径（作为高可靠防线）
        var standardCandidates = GetStandardBrowserCandidates();
        foreach (var (name, path) in standardCandidates)
        {
            if (File.Exists(path) && !found.ContainsKey(path))
            {
                found.Add(path, new BrowserInfo(name, path, DetectBrowserKind(path)));
            }
        }

        return found.Values.ToList();
    }

    [SupportedOSPlatform("windows")]
    private static void EnumerateRegistryBrowsers(
        RegistryKey rootKey,
        string subKeyPath,
        Dictionary<string, BrowserInfo> found)
    {
        using var parentKey = rootKey.OpenSubKey(subKeyPath);
        if (parentKey is null)
        {
            return;
        }

        foreach (var subKeyName in parentKey.GetSubKeyNames())
        {
            using var browserKey = parentKey.OpenSubKey(subKeyName);
            if (browserKey is null) continue;

            var displayName = browserKey.GetValue(null) as string ?? subKeyName;
            using var commandKey = browserKey.OpenSubKey(@"shell\open\command");
            if (commandKey is null) continue;

            var rawCommand = commandKey.GetValue(null) as string;
            if (string.IsNullOrWhiteSpace(rawCommand)) continue;

            var executablePath = ExtractExecutablePath(rawCommand);
            if (!string.IsNullOrWhiteSpace(executablePath) &&
                File.Exists(executablePath) &&
                !found.ContainsKey(executablePath))
            {
                var kind = DetectBrowserKind(executablePath);
                // 过滤已过时且不兼容现代前端的 Internet Explorer
                if (!string.Equals(Path.GetFileName(executablePath), "iexplore.exe", StringComparison.OrdinalIgnoreCase))
                {
                    found.Add(executablePath, new BrowserInfo(displayName, executablePath, kind));
                }
            }
        }
    }

    public static BrowserKind DetectBrowserKind(string executablePath)
    {
        var fileName = Path.GetFileName(executablePath).ToLowerInvariant();

        if (fileName.Contains("msedge"))
        {
            return BrowserKind.Edge;
        }
        if (fileName.Contains("brave"))
        {
            return BrowserKind.Brave;
        }
        if (fileName.Contains("chrome"))
        {
            return executablePath.Contains("Chromium", StringComparison.OrdinalIgnoreCase)
                ? BrowserKind.Chromium
                : BrowserKind.Chrome;
        }
        if (fileName.Contains("firefox"))
        {
            return BrowserKind.Firefox;
        }

        return BrowserKind.GenericChromium;
    }

    internal static string? ExtractExecutablePath(string rawCommand)
    {
        if (string.IsNullOrWhiteSpace(rawCommand)) return null;

        var trimmed = rawCommand.Trim();
        if (trimmed.StartsWith('"'))
        {
            var closingQuote = trimmed.IndexOf('"', 1);
            if (closingQuote > 1)
            {
                return trimmed[1..closingQuote];
            }
        }

        var match = Regex.Match(trimmed, @"^(?<path>[^\s]+\.exe)", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups["path"].Value : trimmed;
    }

    private static IEnumerable<(string Name, string Path)> GetStandardBrowserCandidates()
    {
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        // Microsoft Edge
        yield return ("Microsoft Edge", Path.Combine(programFilesX86, "Microsoft", "Edge", "Application", "msedge.exe"));
        yield return ("Microsoft Edge", Path.Combine(programFiles, "Microsoft", "Edge", "Application", "msedge.exe"));
        yield return ("Microsoft Edge", Path.Combine(localAppData, "Microsoft", "Edge", "Application", "msedge.exe"));

        // Google Chrome
        yield return ("Google Chrome", Path.Combine(programFiles, "Google", "Chrome", "Application", "chrome.exe"));
        yield return ("Google Chrome", Path.Combine(programFilesX86, "Google", "Chrome", "Application", "chrome.exe"));
        yield return ("Google Chrome", Path.Combine(localAppData, "Google", "Chrome", "Application", "chrome.exe"));

        // Brave Browser
        yield return ("Brave Browser", Path.Combine(programFiles, "BraveSoftware", "Brave-Browser", "Application", "brave.exe"));
        yield return ("Brave Browser", Path.Combine(programFilesX86, "BraveSoftware", "Brave-Browser", "Application", "brave.exe"));
        yield return ("Brave Browser", Path.Combine(localAppData, "BraveSoftware", "Brave-Browser", "Application", "brave.exe"));

        // Chromium
        yield return ("Chromium", Path.Combine(programFiles, "Chromium", "Application", "chrome.exe"));
        yield return ("Chromium", Path.Combine(localAppData, "Chromium", "Application", "chrome.exe"));

        // Mozilla Firefox
        yield return ("Mozilla Firefox", Path.Combine(programFiles, "Mozilla Firefox", "firefox.exe"));
        yield return ("Mozilla Firefox", Path.Combine(programFilesX86, "Mozilla Firefox", "firefox.exe"));
    }
}

internal sealed class KioskSupervisor(
    KioskLauncherOptions options,
    BrowserInfo browser,
    HttpClient healthClient) : IDisposable
{
    private readonly Queue<DateTimeOffset> _restartHistory = new();
    private readonly WindowsJobObject _job = new();

    public void Dispose() => _job.Dispose();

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
                    $"{browser.Name} exited more than {options.MaximumRestarts} times within {options.RestartWindow}.");
                return 12;
            }

            using var process = StartBrowser();
            try
            {
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
                Program.WriteLog("BrowserExited", $"kind={browser.Kind} name={browser.Name} pid={process.Id} exitCode={process.ExitCode}");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                TryTerminate(process);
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

    private Process StartBrowser()
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = browser.ExecutablePath,
            UseShellExecute = false,
        };

        if (browser.Kind == BrowserKind.Firefox)
        {
            // Mozilla Firefox Gecko 内核全屏参数
            startInfo.ArgumentList.Add("-kiosk");
            startInfo.ArgumentList.Add(options.ApplicationUri.AbsoluteUri);
            startInfo.ArgumentList.Add("-private-window");
            startInfo.ArgumentList.Add("-profile");
            startInfo.ArgumentList.Add(options.ProfileDirectory);
        }
        else
        {
            // Chromium 衍生内核（Edge、Chrome、Brave、Chromium 等）
            startInfo.ArgumentList.Add("--kiosk");
            startInfo.ArgumentList.Add(options.ApplicationUri.AbsoluteUri);

            if (browser.Kind == BrowserKind.Edge)
            {
                startInfo.ArgumentList.Add("--edge-kiosk-type=fullscreen");
            }
            else
            {
                // 屏蔽 Chrome / Brave 弹窗更新提示与双指误触
                startInfo.ArgumentList.Add("--check-for-update-interval=31536000");
            }

            startInfo.ArgumentList.Add("--no-first-run");
            startInfo.ArgumentList.Add("--no-default-browser-check");
            startInfo.ArgumentList.Add("--disable-fre");
            startInfo.ArgumentList.Add("--disable-features=Translate");
            startInfo.ArgumentList.Add("--touch-events=enabled");
            startInfo.ArgumentList.Add("--enable-virtual-keyboard");
            startInfo.ArgumentList.Add($"--user-data-dir={options.ProfileDirectory}");
        }

        var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Browser '{browser.Name}' did not return a process handle.");
        Program.WriteLog("BrowserStarted", $"kind={browser.Kind} name={browser.Name} pid={process.Id} uri={options.ApplicationUri}");
        _job.AssignProcess(process);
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

/// <summary>
/// Windows 原生作业对象 (Job Object) 封装：
/// 配置 JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE 标记，确保 KioskLauncher 被任何外部手段终止时，
/// Windows 内核自动级联销毁由它启动的所有浏览器子进程，杜绝孤儿进程脱钩残留。
/// </summary>
internal sealed class WindowsJobObject : IDisposable
{
    private IntPtr _handle;
    private bool _disposed;

    public WindowsJobObject()
    {
        if (!OperatingSystem.IsWindows()) return;

        _handle = CreateJobObject(IntPtr.Zero, null);
        if (_handle == IntPtr.Zero) return;

        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION
            {
                LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            }
        };

        var length = (uint)Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
        var ptr = Marshal.AllocHGlobal((int)length);
        try
        {
            Marshal.StructureToPtr(info, ptr, false);
            if (!SetInformationJobObject(_handle, JobObjectInfoClass.ExtendedLimitInformation, ptr, length))
            {
                Program.WriteLog("JobObjectWarning", "Failed to set JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE.");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    public void AssignProcess(Process process)
    {
        if (!OperatingSystem.IsWindows() || _handle == IntPtr.Zero || process.HasExited) return;

        try
        {
            if (!AssignProcessToJobObject(_handle, process.Handle))
            {
                var error = Marshal.GetLastWin32Error();
                Program.WriteLog("JobObjectAssignWarning", $"AssignProcessToJobObject failed with error {error}.");
            }
        }
        catch (Exception ex)
        {
            Program.WriteLog("JobObjectAssignException", ex.Message);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_handle != IntPtr.Zero)
        {
            CloseHandle(_handle);
            _handle = IntPtr.Zero;
        }
    }

    private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;

    private enum JobObjectInfoClass
    {
        ExtendedLimitInformation = 9
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryLimit;
        public UIntPtr PeakJobMemoryLimit;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string? lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(
        IntPtr hJob,
        JobObjectInfoClass JobObjectInfoClass,
        IntPtr lpJobObjectInfo,
        uint cbJobObjectInfoLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);
}

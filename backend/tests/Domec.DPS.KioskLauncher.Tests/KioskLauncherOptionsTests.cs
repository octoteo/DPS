using Domec.DPS.KioskLauncher;

namespace Domec.DPS.KioskLauncher.Tests;

public sealed class KioskLauncherOptionsTests
{
    [Fact]
    public void ParseAcceptsExplicitLoopbackConfiguration()
    {
        var profile = Path.Combine(Path.GetTempPath(), "DPS Kiosk Profile");
        var options = KioskLauncherOptions.Parse(
        [
            "--url", "http://127.0.0.1:5080/hmi/",
            "--health-url", "http://localhost:5080/health/service-ready",
            "--profile-directory", profile,
            "--startup-timeout-seconds", "60",
            "--restart-delay-seconds", "3",
            "--restart-window-seconds", "120",
            "--max-restarts", "5",
        ]);

        Assert.Equal("http://127.0.0.1:5080/hmi/", options.ApplicationUri.AbsoluteUri);
        Assert.Equal("http://localhost:5080/health/service-ready", options.HealthUri.AbsoluteUri);
        Assert.Equal(Path.GetFullPath(profile), options.ProfileDirectory);
        Assert.Equal(TimeSpan.FromSeconds(60), options.StartupTimeout);
        Assert.Equal(TimeSpan.FromSeconds(3), options.RestartDelay);
        Assert.Equal(TimeSpan.FromSeconds(120), options.RestartWindow);
        Assert.Equal(5, options.MaximumRestarts);
    }

    [Theory]
    [InlineData("http://192.0.2.10:5080/")]
    [InlineData("ftp://127.0.0.1/")]
    [InlineData("http://user:password@127.0.0.1:5080/")]
    [InlineData("http://127.0.0.1:5080/#fragment")]
    public void ParseRejectsUnsafeApplicationUri(string uri)
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            KioskLauncherOptions.Parse(["--url", uri]));

        Assert.Contains("loopback HTTP(S)", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ParseRejectsUnknownAndDuplicateOptions()
    {
        Assert.Throws<ArgumentException>(() => KioskLauncherOptions.Parse(["--unknown", "value"]));
        Assert.Throws<ArgumentException>(() => KioskLauncherOptions.Parse(
            ["--url", "http://localhost/", "--url", "http://127.0.0.1/"]));
    }

    [Fact]
    public void EdgeLocatorRejectsMissingConfiguredExecutable()
    {
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "msedge.exe");

        Assert.Throws<FileNotFoundException>(() => EdgeExecutableLocator.Resolve(missing));
    }

    [Fact]
    public void ParseAcceptsBrowserPathAndEdgePathAlias()
    {
        var testPath = Path.Combine(Path.GetTempPath(), "browser.exe");

        var opt1 = KioskLauncherOptions.Parse(["--browser-path", testPath]);
        Assert.Equal(testPath, opt1.BrowserPath);
        Assert.Equal(testPath, opt1.EdgePath);

        var opt2 = KioskLauncherOptions.Parse(["--edge-path", testPath]);
        Assert.Equal(testPath, opt2.BrowserPath);
        Assert.Equal(testPath, opt2.EdgePath);
    }

    [Theory]
    [InlineData(@"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", BrowserKind.Edge)]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe", BrowserKind.Chrome)]
    [InlineData(@"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe", BrowserKind.Brave)]
    [InlineData(@"C:\Program Files\Chromium\Application\chrome.exe", BrowserKind.Chromium)]
    [InlineData(@"C:\Program Files\Mozilla Firefox\firefox.exe", BrowserKind.Firefox)]
    [InlineData(@"C:\CustomBrowser\custom_kiosk.exe", BrowserKind.GenericChromium)]
    internal void BrowserLocatorDetectsBrowserKindCorrectly(string path, BrowserKind expectedKind)
    {
        var kind = BrowserExecutableLocator.DetectBrowserKind(path);
        Assert.Equal(expectedKind, kind);
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe\" --profile-directory=Default", "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe")]
    [InlineData("C:\\Firefox\\firefox.exe -os-reinstall", "C:\\Firefox\\firefox.exe")]
    [InlineData("\"C:\\Edge\\msedge.exe\"", "C:\\Edge\\msedge.exe")]
    public void ExtractExecutablePathHandlesQuotesAndArguments(string command, string expected)
    {
        var extracted = BrowserExecutableLocator.ExtractExecutablePath(command);
        Assert.Equal(expected, extracted);
    }

    [Fact]
    public void EnumerateInstalledBrowsersFindsValidBrowsersOnWindows()
    {
        if (OperatingSystem.IsWindows())
        {
            var browsers = BrowserExecutableLocator.EnumerateInstalledBrowsers();
            Assert.NotEmpty(browsers);
            foreach (var b in browsers)
            {
                Assert.False(string.IsNullOrWhiteSpace(b.Name));
                Assert.True(File.Exists(b.ExecutablePath));
            }
        }
    }
}

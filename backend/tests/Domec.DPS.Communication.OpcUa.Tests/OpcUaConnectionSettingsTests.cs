using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Protocols;
using Opc.Ua;

namespace Domec.DPS.Communication.OpcUa.Tests;

/// <summary>
/// ConnectionProfile 安全选项校验单测（无网络，文档 #46：拒绝 None policy）与设置解析。
/// </summary>
public sealed class OpcUaConnectionSettingsTests
{
    private static readonly OpcUaDriverOptions DriverOptions = new()
    {
        PkiRootPath = Path.Combine(Path.GetTempPath(), "dps-opcua-tests-pki"),
    };

    [Fact]
    public void ExplicitNoneSecurityPolicyIsRejectedAsConfigurationError()
    {
        var options = OptionsWithExtra(
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["endpointUrl"] = "opc.tcp://127.0.0.1:4840/",
                ["securityPolicyUri"] = SecurityPolicies.None,
            });

        var exception = Assert.Throws<DeviceIoException>(
            () => OpcUaConnectionSettings.Parse(options, DriverOptions));
        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
        Assert.Contains("安全基线", exception.Message);
    }

    [Fact]
    public void ExplicitNoneSecurityPolicyWithAllowNoneFlagIsAccepted()
    {
        var options = OptionsWithExtra(
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["endpointUrl"] = "opc.tcp://127.0.0.1:4840/",
                ["securityPolicyUri"] = SecurityPolicies.None,
                ["allowNoneSecurityPolicy"] = "true",
            });

        var settings = OpcUaConnectionSettings.Parse(options, DriverOptions);
        Assert.Equal(SecurityPolicies.None, settings.SecurityPolicyUri);
    }

    [Fact]
    public void LegacyWeakPolicyIsRejectedAsConfigurationError()
    {
        var options = OptionsWithExtra(
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["endpointUrl"] = "opc.tcp://127.0.0.1:4840/",
                ["securityPolicyUri"] = SecurityPolicies.Basic256,
            });

        var exception = Assert.Throws<DeviceIoException>(
            () => OpcUaConnectionSettings.Parse(options, DriverOptions));
        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
    }

    [Fact]
    public void AllowedBaselinePolicyIsAccepted()
    {
        var options = OptionsWithExtra(
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["endpointUrl"] = "opc.tcp://127.0.0.1:4840/",
                ["securityPolicyUri"] = SecurityPolicies.Basic256Sha256,
            });

        var settings = OpcUaConnectionSettings.Parse(options, DriverOptions);
        Assert.Equal(SecurityPolicies.Basic256Sha256, settings.SecurityPolicyUri);
    }

    [Fact]
    public void EndpointUrlFallsBackToHostAndPort()
    {
        var settings = OpcUaConnectionSettings.Parse(
            OptionsWithExtra(new Dictionary<string, string?>(StringComparer.Ordinal)),
            DriverOptions);

        Assert.Equal("opc.tcp://plc-line-3.local:4840/", settings.EndpointUrl);
    }

    [Fact]
    public void MissingEndpointAndHostIsConfigurationError()
    {
        var options = new ProtocolConnectionOptions(
            new DeviceId("PLC-01"),
            new ConnectionProfileDescriptor(
                "OpcUa", " ", 4840, new Dictionary<string, string?>(StringComparer.Ordinal)),
            new TimingProfile(null, null, null, null, null, null));

        var exception = Assert.Throws<DeviceIoException>(
            () => OpcUaConnectionSettings.Parse(options, DriverOptions));
        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
    }

    [Fact]
    public void CertificateStoreDefaultsToDriverOptionMarkedSiteConfirmation()
    {
        // TODO_SITE_CONFIRMATION：默认证书目录来自 DriverOptions（未经现场签署仅用于测试）。
        var settings = OpcUaConnectionSettings.Parse(
            OptionsWithExtra(new Dictionary<string, string?>(StringComparer.Ordinal)),
            DriverOptions);

        Assert.Equal(DriverOptions.PkiRootPath, settings.CertificateStorePath);
    }

    [Fact]
    public void CertificateStoreFromExtraOptionsOverridesDefault()
    {
        var options = OptionsWithExtra(
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["certificateStorePath"] = @"C:\Site\dps-opcua-pki",
            });

        var settings = OpcUaConnectionSettings.Parse(options, DriverOptions);
        Assert.Equal(@"C:\Site\dps-opcua-pki", settings.CertificateStorePath);
    }

    [Fact]
    public void TimingProfileDrivesIntervalsWithProtocolDefaults()
    {
        var defaultSettings = OpcUaConnectionSettings.Parse(
            OptionsWithExtra(new Dictionary<string, string?>(StringComparer.Ordinal)),
            DriverOptions);
        Assert.Equal(OpcUaConnectionSettings.DefaultPublishingIntervalMs, defaultSettings.PublishingIntervalMs);
        Assert.Equal(OpcUaConnectionSettings.DefaultPublishingIntervalMs, defaultSettings.SamplingIntervalMs);

        var timed = OpcUaConnectionSettings.Parse(
            new ProtocolConnectionOptions(
                new DeviceId("PLC-01"),
                new ConnectionProfileDescriptor(
                    "OpcUa", "127.0.0.1", 4840, new Dictionary<string, string?>(StringComparer.Ordinal)),
                new TimingProfile(
                    SamplingIntervalMs: 20,
                    PublishingIntervalMs: 100,
                    PollIntervalMs: null,
                    RequestTimeoutMs: 2_000,
                    ReconnectMinMs: null,
                    ReconnectMaxMs: null)),
            DriverOptions);

        Assert.Equal(100, timed.PublishingIntervalMs);
        Assert.Equal(20, timed.SamplingIntervalMs);
        Assert.Equal(2_000, timed.RequestTimeoutMs);
    }

    private static ProtocolConnectionOptions OptionsWithExtra(IReadOnlyDictionary<string, string?> extra) => new(
        new DeviceId("PLC-01"),
        new ConnectionProfileDescriptor("OpcUa", "plc-line-3.local", 4840, extra),
        new TimingProfile(null, null, null, null, null, null));
}

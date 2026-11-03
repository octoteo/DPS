using System.Text;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.OpcUa.Security;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Domain.Devices;
using Opc.Ua;

namespace Domec.DPS.Communication.OpcUa.Tests;

/// <summary>
/// OPC UA 用户身份凭据工厂与安全解耦配置测试（高扩展架构验证与凭证引用安全门禁）。
/// </summary>
public sealed class OpcUaUserIdentityFactoryTests
{
    private readonly DefaultOpcUaUserIdentityFactory _factory = new();
    private readonly EndpointDescription _dummyEndpoint = new()
    {
        EndpointUrl = "opc.tcp://127.0.0.1:4840/",
        SecurityMode = MessageSecurityMode.None,
        SecurityPolicyUri = SecurityPolicies.None,
    };

    [Fact]
    public void CreateIdentity_Anonymous_ReturnsValidAnonymousIdentity()
    {
        var identity = _factory.CreateIdentity(OpcUaAuthenticationProfile.Anonymous, _dummyEndpoint);

        Assert.NotNull(identity);
        Assert.Equal(UserTokenType.Anonymous, identity.TokenType);
    }

    [Fact]
    public void CreateIdentity_UserNamePassword_WithValidSecretRef_ReturnsConfiguredIdentityToken()
    {
        const string envVar = "TEST_DPS_OPC_PASSWORD";
        Environment.SetEnvironmentVariable(envVar, "SecurePassword123!");
        try
        {
            var profile = new OpcUaAuthenticationProfile(
                OpcUaAuthenticationType.UserNamePassword,
                UserName: "dps_operator",
                PasswordSecretRef: $"ENV:{envVar}");

            var identity = _factory.CreateIdentity(profile, _dummyEndpoint);

            Assert.NotNull(identity);
            Assert.Equal(UserTokenType.UserName, identity.TokenType);
            var token = Assert.IsType<UserNameIdentityToken>(identity.GetIdentityToken());
            Assert.Equal("dps_operator", token.UserName);
            Assert.Equal(Encoding.UTF8.GetBytes("SecurePassword123!"), token.DecryptedPassword);
        }
        finally
        {
            Environment.SetEnvironmentVariable(envVar, null);
        }
    }

    [Fact]
    public void CreateIdentity_UserNamePassword_MissingOrUnresolvableSecretRef_ThrowsConfigurationError()
    {
        var missingProfile = new OpcUaAuthenticationProfile(
            OpcUaAuthenticationType.UserNamePassword,
            UserName: "dps_operator",
            PasswordSecretRef: null);

        var ex1 = Assert.Throws<DeviceIoException>(() => _factory.CreateIdentity(missingProfile, _dummyEndpoint));
        Assert.Equal(DeviceIoFaultKind.ConfigurationError, ex1.FaultKind);

        var unresolvableProfile = new OpcUaAuthenticationProfile(
            OpcUaAuthenticationType.UserNamePassword,
            UserName: "dps_operator",
            PasswordSecretRef: "ENV:NON_EXISTENT_SECRET_9999");

        var ex2 = Assert.Throws<DeviceIoException>(() => _factory.CreateIdentity(unresolvableProfile, _dummyEndpoint));
        Assert.Equal(DeviceIoFaultKind.ConfigurationError, ex2.FaultKind);
    }

    [Fact]
    public void Parse_ConnectionSettings_RejectsPlaintextPassword()
    {
        var driverOptions = new OpcUaDriverOptions { PkiRootPath = "test/pki" };

        var plaintextOptions = CreateOptions(new Dictionary<string, string?>
        {
            ["authentication"] = "UserNamePassword",
            ["userName"] = "admin",
            ["password"] = "PlaintextSecret!",
        });

        var ex = Assert.Throws<DeviceIoException>(() => OpcUaConnectionSettings.Parse(plaintextOptions, driverOptions));
        Assert.Equal(DeviceIoFaultKind.ConfigurationError, ex.FaultKind);
        Assert.Contains("严禁存储明文密码", ex.Message);
    }

    [Fact]
    public void Parse_ConnectionSettings_ResolvesAuthenticationProfilesWithSecretRef()
    {
        var driverOptions = new OpcUaDriverOptions { PkiRootPath = "test/pki" };

        // 1. 默认缺省为 Anonymous
        var defaultOptions = CreateOptions(new Dictionary<string, string?>());
        var defaultSettings = OpcUaConnectionSettings.Parse(defaultOptions, driverOptions);
        Assert.Equal(OpcUaAuthenticationType.Anonymous, defaultSettings.Authentication.AuthType);

        // 2. 显式配置 UserNamePassword 并传入 passwordSecretRef
        var userOptions = CreateOptions(new Dictionary<string, string?>
        {
            ["authentication"] = "UserNamePassword",
            ["userName"] = "admin",
            ["passwordSecretRef"] = "ENV:PLC_SECRET_KEY",
        });
        var userSettings = OpcUaConnectionSettings.Parse(userOptions, driverOptions);
        Assert.Equal(OpcUaAuthenticationType.UserNamePassword, userSettings.Authentication.AuthType);
        Assert.Equal("admin", userSettings.Authentication.UserName);
        Assert.Equal("ENV:PLC_SECRET_KEY", userSettings.Authentication.PasswordSecretRef);
    }

    [Fact]
    public void Parse_ConnectionSettings_RejectsUnknownAuthenticationType()
    {
        var driverOptions = new OpcUaDriverOptions { PkiRootPath = "test/pki" };
        var invalidOptions = CreateOptions(new Dictionary<string, string?>
        {
            ["authentication"] = "KerberosV5",
        });

        var ex = Assert.Throws<DeviceIoException>(() => OpcUaConnectionSettings.Parse(invalidOptions, driverOptions));
        Assert.Equal(DeviceIoFaultKind.ConfigurationError, ex.FaultKind);
        Assert.Contains("未知的 OPC UA 认证类型", ex.Message);
    }

    private static ProtocolConnectionOptions CreateOptions(Dictionary<string, string?> extra) =>
        new(
            new DeviceId("DEV-TEST"),
            new ConnectionProfileDescriptor("OpcUa", "127.0.0.1", 4840, extra),
            new TimingProfile(null, null, null, null, null, null));
}

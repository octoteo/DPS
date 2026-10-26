using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Application.Devices;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.Devices;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Tests.E2E.Infrastructure;

namespace Domec.DPS.Tests.E2E.Tier1_FeatureCoverage;

/// <summary>
/// 设备台账生效激活（Device.LedgerActivate）端到端集成测试：
/// 1. 验证探测超时场景下，明确透传未就绪的设备清单；
/// 2. 验证与 EdgeLink 虚拟仿真服务握手就绪后，四阶段激活全流程完成并刷新 activeRevision。
/// </summary>
public sealed class DeviceLedgerActivationE2ETests : IClassFixture<E2ETestFixture>
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly E2ETestFixture _fixture;

    public DeviceLedgerActivationE2ETests(E2ETestFixture fixture)
    {
        _fixture = fixture;
    }

    private static JsonElement CreateRobotBindingProfileElement()
    {
        var points = PalletizerRobotProfile.DefaultOpcUaNodeIds.ToDictionary(
            kv => kv.Key,
            kv => new PointBindingEntry("Point", kv.Value, null, null, null, null, null));
        var profile = new BindingProfile(
            "PalletizerRobot.V1.OpcUa",
            "OpcUa",
            points,
            new Dictionary<string, OperationBindingEntry>());
        return JsonSerializer.SerializeToElement(profile);
    }

    [Fact]
    [Trait("Category", "Tier1")]
    [Trait("Feature", "DeviceActivation")]
    public async Task T1_DeviceActivation_ProbeTimeout_ExplicitlyReportsUnreadyDeviceIds()
    {
        // 1. 获取现有 ROBOT-01 的时序配置模板
        var getRes = await _fixture.GetApiRawAsync("/api/v1/devices?keyword=ROBOT-01");
        Assert.Equal(HttpStatusCode.OK, getRes.StatusCode);
        var pageJson = await getRes.Content.ReadAsStringAsync();
        var page = JsonSerializer.Deserialize<DeviceLedgerPageResponse>(pageJson, JsonOptions);
        Assert.NotNull(page);
        var robot = Assert.Single(page.Items);

        // 2. 保存一个指向故意未开启端口（48498）的离线测试设备草稿
        const string offlineDeviceId = "ROBOT-OFFLINE-TEST";
        var connJson = JsonSerializer.SerializeToElement(new
        {
            host = "127.0.0.1",
            port = 48498,
            extraOptions = new
            {
                endpointUrl = "opc.tcp://127.0.0.1:48498/Server",
                keepAliveIntervalMs = "500",
                reconnectPeriodMs = "500"
            }
        });
        var bindingElement = CreateRobotBindingProfileElement();
        using var timingDoc = JsonDocument.Parse(robot.TimingProfile);

        var savePayload = new DeviceLedgerSaveIntent(
            DeviceId: offlineDeviceId,
            Name: "离线测试机器人",
            DeviceType: "Robot",
            DeviceProfile: "PalletizerRobot.V1",
            Protocol: "OpcUa",
            ConnectionProfile: connJson,
            BindingProfile: bindingElement,
            TimingProfile: timingDoc.RootElement.Clone(),
            Enabled: true,
            Criticality: "Critical");

        var saveCommandRes = await _fixture.SubmitCommandRawAsync(
            "Device.LedgerSave",
            savePayload,
            expectedVersion: null);
        Assert.Equal(HttpStatusCode.Accepted, saveCommandRes.StatusCode);
        var saveAccepted = await saveCommandRes.Content.ReadFromJsonAsync<CommandAcceptedResponse>();
        Assert.NotNull(saveAccepted);
        var saveTerminal = await _fixture.WaitForCommandTerminalAsync(saveAccepted.CommandId);
        Assert.True(saveTerminal.State == CommandState.Completed, $"Save failed: {saveTerminal.FailureCode}: {saveTerminal.FailureDetail}");

        // 3. 提交 Device.LedgerActivate 尝试激活离线设备
        var activatePayload = new DeviceLedgerActivateIntent(offlineDeviceId);
        var activateCommandRes = await _fixture.SubmitCommandRawAsync(
            "Device.LedgerActivate",
            activatePayload,
            expectedVersion: 1); // 初始草稿版本为 1
        var conflictText = await activateCommandRes.Content.ReadAsStringAsync();
        Assert.True(activateCommandRes.StatusCode == HttpStatusCode.Accepted, $"Activate returned {activateCommandRes.StatusCode}: {conflictText}");
        var activateAccepted = await activateCommandRes.Content.ReadFromJsonAsync<CommandAcceptedResponse>();
        Assert.NotNull(activateAccepted);

        // 4. 等待激活命令收敛（因包含整图设备沙箱探测超时，需等待超过探测超时窗口）
        var activateTerminal = await _fixture.WaitForCommandTerminalAsync(activateAccepted.CommandId, maxWaitMs: 35000);

        // 5. 严格断言：必须失败，且错误详情必须明确披露未就绪设备 ID
        Assert.Equal(CommandState.Failed, activateTerminal.State);
        Assert.Equal("CandidateRuntimeProbeTimeout", activateTerminal.FailureCode);
        Assert.NotNull(activateTerminal.FailureDetail);
        Assert.Contains("未就绪设备", activateTerminal.FailureDetail);
        Assert.Contains(offlineDeviceId, activateTerminal.FailureDetail);
    }

    [Fact]
    [Trait("Category", "Tier1")]
    [Trait("Feature", "DeviceActivation")]
    public async Task T1_DeviceActivation_EdgeLinkLiveProbe_Succeeds()
    {
        // 1. 获取现有 ROBOT-01 的时序配置模板
        var getRes = await _fixture.GetApiRawAsync("/api/v1/devices?keyword=ROBOT-01");
        Assert.Equal(HttpStatusCode.OK, getRes.StatusCode);
        var pageJson = await getRes.Content.ReadAsStringAsync();
        var page = JsonSerializer.Deserialize<DeviceLedgerPageResponse>(pageJson, JsonOptions);
        Assert.NotNull(page);
        var robot = Assert.Single(page.Items);

        // 2. 保存一个指向 EdgeLink 运行中的虚拟 OPC UA 设备（48410）
        const string liveDeviceId = "ROBOT-LIVE-EDGELINK";
        var connJson = JsonSerializer.SerializeToElement(new
        {
            host = "127.0.0.1",
            port = 48410,
            extraOptions = new
            {
                endpointUrl = "opc.tcp://127.0.0.1:48410/EdgeLinkServer",
                keepAliveIntervalMs = "500",
                reconnectPeriodMs = "500"
            }
        });
        var bindingElement = CreateRobotBindingProfileElement();
        using var timingDoc = JsonDocument.Parse(robot.TimingProfile);

        var savePayload = new DeviceLedgerSaveIntent(
            DeviceId: liveDeviceId,
            Name: "EdgeLink在线虚拟机器人",
            DeviceType: "Robot",
            DeviceProfile: "PalletizerRobot.V1",
            Protocol: "OpcUa",
            ConnectionProfile: connJson,
            BindingProfile: bindingElement,
            TimingProfile: timingDoc.RootElement.Clone(),
            Enabled: true,
            Criticality: "Critical");

        var saveCommandRes = await _fixture.SubmitCommandRawAsync(
            "Device.LedgerSave",
            savePayload,
            expectedVersion: null);
        Assert.Equal(HttpStatusCode.Accepted, saveCommandRes.StatusCode);
        var saveAccepted = await saveCommandRes.Content.ReadFromJsonAsync<CommandAcceptedResponse>();
        Assert.NotNull(saveAccepted);
        var saveTerminal = await _fixture.WaitForCommandTerminalAsync(saveAccepted.CommandId);
        Assert.True(saveTerminal.State == CommandState.Completed, $"Save failed: {saveTerminal.FailureCode}: {saveTerminal.FailureDetail}");

        // 3. 提交 Device.LedgerActivate 触发四阶段激活协议
        var activatePayload = new DeviceLedgerActivateIntent(liveDeviceId);
        var activateCommandRes = await _fixture.SubmitCommandRawAsync(
            "Device.LedgerActivate",
            activatePayload,
            expectedVersion: 1);
        var conflictText = await activateCommandRes.Content.ReadAsStringAsync();
        Assert.True(activateCommandRes.StatusCode == HttpStatusCode.Accepted, $"Activate returned {activateCommandRes.StatusCode}: {conflictText}");
        var activateAccepted = await activateCommandRes.Content.ReadFromJsonAsync<CommandAcceptedResponse>();
        Assert.NotNull(activateAccepted);

        // 4. 等待激活命令完成
        var activateTerminal = await _fixture.WaitForCommandTerminalAsync(activateAccepted.CommandId, maxWaitMs: 35000);
        Assert.True(activateTerminal.State == CommandState.Completed, $"Activation failed: {activateTerminal.FailureCode}: {activateTerminal.FailureDetail}");

        // 5. 校验台账激活状态已刷新
        var getLiveRes = await _fixture.GetApiRawAsync($"/api/v1/devices?keyword={liveDeviceId}");
        Assert.Equal(HttpStatusCode.OK, getLiveRes.StatusCode);
        var livePage = JsonSerializer.Deserialize<DeviceLedgerPageResponse>(await getLiveRes.Content.ReadAsStringAsync(), JsonOptions);
        Assert.NotNull(livePage);
        var liveItem = Assert.Single(livePage.Items);
        Assert.Equal(2, liveItem.ActiveRevision);
        Assert.Equal("None", liveItem.ActivationPhase);

        // 6. 等待并验证诊断接口已反映生效激活后的健康就绪状态
        DeviceDiagnosticsResponse? diag = null;
        for (var i = 0; i < 25; i++)
        {
            var diagRes = await _fixture.GetApiRawAsync($"/api/v1/devices/{liveDeviceId}/diagnostics");
            Assert.Equal(HttpStatusCode.OK, diagRes.StatusCode);
            diag = JsonSerializer.Deserialize<DeviceDiagnosticsResponse>(await diagRes.Content.ReadAsStringAsync(), JsonOptions);
            if (diag is not null && (diag.Connected || diag.RuntimeState == "Ready"))
            {
                break;
            }
            await Task.Delay(200);
        }

        Assert.NotNull(diag);
        Assert.Equal(2, diag.ActiveRevision);
        Assert.True(diag.Connected, $"Device state after activation was expected to be Ready/Connected, but was {diag.RuntimeState} (Quality={diag.Quality})");
    }
}

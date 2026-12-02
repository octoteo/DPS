using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Devices;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Bindings;
using Domec.DPS.Communication.Runtime.Catalog;
using Domec.DPS.Communication.Runtime.Ledger;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Application.Dicts;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Runtime.Commands;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Domec.DPS.Runtime.Tests;

/// <summary>
/// 设备台账四阶段确定性激活协议与故障注入矩阵测试（spec §2.2 / §2.3 / §4.2）：
/// 覆盖四阶段状态机、切换门禁、崩溃恢复分流、地址占位符/一致性门禁与 Modbus 生产阻断。
/// </summary>
public sealed class DeviceLedgerDeterministicActivationTests
{
    private readonly FakeDeviceLedgerRepository _repository = new();
    private readonly FakeCatalogReloader _reloader = new();
    private readonly FakeDictStore _dictStore = new();
    private readonly DeviceCatalog _catalog;
    private readonly DeviceLedgerActivateCommandExecutor _activateExecutor;
    private readonly DeviceLedgerSaveCommandExecutor _saveExecutor;

    public DeviceLedgerDeterministicActivationTests()
    {
        var drivers = new ProtocolDriverRegistry([
            new StubDriver("OpcUa"),
            new StubDriver("ModbusTcp"),
            new StubDriver("CustomTcp")
        ]);
        var compiler = new BindingCompiler(drivers);
        var profiles = new InMemoryCommunicationProfileSource();
        _catalog = DeviceCatalog.Empty(compiler, profiles);
        _activateExecutor = new DeviceLedgerActivateCommandExecutor(
            _repository,
            _catalog,
            _reloader,
            NullLogger<DeviceLedgerActivateCommandExecutor>.Instance);
        _saveExecutor = new DeviceLedgerSaveCommandExecutor(
            _repository,
            _dictStore,
            TimeProvider.System);
    }

    [Fact]
    public async Task Scenario1_NormalActivation_TransitionsThroughAllPhasesCleanly()
    {
        // 准备草稿
        var draft = CreateValidDraft("ROBOT-01");
        await _repository.SaveDraftAsync(draft, null, CancellationToken.None);

        var command = CreateActivateCommand("ROBOT-01", expectedVersion: 1);
        var result = await _activateExecutor.ExecuteAsync(command, CancellationToken.None);

        Assert.True(result.FinalState == ProductionCommandStatus.Completed, $"{result.FailureCode}: {result.FailureDetail}");
        var saved = await _repository.FindAsync("ROBOT-01", CancellationToken.None);
        Assert.NotNull(saved);
        Assert.Equal(2, saved.ActiveRevision);
        Assert.Equal("None", saved.ActivationPhase);
        Assert.Null(saved.StagedRevision);
        Assert.False(_reloader.IsOperationSuspended("ROBOT-01"));
        Assert.Equal(1, _reloader.PrepareCandidateCalls);
        Assert.Equal(1, _reloader.ApplyAndPublishCalls);
    }

    [Fact]
    public async Task Scenario2_CandidateProbeFailed_AbortsWithoutDecidingCommit()
    {
        var draft = CreateValidDraft("ROBOT-01");
        await _repository.SaveDraftAsync(draft, null, CancellationToken.None);

        _reloader.PrepareCandidateResult = CatalogReloadResult.Failed(
            new CandidateActivationIdentity("ROBOT-01", "act-1", 2, "sha"),
            "ProbeTimeout");

        var command = CreateActivateCommand("ROBOT-01", expectedVersion: 1);
        var result = await _activateExecutor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("ProbeTimeout", result.FailureCode);

        var saved = await _repository.FindAsync("ROBOT-01", CancellationToken.None);
        Assert.NotNull(saved);
        Assert.Null(saved.ActiveRevision);
        Assert.Equal("None", saved.ActivationPhase);
        Assert.False(_reloader.IsOperationSuspended("ROBOT-01"));
        Assert.Equal(0, _reloader.ApplyAndPublishCalls);
    }

    [Fact]
    public async Task Scenario3_OperationGate_SuspendsDuringSwitch()
    {
        var draft = CreateValidDraft("ROBOT-01");
        await _repository.SaveDraftAsync(draft, null, CancellationToken.None);

        _reloader.OnApplyAndPublish = () =>
        {
            // 切换发布期间门禁必须处于挂起态
            Assert.True(_reloader.IsOperationSuspended("ROBOT-01"));
        };

        var command = CreateActivateCommand("ROBOT-01", expectedVersion: 1);
        var result = await _activateExecutor.ExecuteAsync(command, CancellationToken.None);

        Assert.True(result.FinalState == ProductionCommandStatus.Completed, $"{result.FailureCode}: {result.FailureDetail}");
        Assert.False(_reloader.IsOperationSuspended("ROBOT-01"));
    }

    [Fact]
    public async Task Scenario4_ProductionModbusActivation_IsAllowedWithoutTbcBlock()
    {
        ushort address = 100;
        var points = ConveyorProfile.Descriptor.Points.ToDictionary(
            p => p.Key,
            p =>
            {
                var dataType = p.Type == typeof(float) ? "Float32"
                    : p.Type == typeof(string) ? "String"
                    : p.Type == typeof(short) ? "Int16"
                    : "Bool";
                ushort? regCount = p.Type == typeof(string) ? (ushort)16 : null;
                return PointBindingEntry.Modbus(ModbusArea.HoldingRegister, address++, dataType, registerCount: regCount);
            });
        var operations = ConveyorProfile.Descriptor.Operations.ToDictionary(
            o => o.Key,
            _ => OperationBindingEntry.ModbusWriteSequence([address++]));
        var modbusBindingJson = JsonSerializer.Serialize(new BindingProfile(
            "Conveyor.V1.ModbusTcp",
            "ModbusTcp",
            points,
            operations));

        var draft = CreateValidDraft("PLC-01") with
        {
            Protocol = "ModbusTcp",
            BindingProfileJson = modbusBindingJson,
            ConnectionProfileJson = "{\"host\":\"192.168.1.100\",\"port\":502}"
        };
        await _repository.SaveDraftAsync(draft, null, CancellationToken.None);

        var command = CreateActivateCommand("PLC-01", expectedVersion: 1);
        var result = await _activateExecutor.ExecuteAsync(command, CancellationToken.None);

        Assert.True(result.FinalState == ProductionCommandStatus.Completed, $"{result.FailureCode}: {result.FailureDetail}");
    }

    [Fact]
    public async Task Scenario5_PlaceholderHost_RejectedWhenEnabledOrActivating()
    {
        var draftWithPlaceholder = CreateValidDraft("ROBOT-01") with
        {
            ConnectionProfileJson = "{\"host\":\"TODO_SITE_CONFIRMATION\",\"port\":4840}"
        };
        await _repository.SaveDraftAsync(draftWithPlaceholder, null, CancellationToken.None);

        var command = CreateActivateCommand("ROBOT-01", expectedVersion: 1);
        var result = await _activateExecutor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("DeviceEndpointNotConfigured", result.FailureCode);
    }

    [Fact]
    public async Task Scenario6_OpcUaEndpointMismatch_Rejected()
    {
        var connection = new ConnectionProfileDescriptor(
            "OpcUa",
            "192.168.1.10",
            4840,
            ExtraOptions: new Dictionary<string, string?>
            {
                ["endpointUrl"] = "opc.tcp://192.168.1.99:4840/" // Host 不一致！
            });

        Assert.Throws<DomainRuleException>(() =>
            DeviceLedgerCommandHelpers.ValidateEffectiveEndpoint("OpcUa", connection, requireSiteConfirmed: false));
    }

    [Fact]
    public async Task Scenario7_RecoveryService_RecoversPreviousOnPreparedPhase()
    {
        var draft = CreateValidDraft("ROBOT-01") with
        {
            Revision = 1,
            ActiveRevision = 1,
            StagedRevision = 2,
            StagedActivationId = "act-crash-1",
            ActivationPhase = "Prepared"
        };
        await _repository.SaveDraftAsync(draft, null, CancellationToken.None);

        var recoveryService = new DeviceActivationRecoveryService(
            _repository,
            _reloader,
            NullLogger<DeviceActivationRecoveryService>.Instance);

        await recoveryService.StartAsync(CancellationToken.None);

        var saved = await _repository.FindAsync("ROBOT-01", CancellationToken.None);
        Assert.NotNull(saved);
        Assert.Equal(1, saved.ActiveRevision); // 恢复旧配置
        Assert.Equal("None", saved.ActivationPhase); // 清理阶段
        Assert.False(_reloader.IsOperationSuspended("ROBOT-01"));
        Assert.Equal(1, _reloader.AbortCandidateCalls);
    }

    [Fact]
    public async Task Scenario8_RecoveryService_RecoversCandidateOnCommitDecidedPhase()
    {
        var draft = CreateValidDraft("ROBOT-01") with
        {
            Revision = 1,
            ActiveRevision = 2,
            StagedRevision = 2,
            StagedActivationId = "act-crash-2",
            ActivationPhase = "CommitDecided"
        };
        await _repository.SaveDraftAsync(draft, null, CancellationToken.None);

        var recoveryService = new DeviceActivationRecoveryService(
            _repository,
            _reloader,
            NullLogger<DeviceActivationRecoveryService>.Instance);

        await recoveryService.StartAsync(CancellationToken.None);

        var saved = await _repository.FindAsync("ROBOT-01", CancellationToken.None);
        Assert.NotNull(saved);
        Assert.Equal(2, saved.ActiveRevision); // 确认新配置
        Assert.Equal("None", saved.ActivationPhase); // 完成确认
        Assert.False(_reloader.IsOperationSuspended("ROBOT-01"));
        Assert.Equal(1, _reloader.ApplyAndPublishCalls);
    }

    [Fact]
    public async Task Scenario9_ActivationInProgress_RejectsConcurrentActivation()
    {
        var draft = CreateValidDraft("ROBOT-01") with
        {
            ActivationPhase = "CommitDecided"
        };
        await _repository.SaveDraftAsync(draft, null, CancellationToken.None);

        var command = CreateActivateCommand("ROBOT-01", expectedVersion: 1);
        var result = await _activateExecutor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("DeviceActivationInProgress", result.FailureCode);
    }

    [Fact]
    public async Task Scenario10_CommitDecisionDatabaseFailure_AbortsCandidateAndPreparedPhaseCleanly()
    {
        var draft = CreateValidDraft("ROBOT-01");
        await _repository.SaveDraftAsync(draft, null, CancellationToken.None);

        _repository.FailCommitDecision = true;

        var command = CreateActivateCommand("ROBOT-01", expectedVersion: 1);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _activateExecutor.ExecuteAsync(command, CancellationToken.None).AsTask());

        var saved = await _repository.FindAsync("ROBOT-01", CancellationToken.None);
        Assert.NotNull(saved);
        Assert.Null(saved.ActiveRevision);
        Assert.Equal("None", saved.ActivationPhase);
        Assert.Null(saved.StagedRevision);
        Assert.Equal(1, _reloader.AbortCandidateCalls);
        Assert.False(_reloader.IsOperationSuspended("ROBOT-01"));
    }

    [Fact]
    public async Task Scenario11_SaveDraft_UpdatesDraftWithoutAffectingActiveRevisionOrRuntimeGraph()
    {
        // 初始草稿已激活
        var initial = CreateValidDraft("ROBOT-01") with
        {
            Revision = 1,
            ActiveRevision = 1,
            ActivationPhase = "None"
        };
        await _repository.SaveDraftAsync(initial, null, CancellationToken.None);

        // 修改草稿
        using var connDoc = JsonDocument.Parse(initial.ConnectionProfileJson);
        using var bindDoc = JsonDocument.Parse(initial.BindingProfileJson);
        var updatedDraftPayload = JsonSerializer.Serialize(new
        {
            deviceId = "ROBOT-01",
            name = "ROBOT-01-Renamed",
            deviceType = "Robot",
            deviceProfile = "Conveyor.V1",
            protocol = "OpcUa",
            connectionProfile = connDoc.RootElement,
            bindingProfile = bindDoc.RootElement,
            timingProfile = (object?)null,
            enabled = true,
            criticality = "Normal"
        });

        var saveCommand = ProductionCommand.Create(
            Guid.NewGuid(),
            CommandTypes.DeviceLedgerSave,
            updatedDraftPayload,
            "hash-test",
            "engineer",
            "corr-1",
            "Update draft without activating",
            expectedVersion: 1,
            DateTimeOffset.UtcNow);

        var saveResult = await _saveExecutor.ExecuteAsync(saveCommand, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, saveResult.FinalState);

        var current = await _repository.FindAsync("ROBOT-01", CancellationToken.None);
        Assert.NotNull(current);
        Assert.Equal(2, current.Revision); // 草稿版本自增
        Assert.Equal(1, current.ActiveRevision); // 活动版本不受影响！
        Assert.Equal("ROBOT-01-Renamed", current.Name);
        Assert.Equal("None", current.ActivationPhase);
        Assert.Equal(0, _reloader.ApplyAndPublishCalls); // 运行时未发布新图
    }

    private static DeviceLedgerDraft CreateValidDraft(string deviceId) => new(
        deviceId,
        $"设备 {deviceId}",
        "Conveyor",
        "Conveyor.V1",
        "OpcUa",
        ConnectionProfileJson: "{\"host\":\"192.168.1.10\",\"port\":4840,\"extraOptions\":{\"endpointUrl\":\"opc.tcp://192.168.1.10:4840/\"}}",
        BindingProfileJson: BuildConveyorOpcUaBindingJson(),
        TimingProfileJson: null,
        Enabled: true,
        Criticality: "Normal",
        Revision: 1,
        ActiveRevision: null,
        ConfigurationSha256: null,
        CreatedAtUtc: DateTimeOffset.UtcNow,
        UpdatedAtUtc: DateTimeOffset.UtcNow);

    private static string BuildConveyorOpcUaBindingJson()
    {
        var points = ConveyorProfile.Descriptor.Points.ToDictionary(
            p => p.Key,
            p => new { kind = "Point", nodeId = $"ns=2;s={p.Key}" });
        var operations = ConveyorProfile.Descriptor.Operations.ToDictionary(
            o => o.Key,
            o => new { kind = "Operation", nodeId = $"ns=2;s={o.Key}" });
        return JsonSerializer.Serialize(new
        {
            profileId = "Conveyor.V1.OpcUa",
            protocol = "OpcUa",
            points,
            operations
        });
    }

    private sealed class StubDriver(string protocolId) : IProtocolDriver
    {
        public string ProtocolId => protocolId;
        public ProtocolCapabilities Capabilities => ProtocolCapabilities.Read | ProtocolCapabilities.Write | ProtocolCapabilities.Observe | ProtocolCapabilities.Invoke;
        public CompiledDeviceBindings Compile(BindingProfile profile, DeviceProfileDescriptor deviceProfile) =>
            new(new DeviceId("<stub>"), protocolId, deviceProfile.ProfileId,
                profile.Points.ToDictionary(p => p.Key, p => new CompiledPointBinding(p.Key, deviceProfile.Points.First(dp => dp.Key == p.Key), p.Value, new object())),
                profile.Operations.ToDictionary(o => o.Key, o => new CompiledOperationBinding(o.Key, deviceProfile.Operations.First(do_ => do_.Key == o.Key), o.Value, new object())));
        public ValueTask<IProtocolConnection> ConnectAsync(ProtocolConnectionOptions options, CancellationToken cancellationToken) =>
            throw new NotImplementedException();
    }

    private static ProductionCommand CreateActivateCommand(string deviceId, int expectedVersion) =>
        ProductionCommand.Create(
            Guid.NewGuid(),
            CommandTypes.DeviceLedgerActivate,
            JsonSerializer.Serialize(new { deviceId }),
            "hash-test",
            "test-engineer",
            "test-corr",
            "Test activation",
            expectedVersion,
            DateTimeOffset.UtcNow);

    private sealed class FakeDeviceLedgerRepository : IDeviceLedgerRepository
    {
        private readonly Dictionary<string, DeviceLedgerDraft> _devices = new(StringComparer.OrdinalIgnoreCase);

        public ValueTask<DeviceLedgerPage> ReadPageAsync(DeviceLedgerQuery query, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new DeviceLedgerPage(_devices.Values.ToList(), 1, 50, _devices.Count));

        public ValueTask<DeviceLedgerDraft?> FindAsync(string deviceId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(_devices.GetValueOrDefault(deviceId));

        public ValueTask SaveDraftAsync(DeviceLedgerDraft draft, long? expectedVersion, CancellationToken cancellationToken)
        {
            _devices[draft.DeviceId] = draft;
            return ValueTask.CompletedTask;
        }

        public ValueTask StageCandidateAsync(CandidateActivationIdentity identity, long expectedVersion, IReadOnlyList<DeviceConfigAsset> assets, CancellationToken cancellationToken)
        {
            if (_devices.TryGetValue(identity.DeviceId, out var draft))
            {
                _devices[identity.DeviceId] = draft with
                {
                    StagedRevision = identity.CandidateRevision,
                    StagedActivationId = identity.ActivationId,
                    StagedSha256 = identity.ConfigurationSha256,
                    ActivationPhase = "Prepared"
                };
            }
            return ValueTask.CompletedTask;
        }

        public bool FailCommitDecision { get; set; }

        public ValueTask CommitDecisionAsync(CandidateActivationIdentity identity, CancellationToken cancellationToken)
        {
            if (FailCommitDecision)
            {
                throw new InvalidOperationException("Simulated database failure during commit decision.");
            }

            if (_devices.TryGetValue(identity.DeviceId, out var draft))
            {
                _devices[identity.DeviceId] = draft with
                {
                    ActiveRevision = identity.CandidateRevision,
                    ConfigurationSha256 = identity.ConfigurationSha256,
                    ActivationPhase = "CommitDecided"
                };
            }
            return ValueTask.CompletedTask;
        }

        public ValueTask ConfirmCommitAsync(CandidateActivationIdentity identity, CancellationToken cancellationToken)
        {
            if (_devices.TryGetValue(identity.DeviceId, out var draft))
            {
                _devices[identity.DeviceId] = draft with
                {
                    StagedRevision = null,
                    StagedActivationId = null,
                    StagedSha256 = null,
                    ActivationPhase = "None"
                };
            }
            return ValueTask.CompletedTask;
        }

        public ValueTask AbortPreparedAsync(string deviceId, string activationId, CancellationToken cancellationToken)
        {
            if (_devices.TryGetValue(deviceId, out var draft))
            {
                _devices[deviceId] = draft with
                {
                    StagedRevision = null,
                    StagedActivationId = null,
                    StagedSha256 = null,
                    ActivationPhase = "None"
                };
            }
            return ValueTask.CompletedTask;
        }

        public ValueTask<IReadOnlyList<DeviceLedgerDraft>> GetPendingActivationsAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<DeviceLedgerDraft>>(
                _devices.Values.Where(d => !string.Equals(d.ActivationPhase, "None", StringComparison.OrdinalIgnoreCase)).ToList());

        public ValueTask ActivateAsync(string deviceId, long expectedVersion, string configurationSha256, IReadOnlyList<DeviceConfigAsset> activationAssets, CancellationToken cancellationToken) =>
            throw new NotImplementedException();

        public ValueTask<int?> GetActiveRevisionAsync(string deviceId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(_devices.GetValueOrDefault(deviceId)?.ActiveRevision);

        public ValueTask DiscardDraftAsync(string deviceId, CancellationToken cancellationToken)
        {
            if (_devices.TryGetValue(deviceId, out var draft))
            {
                if (draft.ActiveRevision.HasValue)
                {
                    _devices[deviceId] = draft with
                    {
                        Revision = draft.ActiveRevision.Value,
                        StagedRevision = null,
                        StagedActivationId = null,
                        StagedSha256 = null,
                        ActivationPhase = "None"
                    };
                }
            }
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeCatalogReloader : IDeviceCatalogReloader
    {
        private readonly HashSet<string> _suspended = new(StringComparer.OrdinalIgnoreCase);

        public CatalogReloadResult? PrepareCandidateResult { get; set; }
        public int PrepareCandidateCalls { get; private set; }
        public int ApplyAndPublishCalls { get; private set; }
        public int AbortCandidateCalls { get; private set; }
        public Action? OnApplyAndPublish { get; set; }

        public Task<CatalogReloadResult> PrepareCandidateAsync(CandidateActivationIdentity identity, CancellationToken cancellationToken)
        {
            PrepareCandidateCalls++;
            return Task.FromResult(PrepareCandidateResult ?? CatalogReloadResult.Success(identity));
        }

        public Task SuspendOperationsAsync(string deviceId, CancellationToken cancellationToken)
        {
            _suspended.Add(deviceId);
            return Task.CompletedTask;
        }

        public Task<CatalogReloadResult> ApplyAndPublishAsync(CandidateActivationIdentity identity, CancellationToken cancellationToken)
        {
            ApplyAndPublishCalls++;
            OnApplyAndPublish?.Invoke();
            return Task.FromResult(CatalogReloadResult.Success(identity));
        }

        public Task AbortCandidateAsync(CandidateActivationIdentity identity, CancellationToken cancellationToken)
        {
            AbortCandidateCalls++;
            _suspended.Remove(identity.DeviceId);
            return Task.CompletedTask;
        }

        public Task ResumeOperationsAsync(string deviceId, CancellationToken cancellationToken)
        {
            _suspended.Remove(deviceId);
            return Task.CompletedTask;
        }

        public bool IsOperationSuspended(string deviceId) => _suspended.Contains(deviceId);

        public Task ReloadAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FakeDictStore : IDictStore
    {
        public Task<DictTypesPage> GetTypesAsync(int page, int pageSize, string? keyword, CancellationToken cancellationToken) =>
            Task.FromResult(new DictTypesPage([], 1, pageSize, 0));

        public Task<DictTypeRecord?> FindTypeAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult<DictTypeRecord?>(null);

        public Task<DictSnapshotRecord> GetSnapshotAsync(string typeCode, CancellationToken cancellationToken) =>
            Task.FromResult(new DictSnapshotRecord(typeCode, Guid.NewGuid(), 1, []));

        public Task<DictDataRecord?> FindDataAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<DictDataRecord?>(null);

        public Task<DictDataRecord?> FindDataByValueAsync(string typeCode, string value, CancellationToken cancellationToken) =>
            Task.FromResult<DictDataRecord?>(null);

        public Task<int> CountMaterialReferencesAsync(string value, CancellationToken cancellationToken) =>
            Task.FromResult(0);

        public Task<int> CountPalletAreaReferencesAsync(string value, CancellationToken cancellationToken) =>
            Task.FromResult(0);

        public Task<int> CountDeviceTypeReferencesAsync(string value, CancellationToken cancellationToken) =>
            Task.FromResult(0);

        public Task<DictTypeRecord> SaveTypeAsync(
            string typeCode, string typeName, bool isClosed, string? remark,
            Guid? typeInstanceId, string actorUserId, long? expectedVersion,
            RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
            throw new NotImplementedException();

        public Task DeleteTypeAsync(
            string typeCode, Guid typeInstanceId, long expectedVersion,
            RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
            throw new NotImplementedException();

        public Task<DictDataRecord> SaveDataAsync(
            string typeCode, Guid typeInstanceId, Guid? dataId, string label,
            string value, int sortOrder, bool isEnabled, string? remark,
            string? cssClass, string? listClass, string actorUserId,
            long? expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
            throw new NotImplementedException();

        public Task DeleteDataAsync(
            string typeCode, Guid typeInstanceId, Guid? dataId, string value,
            long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
            throw new NotImplementedException();

        public void ClearCache() { }
    }
}

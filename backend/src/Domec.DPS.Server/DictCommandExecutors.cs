using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Dicts;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Contracts.System;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;

namespace Domec.DPS.Server;

/// <summary>
/// DictType.Save：新增或按 Code 更新字典类型。
/// 校验防 ABA 实例 GUID、乐观锁 ExpectedVersion、写入 SQLite WAL 与 Outbox。
/// </summary>
internal sealed class DictTypeSaveCommandExecutor(
    IDictStore dictStore,
    IRuntimeVersionClock versionClock) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.DictTypeSave;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<DictTypeSavePayload>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidDictPayload", "DictType save payload is required.");

            if (string.IsNullOrWhiteSpace(payload.Code) || string.IsNullOrWhiteSpace(payload.Name))
            {
                throw new DomainRuleException("InvalidDictPayload", "Code and Name are required.");
            }

            var (snapshotVersion, streamSequence) = versionClock.Advance();
            var cursor = new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);

            await dictStore.SaveTypeAsync(
                payload.Code,
                payload.Name,
                payload.IsClosed,
                payload.Remark,
                payload.TypeInstanceId,
                command.ActorUserId,
                command.ExpectedVersion,
                cursor,
                cancellationToken).ConfigureAwait(false);

            return CommandExecutionResult.Completed();
        }
        catch (JsonException exception)
        {
            return CommandExecutionResult.Failed("InvalidDictPayload", exception.Message);
        }
        catch (DomainRuleException exception)
        {
            return CommandExecutionResult.Failed(exception.Code, exception.Message);
        }
    }
}

/// <summary>
/// DictType.Delete：物理删除自定义字典类型及其全部关联数据项。
/// 系统内置字典类型禁止删除；强校验 ExpectedVersion 与 TypeInstanceId。
/// </summary>
internal sealed class DictTypeDeleteCommandExecutor(
    IDictStore dictStore,
    IRuntimeVersionClock versionClock) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.DictTypeDelete;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<DictTypeDeletePayload>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidDictPayload", "DictType delete payload is required.");

            if (string.IsNullOrWhiteSpace(payload.Code) || payload.TypeInstanceId == Guid.Empty)
            {
                throw new DomainRuleException("InvalidDictPayload", "Code and TypeInstanceId are required.");
            }
            if (command.ExpectedVersion is null)
            {
                throw new DomainRuleException("ExpectedVersionRequired", "expectedVersion is required to delete dict type.");
            }

            var (snapshotVersion, streamSequence) = versionClock.Advance();
            var cursor = new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);

            await dictStore.DeleteTypeAsync(
                payload.Code,
                payload.TypeInstanceId,
                command.ExpectedVersion.Value,
                cursor,
                cancellationToken).ConfigureAwait(false);

            return CommandExecutionResult.Completed();
        }
        catch (JsonException exception)
        {
            return CommandExecutionResult.Failed("InvalidDictPayload", exception.Message);
        }
        catch (DomainRuleException exception)
        {
            return CommandExecutionResult.Failed(exception.Code, exception.Message);
        }
    }
}

/// <summary>
/// DictData.Save：新增或更新字典明细数据项。
/// 封闭字典类型（is_closed）禁止新增明细；核心项（is_core）禁止停用；
/// 强校验 TypeInstanceId、ExpectedVersion；递增字典类型版本水位并写入 Outbox。
/// </summary>
internal sealed class DictDataSaveCommandExecutor(
    IDictStore dictStore,
    IRuntimeVersionClock versionClock) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.DictDataSave;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<DictDataSavePayload>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidDictPayload", "DictData save payload is required.");

            if (string.IsNullOrWhiteSpace(payload.TypeCode) ||
                payload.TypeInstanceId == Guid.Empty ||
                string.IsNullOrWhiteSpace(payload.Label) ||
                string.IsNullOrWhiteSpace(payload.Value))
            {
                throw new DomainRuleException("InvalidDictPayload", "TypeCode, TypeInstanceId, Label and Value are required.");
            }

            var (snapshotVersion, streamSequence) = versionClock.Advance();
            var cursor = new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);

            await dictStore.SaveDataAsync(
                payload.TypeCode,
                payload.TypeInstanceId,
                payload.Id,
                payload.Label,
                payload.Value,
                payload.OrderNo,
                payload.IsEnabled,
                payload.Remark,
                payload.CssClass,
                payload.ListClass,
                command.ActorUserId,
                command.ExpectedVersion,
                cursor,
                cancellationToken).ConfigureAwait(false);

            return CommandExecutionResult.Completed();
        }
        catch (JsonException exception)
        {
            return CommandExecutionResult.Failed("InvalidDictPayload", exception.Message);
        }
        catch (DomainRuleException exception)
        {
            return CommandExecutionResult.Failed(exception.Code, exception.Message);
        }
    }
}

/// <summary>
/// DictData.Delete：物理删除字典数据项。
/// 封闭字典类型（is_closed）禁止删除明细；内置系统数据项（is_system）禁止删除；
/// 计量单位（UnitOfMeasure）删除时强校验物料引用关系；递增类型版本水位并写入 Outbox。
/// </summary>
internal sealed class DictDataDeleteCommandExecutor(
    IDictStore dictStore,
    IRuntimeVersionClock versionClock) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.DictDataDelete;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<DictDataDeletePayload>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidDictPayload", "DictData delete payload is required.");

            if (string.IsNullOrWhiteSpace(payload.TypeCode) ||
                payload.TypeInstanceId == Guid.Empty ||
                payload.Id == Guid.Empty)
            {
                throw new DomainRuleException("InvalidDictPayload", "Id, TypeCode and TypeInstanceId are required.");
            }
            if (command.ExpectedVersion is null)
            {
                throw new DomainRuleException("ExpectedVersionRequired", "expectedVersion is required to delete dict item.");
            }

            var (snapshotVersion, streamSequence) = versionClock.Advance();
            var cursor = new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);

            await dictStore.DeleteDataAsync(
                payload.TypeCode,
                payload.TypeInstanceId,
                payload.Id,
                payload.Value ?? string.Empty,
                command.ExpectedVersion.Value,
                cursor,
                cancellationToken).ConfigureAwait(false);

            return CommandExecutionResult.Completed();
        }
        catch (JsonException exception)
        {
            return CommandExecutionResult.Failed("InvalidDictPayload", exception.Message);
        }
        catch (DomainRuleException exception)
        {
            return CommandExecutionResult.Failed(exception.Code, exception.Message);
        }
    }
}

using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts.Production;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Commands;

namespace Domec.DPS.Server;

/// <summary>
/// SystemConfig.Save：新增或按 code 更新系统参数。code 唯一且创建后不可变；
/// 更新需 expectedVersion 命中当前 RowVersion；写入经审计与 Single Writer。
/// </summary>
internal sealed class SystemConfigSaveCommandExecutor(
    ISystemConfigStore configStore,
    TimeProvider timeProvider) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.SystemConfigSave;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<SystemConfigSavePayload>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidSystemConfigPayload", "SystemConfig save payload is required.");
            if (string.IsNullOrWhiteSpace(payload.Code) ||
                !IsValidCode(payload.Code))
            {
                throw new DomainRuleException(
                    "InvalidSystemConfigPayload",
                    "code must be a non-empty dot-separated identifier (e.g. 'security.session.lifetimeMinutes').");
            }
            if (string.IsNullOrWhiteSpace(payload.Name))
            {
                throw new DomainRuleException("InvalidSystemConfigPayload", "name must not be empty.");
            }

            var existing = await configStore.FindAsync(payload.Code, cancellationToken).ConfigureAwait(false);
            if (existing is null)
            {
                if (command.ExpectedVersion is not null)
                {
                    throw new DomainRuleException(
                        "SystemConfigNotFound",
                        $"SystemConfig '{payload.Code}' was not found; omit expectedVersion to create it.");
                }
                await configStore.CreateAsync(
                    new SystemConfigRecord(
                        payload.Code,
                        payload.Name,
                        payload.Value,
                        payload.GroupCode,
                        IsSystem: false,
                        payload.OrderNo,
                        payload.Remark,
                        Version: 1,
                        UpdatedBy: command.ActorUserId,
                        UpdatedAt: timeProvider.GetUtcNow()),
                    cancellationToken).ConfigureAwait(false);
                return CommandExecutionResult.Completed();
            }

            if (command.ExpectedVersion is null)
            {
                throw new DomainRuleException(
                    "ExpectedVersionRequired",
                    $"expectedVersion is required to update SystemConfig '{payload.Code}'.");
            }
            if (existing.Version != command.ExpectedVersion.Value)
            {
                throw new DomainRuleException(
                    "SystemConfigVersionConflict",
                    $"Expected SystemConfig version {command.ExpectedVersion.Value}, but current version is {existing.Version}.");
            }

            // 内置参数（is_system）仅允许维护值与说明；分组随原定义保持稳定。
            var groupCode = existing.IsSystem ? existing.GroupCode : payload.GroupCode;
            var orderNo = existing.IsSystem ? existing.OrderNo : payload.OrderNo;
            await configStore.UpdateAsync(
                payload.Code,
                payload.Name,
                payload.Value,
                groupCode,
                orderNo,
                payload.Remark,
                command.ActorUserId,
                existing.Version,
                cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (JsonException exception)
        {
            return CommandExecutionResult.Failed("InvalidSystemConfigPayload", exception.Message);
        }
        catch (DomainRuleException exception)
        {
            return CommandExecutionResult.Failed(exception.Code, exception.Message);
        }
        catch (InvalidOperationException exception)
        {
            // Store 乐观并发竞争：统一映射为稳定冲突码。
            return CommandExecutionResult.Failed("SystemConfigVersionConflict", exception.Message);
        }
    }

    private static bool IsValidCode(string code)
    {
        if (code.Length > 128)
        {
            return false;
        }
        foreach (var segment in code.Split('.'))
        {
            if (segment.Length == 0)
            {
                return false;
            }
            if (!segment.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-'))
            {
                return false;
            }
        }
        return true;
    }
}

/// <summary>
/// SystemConfig.Delete：删除自定义参数；内置参数（is_system）fail-closed 拒绝
/// （SystemConfigIsProtected——内置键承载安全/会话语义，不可在线移除）。
/// </summary>
internal sealed class SystemConfigDeleteCommandExecutor(
    ISystemConfigStore configStore) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.SystemConfigDelete;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<SystemConfigDeletePayload>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidSystemConfigPayload", "SystemConfig delete payload is required.");
            if (string.IsNullOrWhiteSpace(payload.Code))
            {
                throw new DomainRuleException("InvalidSystemConfigPayload", "code must not be empty.");
            }

            var existing = await configStore.FindAsync(payload.Code, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("SystemConfigNotFound", $"SystemConfig '{payload.Code}' was not found.");
            if (existing.IsSystem)
            {
                throw new DomainRuleException(
                    "SystemConfigIsProtected",
                    $"Built-in SystemConfig '{payload.Code}' cannot be deleted; clear its value instead.");
            }

            await configStore.DeleteAsync(payload.Code, cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (JsonException exception)
        {
            return CommandExecutionResult.Failed("InvalidSystemConfigPayload", exception.Message);
        }
        catch (DomainRuleException exception)
        {
            return CommandExecutionResult.Failed(exception.Code, exception.Message);
        }
    }
}

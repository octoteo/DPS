using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Pallets;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Runtime.Devices;
using Domec.DPS.Runtime.Production;

namespace Domec.DPS.Runtime.Commands;

internal sealed class StationCommandExecutor(
    string commandType,
    IProductionRepository repository,
    IInspectionRepository inspection,
    ForkliftOfflineSafetyService forklift,
    IPalletStationMatrixSynchronizer matrix,
    IRuntimeVersionClock clock,
    TimeProvider timeProvider,
    IPalletRepository? palletRepository = null) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public string CommandType => commandType;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(ProductionCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var now = timeProvider.GetUtcNow();
            if (CommandType == CommandTypes.StationRegister)
            {
                if (command.ExpectedVersion.HasValue)
                    return CommandExecutionResult.Failed("UnexpectedVersion", "请重新打开新增工位表单后提交。");
                var config = Parse<StationConfigIntent>(command);
                await PalletBindingHelper.EnsureOptionalActivePalletAsync(palletRepository, config.PalletId, cancellationToken).ConfigureAwait(false);
                var station = PalletStation.Create(config.PalletStationId, config.Configuration(null), now);
                await repository.RegisterPalletStationAsync(station, NextCursor(), cancellationToken).ConfigureAwait(false);
                return CommandExecutionResult.Completed();
            }

            var expected = command.ExpectedVersion
                ?? throw new DomainRuleException("ExpectedVersionRequired", "请刷新工位状态后重试。");
            var presence = CommandType == CommandTypes.StationSetPalletPresence ? Parse<StationSetPalletPresenceIntent>(command) : null;
            var settings = presence is null ? Parse<StationConfigIntent>(command) : null;
            var stationId = PalletStation.NormalizeStationId(presence?.PalletStationId ?? settings!.PalletStationId);
            var existing = await repository.FindPalletStationAsync(stationId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("PalletStationNotFound", $"未找到工位「{stationId}」，请刷新工位列表。");
            if (existing.State != PalletStationState.Empty || !forklift.IsStationInService(existing.Id))
                throw new DomainRuleException("PalletStationNotReady", "请完成托盘清线并恢复工位在线后再修改。");

            // 即使存在预占，也允许撤销空盘在位或停用，以便后续重规划。
            if (presence?.IsPalletPresent != false && settings?.IsEnabled != false)
            {
                var inFlight = await inspection.ReadInFlightBarcodeLabelsAsync(cancellationToken).ConfigureAwait(false);
                if (inFlight.Any(label => label.ReservedPalletStationId == existing.Id))
                    throw new DomainRuleException("PalletStationReserved", "工位存在已预占的来料，请等待在途纸箱处理完成。");
            }

            if (presence is not null)
            {
                await PalletBindingHelper.EnsureOptionalActivePalletAsync(palletRepository, presence.PalletId, cancellationToken).ConfigureAwait(false);
                existing.SetPalletPresence(presence.IsPalletPresent, now, expected, presence.PalletId);
                await repository.UpdatePalletStationAsync(existing, expected, NextCursor(), cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await PalletBindingHelper.EnsureOptionalActivePalletAsync(palletRepository, settings!.PalletId, cancellationToken).ConfigureAwait(false);
                existing.Configure(settings.Configuration(existing.Configuration.PlcIndex), now, expected);
                await repository.UpdatePalletStationConfigurationAsync(existing, expected, NextCursor(), cancellationToken).ConfigureAwait(false);
            }

            matrix.EnqueueStation(existing);
            return CommandExecutionResult.Completed();
        }
        catch (JsonException)
        {
            return CommandExecutionResult.Failed("InvalidProductionPayload", "工位表单格式有误，请检查输入后重试。");
        }
        catch (DomainRuleException exception)
        {
            return CommandExecutionResult.Failed(exception.Code, exception.Message);
        }
    }

    private static T Parse<T>(ProductionCommand command) => JsonSerializer.Deserialize<T>(command.PayloadJson, JsonOptions)
        ?? throw new DomainRuleException("InvalidProductionPayload", "请填写工位表单后提交。");

    private RuntimeEventCursor NextCursor()
    {
        var (snapshotVersion, streamSequence) = clock.Advance();
        return new RuntimeEventCursor(clock.ServerEpoch, snapshotVersion, streamSequence);
    }
}

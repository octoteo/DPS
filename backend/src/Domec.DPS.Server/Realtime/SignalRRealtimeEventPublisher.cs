using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.Materials;
using Domec.DPS.Contracts.Production;
using Domec.DPS.Contracts.Recipes;
using Domec.DPS.Contracts.Runtime;
using Domec.DPS.Contracts.System;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Server.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using DomainProduction = Domec.DPS.Domain.Production;

namespace Domec.DPS.Server.Realtime;

internal sealed class SignalRRealtimeEventPublisher(
    IHubContext<RuntimeHub> hubContext,
    IRuntimeVersionClock versionClock,
    IOptions<ControlLeaseOptions> controlLeaseOptions) : IRealtimeEventPublisher
{
    public ValueTask PublishCommandChangedAsync(
        CommandStateNotification notification,
        CancellationToken cancellationToken) => PublishAsync(notification, cancellationToken);

    public async ValueTask PublishAsync(
        RealtimeNotification notification,
        CancellationToken cancellationToken)
    {
        object envelope = notification switch
        {
            CommandStateNotification command => CommandEnvelope(command),
            RecipeVersionNotification recipe => RecipeEnvelope(recipe),
            BatchNotification batch => BatchEnvelope(batch),
            PalletStationNotification pallet => PalletEnvelope(pallet),
            BarcodeLabelNotification label => BarcodeLabelEnvelope(label),
            RecoveryCaseNotification recovery => RecoveryCaseEnvelope(recovery),
            ControlLeaseNotification controlLease => ControlLeaseEnvelope(controlLease),
            SystemDictUpdatedNotification dict => DictEnvelope(dict),
            PlcDialogNotification dialog => PlcDialogEnvelope(dialog),
            BomChangedNotification bom => BomEnvelope(bom),
            _ => throw new InvalidDataException($"Unsupported realtime event '{notification.EventType}'."),
        };
        await hubContext.Clients.All.SendAsync("RuntimeEvent", envelope, cancellationToken).ConfigureAwait(false);
    }

    private RealtimeEnvelope<CommandStateChanged> CommandEnvelope(CommandStateNotification notification) => new(
        versionClock.ServerEpoch,
        notification.SnapshotVersion,
        notification.StreamSequence,
        notification.OccurredAt,
        notification.EventType,
        new CommandStateChanged(
            notification.CommandId,
            notification.CommandType,
            Enum.Parse<CommandState>(notification.State.ToString()),
            notification.Version,
            notification.CorrelationId,
            notification.FailureCode,
            notification.FailureDetail));

    private RealtimeEnvelope<RecipeVersionChanged> RecipeEnvelope(RecipeVersionNotification notification) => new(
        versionClock.ServerEpoch,
        notification.SnapshotVersion,
        notification.StreamSequence,
        notification.OccurredAt,
        notification.EventType,
        new RecipeVersionChanged(
            notification.RecipeVersionId,
            notification.RecipeId,
            notification.Revision,
            notification.Version,
            Enum.Parse<RecipeLifecycle>(notification.Lifecycle.ToString()),
            Enum.Parse<ProductionEligibilityStatus>(notification.ProductionEligibility.ToString()),
            notification.ContentHash,
            notification.OccurredAt));

    private RealtimeEnvelope<BatchChanged> BatchEnvelope(BatchNotification notification) => new(
        versionClock.ServerEpoch,
        notification.SnapshotVersion,
        notification.StreamSequence,
        notification.OccurredAt,
        notification.EventType,
        new BatchChanged(
            notification.BatchId,
            notification.Version,
            Enum.Parse<BatchStatus>(notification.Status.ToString()),
            notification.ActualQuantity,
            notification.OccurredAt));

    private RealtimeEnvelope<PalletStationChanged> PalletEnvelope(PalletStationNotification notification) => new(
        versionClock.ServerEpoch,
        notification.SnapshotVersion,
        notification.StreamSequence,
        notification.OccurredAt,
        notification.EventType,
        new PalletStationChanged(
            notification.PalletStationId,
            notification.StateVersion,
            Enum.Parse<PalletStationState>(notification.State.ToString()),
            notification.PalletCycleId,
            notification.TotalPlacedCount,
            notification.OccurredAt));

    private RealtimeEnvelope<BarcodeLabelChanged> BarcodeLabelEnvelope(BarcodeLabelNotification notification) => new(
        versionClock.ServerEpoch,
        notification.SnapshotVersion,
        notification.StreamSequence,
        notification.OccurredAt,
        notification.EventType,
        new BarcodeLabelChanged(
            notification.Barcode,
            notification.Version,
            Enum.Parse<LabelStatus>(notification.Status.ToString()),
            Enum.Parse<LinePassStage>(notification.LineStage.ToString()),
            notification.Verdict is null ? null : Enum.Parse<WeightVerdict>(notification.Verdict.Value.ToString()),
            notification.Route is null ? null : Enum.Parse<PalletRoute>(notification.Route.Value.ToString()),
            notification.BlockedReason is null ? null : Enum.Parse<LabelBlockReason>(notification.BlockedReason.Value.ToString()),
            notification.OccurredAt));

    private RealtimeEnvelope<RecoveryCaseChanged> RecoveryCaseEnvelope(RecoveryCaseNotification notification) => new(
        versionClock.ServerEpoch,
        notification.SnapshotVersion,
        notification.StreamSequence,
        notification.OccurredAt,
        notification.EventType,
        new RecoveryCaseChanged(
            notification.CaseId,
            Enum.Parse<RecoveryTargetKind>(notification.TargetKind.ToString()),
            notification.TargetId,
            Enum.Parse<RecoveryCaseStatus>(notification.Status.ToString()),
            notification.Verdict is null ? null : Enum.Parse<RecoveryVerdict>(notification.Verdict.Value.ToString()),
            notification.OccurredAt));

    private RealtimeEnvelope<ControlLeaseChanged> ControlLeaseEnvelope(ControlLeaseNotification notification) => new(
        versionClock.ServerEpoch,
        notification.SnapshotVersion,
        notification.StreamSequence,
        notification.OccurredAt,
        notification.EventType,
        new ControlLeaseChanged(
            notification.LeaseId is null
                ? null
                : new ControlLeaseSnapshot(
                    notification.LeaseId.Value,
                    notification.Target ?? string.Empty,
                    notification.OwnerUserId ?? string.Empty,
                    Enum.Parse<ControlLeaseStatus>(
                        (notification.Status ?? DomainProduction.ControlLeaseStatus.Held).ToString()),
                    notification.LastHeartbeatAt ?? notification.OccurredAt,
                    notification.EndedAt,
                    notification.LeaseVersion ?? 0),
            notification.RemoteControlEnabled,
            controlLeaseOptions.Value.HeartbeatTimeoutSeconds,
            notification.OccurredAt));

    private RealtimeEnvelope<SystemDictUpdated> DictEnvelope(SystemDictUpdatedNotification notification) => new(
        versionClock.ServerEpoch,
        notification.SnapshotVersion,
        notification.StreamSequence,
        notification.OccurredAt,
        notification.EventType,
        new SystemDictUpdated(
            notification.TypeCode,
            notification.TypeInstanceId,
            notification.Version,
            notification.Action,
            notification.OccurredAt));

    private RealtimeEnvelope<PlcDialogChanged> PlcDialogEnvelope(PlcDialogNotification notification) => new(
        versionClock.ServerEpoch,
        notification.SnapshotVersion,
        notification.StreamSequence,
        notification.OccurredAt,
        notification.EventType,
        new PlcDialogChanged(
            notification.Area,
            notification.DialogCode,
            notification.DialogType,
            notification.DialogMessage,
            notification.IsRequested,
            notification.OccurredAt));

    private RealtimeEnvelope<BomChanged> BomEnvelope(BomChangedNotification notification) => new(
        versionClock.ServerEpoch,
        notification.SnapshotVersion,
        notification.StreamSequence,
        notification.OccurredAt,
        notification.EventType,
        new BomChanged(
            notification.BomId,
            notification.BomCode,
            notification.PackagingMaterialCode,
            notification.ChangeKind,
            notification.Version,
            notification.OccurredAt));
}

namespace Domec.DPS.Contracts.Production;

/// <summary>
/// PLC 模态报警弹窗变更事件载荷（SignalR RealtimeEvent: PlcDialogChanged）。
/// </summary>
public sealed record PlcDialogChanged(
    string Area,
    string DialogCode,
    string DialogType,
    string DialogMessage,
    bool IsRequested,
    DateTimeOffset ChangedAt);

using Domec.DPS.Domain.Pallets;

namespace Domec.DPS.Application.Pallets;

/// <summary>
/// 托盘基础资料保存命令意图。
/// </summary>
public sealed record PalletSaveIntent(
    Guid? PalletId,
    string Code,
    string Name,
    string Area,
    PalletStatus Status,
    decimal? LengthMm,
    decimal? WidthMm,
    decimal? HeightMm,
    decimal? MaxLoadKg,
    decimal? MaxStackHeightMm,
    string? Notes);

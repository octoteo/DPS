namespace Domec.DPS.Application.Production;

public sealed record BatchCreateIntent(
    string Code,
    Guid RecipeVersionId,
    int PlannedQuantity,
    string Source);

public sealed record BatchStartIntent(Guid BatchId);

public sealed record BatchCompleteIntent(Guid BatchId);

public sealed record PalletStartCycleIntent(
    string PalletStationId,
    Guid RecipeVersionId,
    Guid? BatchId);

public sealed record PalletRequestClearIntent(string PalletStationId);

public sealed record PalletConfirmClearedIntent(
    string PalletStationId,
    bool PhysicalPalletAbsentConfirmed,
    string PlcResult);


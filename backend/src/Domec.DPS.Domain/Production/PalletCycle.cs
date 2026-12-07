using System.Globalization;
using Domec.DPS.Domain.Common;

namespace Domec.DPS.Domain.Production;

public sealed class PalletCycle
{
    private readonly List<PalletPlacement> _placements = [];

    private PalletCycle() { }

    public Guid Id { get; private set; }
    public string DocumentNo { get; private set; } = string.Empty;
    public string BusinessDate { get; private set; } = string.Empty;
    public bool NeedsFormalDocumentNumber { get; private set; }
    public string PalletStationId { get; private set; } = string.Empty;
    public PalletCycleMaterial Material { get; private set; } = null!;
    public PalletCyclePalletSnapshot? Pallet { get; private set; }
    public RecipeProductionSnapshot Recipe { get; private set; } = null!;
    public PalletCycleStatus Status { get; private set; }
    public int TotalPlacedCount => _placements.Count;
    public int CurrentLayer => _placements.Count == 0 ? 1 : _placements.Max(item => item.LayerNumber);
    public int CurrentLayerCount => _placements.Count(item => item.LayerNumber == CurrentLayer);
    public IReadOnlyList<PalletPlacement> Placements => _placements;
    public string StartedBy { get; private set; } = string.Empty;
    public string? ClearReason { get; private set; }
    public string? ClearedBy { get; private set; }
    public string? ClearDeviceResult { get; private set; }
    public long Version { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? EndedAt { get; private set; }
    public DateTimeOffset? ClearedAt { get; private set; }

    internal static PalletCycle Create(
        Guid id,
        string palletStationId,
        RecipeProductionSnapshot recipe,
        PalletCycleMaterial material,
        string actorUserId,
        DateTimeOffset now,
        string? documentNo = null,
        string? businessDate = null,
        PalletCyclePalletSnapshot? pallet = null)
    {
        if (id == Guid.Empty)
        {
            throw new DomainRuleException("PalletCycleIdentityRequired", "PalletCycleId is required.");
        }
        var localNow = now.ToLocalTime();
        var resolvedDate = string.IsNullOrWhiteSpace(businessDate)
            ? localNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : businessDate.Trim();
        var resolvedDocNo = string.IsNullOrWhiteSpace(documentNo)
            ? $"PRD-{localNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}-{id.ToString("N")[..4].ToUpperInvariant()}"
            : documentNo.Trim();
        return new PalletCycle
        {
            Id = id,
            DocumentNo = resolvedDocNo,
            BusinessDate = resolvedDate,
            NeedsFormalDocumentNumber = string.IsNullOrWhiteSpace(documentNo),
            PalletStationId = palletStationId,
            Material = material,
            Pallet = pallet,
            Recipe = recipe,
            Status = PalletCycleStatus.Active,
            StartedBy = Required(actorUserId, "StartedBy", 128),
            Version = 1,
            StartedAt = now,
            UpdatedAt = now,
        };
    }

    public void AssignDocumentNo(string documentNo)
    {
        DocumentNo = Required(documentNo, "DocumentNo", 64);
        NeedsFormalDocumentNumber = false;
    }

    internal void RecordPlacement(PalletPositionSnapshot position, DateTimeOffset now)
    {
        if (Status != PalletCycleStatus.Active)
        {
            throw new DomainRuleException("ActivePalletCycleRequired", "Only an Active PalletCycle accepts placements.");
        }
        if (_placements.Any(item => item.GlobalSequence == position.GlobalSequence))
        {
            throw new DomainRuleException(
                "PalletPositionAlreadyOccupied",
                $"Pallet position {position.GlobalSequence} is already occupied.");
        }
        _placements.Add(new PalletPlacement(
            position.GlobalSequence,
            position.LayerNumber,
            position.PlacementId,
            now));
        if (_placements.Count == Recipe.TotalBoxes)
        {
            Status = PalletCycleStatus.Completed;
            EndedAt = now;
        }
        UpdatedAt = now;
        Version++;
    }

    internal void RequestClear(string reason, string actorUserId, DateTimeOffset now)
    {
        if (Status is not (PalletCycleStatus.Active or PalletCycleStatus.Completed))
        {
            throw new DomainRuleException("PalletCycleCannotClear", $"PalletCycle in {Status} cannot request clear.");
        }
        ClearReason = Required(reason, "PalletClearReason", 512);
        ClearedBy = Required(actorUserId, "ClearedBy", 128);
        if (Status == PalletCycleStatus.Active)
        {
            Status = PalletCycleStatus.Clearing;
        }
        UpdatedAt = now;
        Version++;
    }

    internal void ConfirmCleared(string plcResult, string actorUserId, DateTimeOffset now)
    {
        if (Status is not (PalletCycleStatus.Clearing or PalletCycleStatus.Completed))
        {
            throw new DomainRuleException("PalletCycleNotClearing", "PalletCycle is not waiting for clear confirmation.");
        }
        if (string.IsNullOrWhiteSpace(ClearReason))
        {
            throw new DomainRuleException("PalletClearRequestRequired", "Clear confirmation requires a prior clear request.");
        }
        ClearedBy = Required(actorUserId, "ClearedBy", 128);
        ClearDeviceResult = Required(plcResult, "PalletClearDeviceResult", 256);
        ClearedAt = now;
        if (Status == PalletCycleStatus.Clearing)
        {
            Status = PalletCycleStatus.ForceEnded;
            EndedAt = now;
        }
        UpdatedAt = now;
        Version++;
    }

    public static PalletCycle Rehydrate(
        Guid id,
        string palletStationId,
        PalletCycleMaterial material,
        RecipeProductionSnapshot recipe,
        PalletCycleStatus status,
        IReadOnlyList<PalletPlacement> placements,
        string startedBy,
        string? clearReason,
        string? clearedBy,
        string? clearDeviceResult,
        long version,
        DateTimeOffset startedAt,
        DateTimeOffset updatedAt,
        DateTimeOffset? endedAt,
        DateTimeOffset? clearedAt,
        string? documentNo = null,
        string? businessDate = null,
        PalletCyclePalletSnapshot? pallet = null)
    {
        var localStart = startedAt.ToLocalTime();
        var cycle = new PalletCycle
        {
            Id = id,
            DocumentNo = string.IsNullOrWhiteSpace(documentNo)
                ? $"PRD-{localStart.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}-{id.ToString("N")[..4].ToUpperInvariant()}"
                : documentNo.Trim(),
            BusinessDate = string.IsNullOrWhiteSpace(businessDate)
                ? localStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : businessDate.Trim(),
            PalletStationId = palletStationId,
            Material = material,
            Pallet = pallet,
            Recipe = recipe,
            Status = status,
            StartedBy = startedBy,
            ClearReason = clearReason,
            ClearedBy = clearedBy,
            ClearDeviceResult = clearDeviceResult,
            Version = version,
            StartedAt = startedAt,
            UpdatedAt = updatedAt,
            EndedAt = endedAt,
            ClearedAt = clearedAt,
        };
        cycle._placements.AddRange(placements.OrderBy(item => item.GlobalSequence));
        return cycle;
    }

    private static string Required(string value, string field, int maximumLength)
    {
        var normalized = value.Trim();
        if (normalized.Length is 0 || normalized.Length > maximumLength)
        {
            throw new DomainRuleException($"Invalid{field}", $"{field} must contain 1..{maximumLength} characters.");
        }
        return normalized;
    }
}


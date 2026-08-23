using System.Collections.Frozen;

namespace Domec.DPS.Communication.Runtime.Integration;

/// <summary>PLC 返回错误所处的握手阶段。</summary>
public enum PlcErrorStage
{
    Accepted = 0,
    Execution = 1,
}

/// <summary>受版本控制的单条 PLC ErrorCode 映射。</summary>
public sealed record PlcErrorMapping
{
    public PlcErrorMapping(
        int rawCode,
        string stableErrorCode,
        PlcErrorStage stage,
        bool retryable,
        bool blocksProduction = true)
    {
        if (string.IsNullOrWhiteSpace(stableErrorCode))
        {
            throw new ArgumentException("Stable ErrorCode is required.", nameof(stableErrorCode));
        }

        RawCode = rawCode;
        StableErrorCode = stableErrorCode;
        Stage = stage;
        Retryable = retryable;
        BlocksProduction = blocksProduction;
    }

    public int RawCode { get; }

    public string StableErrorCode { get; }

    public PlcErrorStage Stage { get; }

    public bool Retryable { get; }

    public bool BlocksProduction { get; }
}

/// <summary>解析后的稳定错误；未知值保留 RawCode 并强制阻断生产。</summary>
public sealed record PlcErrorResolution(
    int RawCode,
    PlcErrorStage Stage,
    string StableErrorCode,
    bool IsKnown,
    bool Retryable,
    bool BlocksProduction);

/// <summary>版本化 PLC ErrorCode 映射目录。</summary>
public sealed class PlcErrorMappingCatalog
{
    private readonly FrozenDictionary<(int RawCode, PlcErrorStage Stage), PlcErrorMapping> _mappings;

    public PlcErrorMappingCatalog(string version, IEnumerable<PlcErrorMapping> mappings)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            throw new ArgumentException("Mapping catalog version is required.", nameof(version));
        }

        ArgumentNullException.ThrowIfNull(mappings);
        Version = version;
        _mappings = mappings.ToFrozenDictionary(mapping => (mapping.RawCode, mapping.Stage));
    }

    public static PlcErrorMappingCatalog Unconfigured { get; } = new("Unconfigured", []);

    public string Version { get; }

    public PlcErrorResolution Resolve(int rawCode, PlcErrorStage stage)
    {
        if (_mappings.TryGetValue((rawCode, stage), out var mapping))
        {
            return new PlcErrorResolution(
                rawCode,
                stage,
                mapping.StableErrorCode,
                IsKnown: true,
                mapping.Retryable,
                mapping.BlocksProduction);
        }

        return new PlcErrorResolution(
            rawCode,
            stage,
            "PLC_ERROR_CODE_UNKNOWN",
            IsKnown: false,
            Retryable: false,
            BlocksProduction: true);
    }
}


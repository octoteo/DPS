using System.ComponentModel.DataAnnotations;
using Domec.DPS.Contracts;

namespace Domec.DPS.Server;

public sealed class ReleaseOptions
{
    public const string SectionName = "Release";

    [Required]
    public string ServerReleaseId { get; init; } = "2.7.0-dev";

    [Required]
    public string HmiReleaseId { get; init; } = "2.7.0-dev";

    [Required]
    public string ApiContractVersion { get; init; } = ContractVersions.Api;

    [Required]
    public string RealtimeContractVersion { get; init; } = ContractVersions.Realtime;
}

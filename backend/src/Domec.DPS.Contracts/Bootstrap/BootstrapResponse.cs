using Domec.DPS.Contracts.Auth;

namespace Domec.DPS.Contracts.Bootstrap;

public sealed record SchemaVersionsResponse(string Dps, string Identity);

public sealed record BootstrapResponse(
    string ApiContractVersion,
    string RealtimeContractVersion,
    string ServerReleaseId,
    string HmiReleaseId,
    SchemaVersionsResponse SchemaVersions,
    string ServerEpoch,
    string RuntimeState,
    bool ServiceReady,
    bool OperationalReady,
    IReadOnlyList<string> OperationalDisabledReasons,
    CurrentUserResponse? CurrentUser,
    DateTimeOffset ServerTime,
    bool ReauthenticationEnabled = true);

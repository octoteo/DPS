using System.Globalization;
using System.Text.Json;
using Domec.DPS.Contracts.Audit;
using Domec.DPS.Contracts.Commands;

namespace Domec.DPS.Contract.Tests;

public sealed class CommandAuditContractTests
{
    [Fact]
    public void AuditListContractIsPagedAndDoesNotExposeCommandPayloadOrRawFailureDetail()
    {
        var response = new CommandAuditPageResponse(
            [new CommandAuditItemResponse(
                Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
                "System.Ping",
                CommandState.Completed,
                "user-1",
                "diagnostic reason",
                7,
                3,
                DateTimeOffset.Parse("2026-08-11T01:00:00+00:00", CultureInfo.InvariantCulture),
                DateTimeOffset.Parse("2026-08-11T01:00:01+00:00", CultureInfo.InvariantCulture),
                "correlation-1",
                null)],
            1,
            50,
            1);

        var json = JsonSerializer.Serialize(response, ContractJson.Options);

        Assert.Contains("\"page\":1", json, StringComparison.Ordinal);
        Assert.Contains("\"state\":\"Completed\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("payload", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("failureDetail", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            typeof(CommandAuditItemResponse).GetProperties(),
            property => property.Name is "PayloadJson" or "FailureDetail");
    }
}

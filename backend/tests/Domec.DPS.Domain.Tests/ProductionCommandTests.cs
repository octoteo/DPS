using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;

namespace Domec.DPS.Domain.Tests;

public sealed class ProductionCommandTests
{
    private static readonly DateTimeOffset CreatedAt = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private static readonly DateTimeOffset TransitionedAt = CreatedAt.AddSeconds(1);

    private static readonly (ProductionCommandStatus Current, ProductionCommandStatus Next)[] AllowedTransitionPairs =
    [
        (ProductionCommandStatus.Requested, ProductionCommandStatus.Validating),
        (ProductionCommandStatus.Requested, ProductionCommandStatus.Rejected),
        (ProductionCommandStatus.Validating, ProductionCommandStatus.Accepted),
        (ProductionCommandStatus.Validating, ProductionCommandStatus.Rejected),
        (ProductionCommandStatus.Accepted, ProductionCommandStatus.Executing),
        (ProductionCommandStatus.Accepted, ProductionCommandStatus.Cancelled),
        (ProductionCommandStatus.Accepted, ProductionCommandStatus.Failed),
        (ProductionCommandStatus.Accepted, ProductionCommandStatus.Unknown),
        (ProductionCommandStatus.Executing, ProductionCommandStatus.Completed),
        (ProductionCommandStatus.Executing, ProductionCommandStatus.Rejected),
        (ProductionCommandStatus.Executing, ProductionCommandStatus.Failed),
        (ProductionCommandStatus.Executing, ProductionCommandStatus.TimedOut),
        (ProductionCommandStatus.Executing, ProductionCommandStatus.Cancelled),
        (ProductionCommandStatus.Executing, ProductionCommandStatus.Unknown),
        (ProductionCommandStatus.Unknown, ProductionCommandStatus.Executing),
        (ProductionCommandStatus.Unknown, ProductionCommandStatus.Completed),
        (ProductionCommandStatus.Unknown, ProductionCommandStatus.Failed),
        (ProductionCommandStatus.Unknown, ProductionCommandStatus.Cancelled),
        (ProductionCommandStatus.TimedOut, ProductionCommandStatus.Unknown),
        (ProductionCommandStatus.Cancelled, ProductionCommandStatus.Unknown),
    ];

    public static TheoryData<ProductionCommandStatus, ProductionCommandStatus> AllowedTransitions
    {
        get
        {
            var data = new TheoryData<ProductionCommandStatus, ProductionCommandStatus>();
            foreach (var (current, next) in AllowedTransitionPairs)
            {
                data.Add(current, next);
            }

            return data;
        }
    }

    public static TheoryData<ProductionCommandStatus, ProductionCommandStatus> InvalidTransitions
    {
        get
        {
            var allowed = AllowedTransitionPairs.ToHashSet();
            var data = new TheoryData<ProductionCommandStatus, ProductionCommandStatus>();

            foreach (var current in Enum.GetValues<ProductionCommandStatus>())
            {
                foreach (var next in Enum.GetValues<ProductionCommandStatus>())
                {
                    if (current != next && !allowed.Contains((current, next)))
                    {
                        data.Add(current, next);
                    }
                }
            }

            return data;
        }
    }

    [Fact]
    public void CreateInitializesRequestedStateAndVersion()
    {
        var command = CreateCommand();

        Assert.Equal(ProductionCommandStatus.Requested, command.Status);
        Assert.Equal(1, command.Version);
        Assert.Equal(CreatedAt, command.CreatedAt);
        Assert.Equal(CreatedAt, command.UpdatedAt);
        Assert.Null(command.FailureCode);
        Assert.Null(command.FailureDetail);
    }

    [Theory]
    [MemberData(nameof(AllowedTransitions))]
    public void TransitionToAcceptsEveryDefinedStateTransition(
        ProductionCommandStatus current,
        ProductionCommandStatus next)
    {
        var command = RehydrateCommand(current);

        command.TransitionTo(next, TransitionedAt);

        Assert.Equal(next, command.Status);
        Assert.Equal(8, command.Version);
        Assert.Equal(TransitionedAt, command.UpdatedAt);
    }

    [Theory]
    [MemberData(nameof(InvalidTransitions))]
    public void TransitionToRejectsEveryUndefinedStateTransitionWithoutMutation(
        ProductionCommandStatus current,
        ProductionCommandStatus next)
    {
        var command = RehydrateCommand(current);

        var exception = Assert.Throws<DomainRuleException>(
            () => command.TransitionTo(next, TransitionedAt, "unexpected", "must not be applied"));

        Assert.Equal("InvalidCommandTransition", exception.Code);
        Assert.Contains($"from {current} to {next}", exception.Message);
        Assert.Equal(current, command.Status);
        Assert.Equal(7, command.Version);
        Assert.Equal(CreatedAt, command.UpdatedAt);
        Assert.Equal("existing-code", command.FailureCode);
        Assert.Equal("existing-detail", command.FailureDetail);
    }

    [Fact]
    public void TransitionToSameStateIsAnIdempotentNoOp()
    {
        var command = RehydrateCommand(ProductionCommandStatus.Executing);

        command.TransitionTo(
            ProductionCommandStatus.Executing,
            TransitionedAt,
            "replacement-code",
            "replacement-detail");

        Assert.Equal(ProductionCommandStatus.Executing, command.Status);
        Assert.Equal(7, command.Version);
        Assert.Equal(CreatedAt, command.UpdatedAt);
        Assert.Equal("existing-code", command.FailureCode);
        Assert.Equal("existing-detail", command.FailureDetail);
    }

    [Fact]
    public void MatchesAcceptsTheSameCommandTypePayloadHashAndActor()
    {
        var command = CreateCommand();

        Assert.True(command.Matches("StartJog", "sha256:payload", "operator-1"));
    }

    [Theory]
    [InlineData("startjog", "sha256:payload", "operator-1")]
    [InlineData("StartJog", "SHA256:PAYLOAD", "operator-1")]
    [InlineData("StartJog", "sha256:payload", "Operator-1")]
    [InlineData("StopJog", "sha256:different", "operator-2")]
    public void MatchesRejectsAnyIdempotencyIdentityMismatch(
        string commandType,
        string payloadHash,
        string actorUserId)
    {
        var command = CreateCommand();

        Assert.False(command.Matches(commandType, payloadHash, actorUserId));
    }

    private static ProductionCommand CreateCommand() =>
        ProductionCommand.Create(
            Guid.Parse("11111111-2222-3333-4444-555555555555"),
            "StartJog",
            "{\"axis\":\"X\",\"direction\":1}",
            "sha256:payload",
            "operator-1",
            "correlation-1",
            "maintenance check",
            42,
            CreatedAt);

    private static ProductionCommand RehydrateCommand(ProductionCommandStatus status) =>
        ProductionCommand.Rehydrate(
            Guid.Parse("11111111-2222-3333-4444-555555555555"),
            "StartJog",
            "{\"axis\":\"X\",\"direction\":1}",
            "sha256:payload",
            "operator-1",
            "correlation-1",
            "maintenance check",
            42,
            status,
            7,
            CreatedAt.AddMinutes(-1),
            CreatedAt,
            "existing-code",
            "existing-detail");
}

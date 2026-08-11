using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Common;
using Domec.DPS.Domain.Commands;

namespace Domec.DPS.Application.Tests;

public sealed class CommandExecutionResultTests
{
    [Fact]
    public void CompletedHasNoFailureMetadata()
    {
        var result = CommandExecutionResult.Completed();

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        Assert.Null(result.FailureCode);
        Assert.Null(result.FailureDetail);
    }

    [Fact]
    public void UnknownRequiresExplicitReconciliationSemantics()
    {
        var result = CommandExecutionResult.Unknown("outcome cannot be proven");

        Assert.Equal(ProductionCommandStatus.Unknown, result.FinalState);
        Assert.Equal("CommandOutcomeUnknown", result.FailureCode);
        Assert.Contains("cannot be proven", result.FailureDetail);
    }

    [Theory]
    [InlineData(typeof(CommandConflictException), "CommandIdPayloadMismatch")]
    [InlineData(typeof(CommandNotFoundException), "CommandNotFound")]
    [InlineData(typeof(QueueCapacityExceededException), "QueueCapacityExceeded")]
    public void ApplicationFailuresExposeStableCodes(Type exceptionType, string expectedCode)
    {
        DpsApplicationException exception = exceptionType == typeof(CommandConflictException)
            ? new CommandConflictException("conflict")
            : exceptionType == typeof(CommandNotFoundException)
                ? new CommandNotFoundException(Guid.NewGuid())
                : new QueueCapacityExceededException();

        Assert.Equal(expectedCode, exception.Code);
    }
}

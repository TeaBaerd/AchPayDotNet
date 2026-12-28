using AchPay.Abstractions.Payments;
using AchPay.Logic.Payments;

namespace AchPay.Logic.Tests;

public sealed class AchPaymentStateMachineTests
{
    private static readonly HashSet<(AchPaymentStatus From, AchPaymentStatus To)> ExpectedAllowed =
    [
        (AchPaymentStatus.Pending, AchPaymentStatus.Batched),
        (AchPaymentStatus.Pending, AchPaymentStatus.Canceled),
        (AchPaymentStatus.Pending, AchPaymentStatus.Failed),
        (AchPaymentStatus.Batched, AchPaymentStatus.FileGenerated),
        (AchPaymentStatus.Batched, AchPaymentStatus.Failed),
        (AchPaymentStatus.FileGenerated, AchPaymentStatus.Transmitted),
        (AchPaymentStatus.FileGenerated, AchPaymentStatus.Failed),
        (AchPaymentStatus.Transmitted, AchPaymentStatus.Settled),
        (AchPaymentStatus.Transmitted, AchPaymentStatus.Returned),
        (AchPaymentStatus.Transmitted, AchPaymentStatus.Failed),
        (AchPaymentStatus.Settled, AchPaymentStatus.Returned)
    ];

    [Fact]
    public void TransitionMatrix_MatchesSpecificationExactly()
    {
        AchPaymentStateMachine stateMachine = new();
        AchPaymentStatus[] allStatuses = Enum.GetValues<AchPaymentStatus>();

        foreach (AchPaymentStatus from in allStatuses)
        {
            foreach (AchPaymentStatus to in allStatuses)
            {
                bool expected = ExpectedAllowed.Contains((from, to));
                Assert.Equal(expected, stateMachine.CanTransition(from, to));
            }
        }
    }

    [Theory]
    [InlineData(AchPaymentStatus.Returned)]
    [InlineData(AchPaymentStatus.Canceled)]
    [InlineData(AchPaymentStatus.Failed)]
    public void TerminalStates_HaveNoOutgoingTransitions(AchPaymentStatus terminalStatus)
    {
        AchPaymentStateMachine stateMachine = new();
        Assert.Empty(stateMachine.GetAllowedTransitions(terminalStatus));
    }

    [Fact]
    public void Cancel_IsAllowedOnlyFromPending()
    {
        AchPaymentStateMachine stateMachine = new();

        foreach (AchPaymentStatus from in Enum.GetValues<AchPaymentStatus>())
        {
            bool canCancel = stateMachine.CanTransition(from, AchPaymentStatus.Canceled);
            Assert.Equal(from == AchPaymentStatus.Pending, canCancel);
        }
    }
}

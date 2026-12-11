using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Services.Workflow;
using Xunit;

namespace HelpDesk.UnitTests.Services.Workflow;

public class StatusTransitionsTests
{
    private const RequestStatus New = RequestStatus.New;
    private const RequestStatus Progress = RequestStatus.InProgress;
    private const RequestStatus Blocked = RequestStatus.BlockedWaitingForApproval;
    private const RequestStatus Resolved = RequestStatus.Resolved;

    /// <summary>Section 4.1 written out once: each allowed change and who may make it.</summary>
    private static readonly Dictionary<(RequestStatus, RequestStatus), TransitionActor> Allowed = new()
    {
        [(New, Progress)] = TransitionActor.Assignee | TransitionActor.Admin | TransitionActor.System,
        [(New, Blocked)] = TransitionActor.System,
        [(Progress, Blocked)] = TransitionActor.Assignee | TransitionActor.Admin,
        [(Blocked, Progress)] = TransitionActor.Assignee | TransitionActor.Admin | TransitionActor.System,
        [(Blocked, New)] = TransitionActor.System,
        [(Blocked, Resolved)] = TransitionActor.System,
        [(Progress, Resolved)] = TransitionActor.Assignee | TransitionActor.Admin,
        [(Resolved, Progress)] = TransitionActor.Requester | TransitionActor.Admin,
    };

    public static TheoryData<RequestStatus, RequestStatus, TransitionActor> EveryPairForEveryActor()
    {
        var data = new TheoryData<RequestStatus, RequestStatus, TransitionActor>();
        foreach (var from in Enum.GetValues<RequestStatus>())
        {
            foreach (var to in Enum.GetValues<RequestStatus>())
            {
                foreach (var actor in new[] { TransitionActor.Requester, TransitionActor.Assignee, TransitionActor.Admin, TransitionActor.System })
                {
                    data.Add(from, to, actor);
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(EveryPairForEveryActor))]
    public void Every_pair_for_every_actor_matches_the_table(RequestStatus from, RequestStatus to, TransitionActor actor)
    {
        // A staff resume out of an approval hold is covered by its own test; this pair uses an Information hold.
        var expected = Allowed.TryGetValue((from, to), out var actors) && (actors & actor) != 0;

        var actual = StatusTransitions.IsAllowed(from, to, actor, from == Blocked ? HoldReason.Information : null);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(TransitionActor.Assignee)]
    [InlineData(TransitionActor.Admin)]
    public void Staff_cannot_resume_a_request_waiting_for_approval(TransitionActor actor)
    {
        Assert.False(StatusTransitions.IsAllowed(Blocked, Progress, actor, HoldReason.Approval));
    }

    [Fact]
    public void The_system_can_resume_a_request_once_the_approval_is_decided()
    {
        Assert.True(StatusTransitions.IsAllowed(Blocked, Progress, TransitionActor.System, HoldReason.Approval));
    }

    [Theory]
    [InlineData(HoldReason.Information)]
    [InlineData(HoldReason.ThirdParty)]
    public void Staff_can_resume_after_an_information_or_third_party_hold(HoldReason reason)
    {
        Assert.True(StatusTransitions.IsAllowed(Blocked, Progress, TransitionActor.Assignee, reason));
    }

    [Theory]
    [InlineData(RequestStatus.New, null, "New")]
    [InlineData(RequestStatus.InProgress, null, "In Progress")]
    [InlineData(RequestStatus.Resolved, null, "Resolved")]
    [InlineData(RequestStatus.BlockedWaitingForApproval, HoldReason.Approval, "Waiting for Approval")]
    [InlineData(RequestStatus.BlockedWaitingForApproval, HoldReason.Information, "Blocked / Waiting")]
    public void Labels_follow_the_hold_reason(RequestStatus status, HoldReason? reason, string expected)
    {
        Assert.Equal(expected, StatusTransitions.Label(status, reason));
    }
}

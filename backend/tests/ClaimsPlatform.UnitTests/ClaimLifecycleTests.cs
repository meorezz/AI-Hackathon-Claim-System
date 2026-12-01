using ClaimsPlatform.Domain;
using FluentAssertions;
using Xunit;

namespace ClaimsPlatform.UnitTests;

public class ClaimLifecycleTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 30, 2, 0, 0, TimeSpan.Zero);
    private readonly Guid _claimant = Guid.NewGuid(), _officer = Guid.NewGuid(), _other = Guid.NewGuid(), _manager = Guid.NewGuid();

    private Claim NewClaim(decimal loss = 8_500) => Claim.Submit(_claimant, ClaimType.Motor, Market.MY, "my-mot-1",
        new DateOnly(2026, 11, 28), "KL", "Rear-ended", loss, highPriorityThreshold: 60_000, T0);

    private Claim Assessed(decimal reserve = 7_800)
    {
        var c = NewClaim();
        c.Assign(_officer, _officer, false, T0);
        c.Assess(_officer, false, reserve, "ok", T0);
        return c;
    }

    [Fact]
    public void Submit_sets_initial_reserve_currency_sla_and_raises_event()
    {
        var c = NewClaim();
        c.Status.Should().Be(ClaimStatus.Submitted);
        c.Currency.Should().Be("MYR");
        c.ReserveAmount.Should().Be(8_500);
        c.SlaDueAt.Should().Be(T0 + Claim.FirstDecisionSla);
        c.DomainEvents.Single().EventType.Should().Be(ClaimEventTypes.Submitted);
    }

    [Fact]
    public void Large_loss_is_high_priority() => NewClaim(75_000).Priority.Should().Be(Priority.High);

    [Fact]
    public void Officer_cannot_take_a_claim_someone_already_owns()
    {
        var c = NewClaim();
        c.Assign(_officer, _officer, false, T0);
        var act = () => c.Assign(_other, _other, false, T0);
        act.Should().Throw<ForbiddenException>();
    }

    [Fact]
    public void Manager_can_reassign()
    {
        var c = NewClaim();
        c.Assign(_officer, _officer, false, T0);
        c.Assign(_other, _manager, true, T0);
        c.AssignedOfficerId.Should().Be(_other);
    }

    [Fact]
    public void Only_assigned_officer_can_assess()
    {
        var c = NewClaim();
        c.Assign(_officer, _officer, false, T0);
        var act = () => c.Assess(_other, false, 1, "x", T0);
        act.Should().Throw<ForbiddenException>();
    }

    [Fact]
    public void Information_request_pauses_sla_and_answer_resumes_review()
    {
        var c = NewClaim();
        c.Assign(_officer, _officer, false, T0);
        var req = c.RequestInformation(_officer, false, "Police report please", T0);
        c.Status.Should().Be(ClaimStatus.AwaitingInformation);

        var originalDue = c.SlaDueAt;
        c.ProvideInformation(_claimant, req.Id, "Attached ref KL-123", T0.AddDays(2));

        c.Status.Should().Be(ClaimStatus.UnderReview);
        c.SlaDueAt.Should().Be(originalDue.AddDays(2));
    }

    [Fact]
    public void Another_claimant_cannot_answer()
    {
        var c = NewClaim();
        c.Assign(_officer, _officer, false, T0);
        var req = c.RequestInformation(_officer, false, "?", T0);
        var act = () => c.ProvideInformation(Guid.NewGuid(), req.Id, "x", T0);
        act.Should().Throw<ForbiddenException>();
    }

    [Fact]
    public void Cannot_approve_before_assessment()
    {
        var c = NewClaim();
        c.Assign(_officer, _officer, false, T0);
        var act = () => c.Approve(_officer, false, 50_000, 100, T0);
        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Officer_approval_is_capped_by_authority_but_manager_is_not()
    {
        var c = Assessed(80_000);
        var act = () => c.Approve(_officer, false, 30_000, 80_000, T0);
        act.Should().Throw<ForbiddenException>().WithMessage("*authority*");

        c.Approve(_manager, true, null, 80_000, T0);
        c.Status.Should().Be(ClaimStatus.Approved);
    }

    [Fact]
    public void Reserve_tracks_liability_through_to_settlement()
    {
        var c = Assessed(7_800);
        c.ReserveAmount.Should().Be(7_800);

        c.Approve(_officer, false, 30_000, 7_500, T0);
        c.ReserveAmount.Should().Be(7_500);       // approved but unpaid: still a liability

        c.Settle(_officer, false, "PAY-1", T0);
        c.ReserveAmount.Should().Be(0);
        c.SettledAmount.Should().Be(7_500);
        c.IsOpen.Should().BeFalse();
    }

    [Fact]
    public void Rejection_releases_reserve_and_closes()
    {
        var c = Assessed();
        c.Reject(_officer, false, "Policy lapsed", T0);
        c.ReserveAmount.Should().Be(0);
        var act = () => c.Assign(_other, _manager, true, T0);
        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Internal_steps_are_hidden_from_claimant_timeline()
    {
        var c = Assessed();
        c.Timeline.Single(t => t.EventType == ClaimEventTypes.Assessed).VisibleToClaimant.Should().BeFalse();
        c.Timeline.Single(t => t.EventType == ClaimEventTypes.Submitted).VisibleToClaimant.Should().BeTrue();
    }

    [Fact]
    public void Every_transition_emits_one_event()
    {
        var c = Assessed();
        c.DomainEvents.Select(e => e.EventType).Should().Equal(
            ClaimEventTypes.Submitted, ClaimEventTypes.Assigned, ClaimEventTypes.Assessed);
    }
}

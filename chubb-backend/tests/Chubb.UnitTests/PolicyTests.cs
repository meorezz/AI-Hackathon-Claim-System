using Chubb.Application;
using Chubb.Domain;
using FluentAssertions;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Chubb.UnitTests;

public class PolicyTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero));

    private Policy NewPolicy() => Policy.Issue("Tan Wei Ming", "travel", "my", 120m, "myr",
        new DateOnly(2026, 12, 1), new DateOnly(2027, 11, 30), _clock);

    [Fact]
    public void Issue_raises_PolicyIssued_and_normalises_codes()
    {
        var p = NewPolicy();
        p.Status.Should().Be(PolicyStatus.Active);
        p.Country.Should().Be("MY");
        p.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<PolicyIssued>();
    }

    [Fact]
    public void Cancel_twice_throws()
    {
        var p = NewPolicy();
        p.Cancel("customer request", _clock);
        var act = () => p.Cancel("again", _clock);
        act.Should().Throw<DomainException>();
    }

    [Theory]
    [InlineData("US")]
    [InlineData("GB")]
    public void Validator_rejects_non_apac_markets(string country)
    {
        var req = new IssuePolicyRequest("A", "TRAVEL", country, 10, "USD", new(2026, 12, 1), new(2027, 1, 1));
        new IssuePolicyValidator().Validate(req).IsValid.Should().BeFalse();
    }
}

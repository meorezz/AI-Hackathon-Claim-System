using FluentValidation;

namespace ClaimsPlatform.Application;

public sealed class RegisterValidator : AbstractValidator<RegisterRequest>
{
    public RegisterValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.Password).NotEmpty().MinimumLength(8);
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(200);
    }
}

public sealed class SubmitClaimValidator : AbstractValidator<SubmitClaimRequest>
{
    public SubmitClaimValidator()
    {
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.Market).IsInEnum();
        RuleFor(x => x.PolicyNumber).NotEmpty().MaximumLength(40);
        RuleFor(x => x.IncidentLocation).NotEmpty().MaximumLength(300);
        RuleFor(x => x.Description).NotEmpty().MaximumLength(4000);
        RuleFor(x => x.EstimatedLoss).GreaterThan(0);
    }
}

public sealed class AssessValidator : AbstractValidator<AssessClaimRequest>
{
    public AssessValidator()
    {
        RuleFor(x => x.ReserveAmount).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Notes).NotEmpty().MaximumLength(4000);
    }
}

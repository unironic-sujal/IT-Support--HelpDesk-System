using FluentValidation;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services;

namespace HelpDesk.Api.Validators;

public sealed class DigestQueryValidator : AbstractValidator<DigestQuery>
{
    public DigestQueryValidator()
    {
        RuleFor(query => query.Days)
            .Must(days => DigestService.Windows.Contains(days))
            .WithMessage("Choose the last 7 or the last 30 days.");
    }
}

public sealed class VolumeReportQueryValidator : AbstractValidator<VolumeReportQuery>
{
    public VolumeReportQueryValidator()
    {
        RuleFor(query => query.Granularity).IsInEnum().WithMessage("Choose day or week.");
        RuleFor(query => query.To)
            .GreaterThanOrEqualTo(query => query.From!.Value)
            .WithMessage("The end date must not be before the start date.")
            .When(query => query.From.HasValue && query.To.HasValue);
        RuleFor(query => query)
            .Must(query => query.To!.Value.DayNumber - query.From!.Value.DayNumber < ReportService.MaxRangeDays)
            .WithName("To")
            .WithMessage($"Choose a range of at most {ReportService.MaxRangeDays} days.")
            .When(query => query.From.HasValue && query.To.HasValue && query.To >= query.From);
    }
}

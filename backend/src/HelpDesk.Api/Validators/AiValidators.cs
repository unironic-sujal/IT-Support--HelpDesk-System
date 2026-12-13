using FluentValidation;
using HelpDesk.Api.Data;
using HelpDesk.Api.Dtos;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Validators;

public sealed class CheckReasonDtoValidator : AbstractValidator<CheckReasonDto>
{
    public CheckReasonDtoValidator(AppDbContext db)
    {
        RuleFor(dto => dto.Reason)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Write your reason first.")
            .MaximumLength(500).WithMessage("The reason can be at most 500 characters.");

        RuleFor(dto => dto.SubCategoryId)
            .Cascade(CascadeMode.Stop)
            .GreaterThan(0).WithMessage("Choose a sub-category.")
            .MustAsync(async (id, cancellationToken) => await db.SubCategories
                .AsNoTracking()
                .AnyAsync(item => item.Id == id && item.IsActive && item.RequiresVpnDetails, cancellationToken))
            .WithMessage("Reasons can only be checked for a VPN request.");
    }
}

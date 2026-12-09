using System.Text.RegularExpressions;
using FluentValidation;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Validators;

public sealed class CreateRequestDtoValidator : AbstractValidator<CreateRequestDto>
{
    private const string AssetTagPattern = "^[A-Za-z0-9-]{3,20}$";

    public CreateRequestDtoValidator(AppDbContext db)
    {
        RuleFor(request => request.Title)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Title is required.")
            .Length(5, 150).WithMessage("Title must be 5 to 150 characters.");

        RuleFor(request => request.Description)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Description is required.")
            .Length(10, 2000).WithMessage("Description must be 10 to 2,000 characters.");

        RuleFor(request => request.SubCategoryId)
            .GreaterThan(0).WithMessage("Choose a sub-category.");

        RuleFor(request => request).CustomAsync(async (request, context, cancellationToken) =>
        {
            if (request.SubCategoryId <= 0)
            {
                return;
            }

            var subCategory = await db.SubCategories
                .AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == request.SubCategoryId && item.IsActive, cancellationToken);

            if (subCategory is null)
            {
                context.AddFailure(nameof(CreateRequestDto.SubCategoryId), "Choose an active sub-category.");
                return;
            }

            // TEMPORARY (removed in Sprint 3, US-14.1): VPN Access needs its own fields and the approval flow.
            if (subCategory.RequiresVpnDetails)
            {
                context.AddFailure(nameof(CreateRequestDto.SubCategoryId), "VPN Access requests are not available yet.");
            }

            CheckAssetTag(context, request.AssetTag, subCategory.AssetTagRule);
            CheckDeviceType(context, request.DeviceType, subCategory.DeviceTypeRule);
            CheckTargetSystem(context, request.TargetSystem, subCategory.RequiresTargetSystem);
        });
    }

    private static void CheckAssetTag(ValidationContext<CreateRequestDto> context, string? value, FieldRule rule)
    {
        if (rule == FieldRule.Hidden)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            if (rule == FieldRule.Required)
            {
                context.AddFailure(nameof(CreateRequestDto.AssetTag), "Asset tag is required.");
            }

            return;
        }

        if (!Regex.IsMatch(value.Trim(), AssetTagPattern))
        {
            context.AddFailure(nameof(CreateRequestDto.AssetTag), "Asset tag may contain letters, digits and hyphens, 3 to 20 characters.");
        }
    }

    private static void CheckDeviceType(ValidationContext<CreateRequestDto> context, DeviceType? value, FieldRule rule)
    {
        if (rule == FieldRule.Hidden)
        {
            return;
        }

        if (value is null)
        {
            if (rule == FieldRule.Required)
            {
                context.AddFailure(nameof(CreateRequestDto.DeviceType), "Device type is required.");
            }

            return;
        }

        if (!Enum.IsDefined(value.Value))
        {
            context.AddFailure(nameof(CreateRequestDto.DeviceType), "Choose a valid device type.");
        }
    }

    private static void CheckTargetSystem(ValidationContext<CreateRequestDto> context, string? value, bool required)
    {
        if (!required)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            context.AddFailure(nameof(CreateRequestDto.TargetSystem), "System or application is required.");
        }
        else if (value.Trim().Length > 100)
        {
            context.AddFailure(nameof(CreateRequestDto.TargetSystem), "System or application must be at most 100 characters.");
        }
    }
}

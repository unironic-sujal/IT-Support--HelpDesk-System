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
    private const int MaxVpnMonths = 3;

    public CreateRequestDtoValidator(AppDbContext db, TimeProvider clock)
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

        RuleFor(request => request.AssistantInteractionId)
            .GreaterThan(0).When(request => request.AssistantInteractionId.HasValue)
            .WithMessage("The assistant draft is not valid.");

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

            CheckAssetTag(context, request.AssetTag, subCategory.AssetTagRule);
            CheckDeviceType(context, request.DeviceType, subCategory.DeviceTypeRule);
            CheckTargetSystem(context, request.TargetSystem, subCategory.RequiresTargetSystem);

            if (subCategory.RequiresVpnDetails)
            {
                CheckVpn(context, request, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime));
            }
        });
    }

    /// <summary>US-14.1: start date not in the past (DD-24), a whole number of months from 1 to 3, a reason of 10 to 500 characters.</summary>
    private static void CheckVpn(ValidationContext<CreateRequestDto> context, CreateRequestDto request, DateOnly today)
    {
        if (request.VpnStartDate is null)
        {
            context.AddFailure(nameof(CreateRequestDto.VpnStartDate), "Start date is required.");
        }
        else if (request.VpnStartDate < today)
        {
            context.AddFailure(nameof(CreateRequestDto.VpnStartDate), "Start date cannot be in the past.");
        }

        var months = request.VpnDurationMonths;
        if (months is null)
        {
            context.AddFailure(nameof(CreateRequestDto.VpnDurationMonths), "Duration is required.");
        }
        else if (months != decimal.Truncate(months.Value))
        {
            context.AddFailure(nameof(CreateRequestDto.VpnDurationMonths), "Duration must be a whole number of months.");
        }
        else if (months < 1)
        {
            context.AddFailure(nameof(CreateRequestDto.VpnDurationMonths), "Duration must be at least 1 month.");
        }
        else if (months > MaxVpnMonths)
        {
            context.AddFailure(nameof(CreateRequestDto.VpnDurationMonths), $"VPN access can be granted for at most {MaxVpnMonths} months under the security policy.");
        }

        var reason = request.VpnReason?.Trim();
        if (string.IsNullOrEmpty(reason))
        {
            context.AddFailure(nameof(CreateRequestDto.VpnReason), "Reason is required.");
        }
        else if (reason.Length is < 10 or > 500)
        {
            context.AddFailure(nameof(CreateRequestDto.VpnReason), "Reason must be 10 to 500 characters.");
        }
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

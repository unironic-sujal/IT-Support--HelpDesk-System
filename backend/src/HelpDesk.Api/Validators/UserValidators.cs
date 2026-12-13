using FluentValidation;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Dtos;

namespace HelpDesk.Api.Validators;

public static class UserRules
{
    public static readonly string[] AllRoles = [Roles.Requester, Roles.Assignee, Roles.Admin];

    /// <summary>The password rule of DD-15: 8 or more characters with upper case, lower case, a digit and a symbol.</summary>
    public static IRuleBuilderOptions<T, string> StrongPassword<T>(this IRuleBuilderInitial<T, string> rule) =>
        rule
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Password is required.")
            .MinimumLength(8).WithMessage("Password must be at least 8 characters.")
            .MaximumLength(128).WithMessage("Password is too long.")
            .Matches("[A-Z]").WithMessage("Password needs an upper case letter.")
            .Matches("[a-z]").WithMessage("Password needs a lower case letter.")
            .Matches("[0-9]").WithMessage("Password needs a digit.")
            .Matches("[^a-zA-Z0-9]").WithMessage("Password needs a symbol.");
}

public sealed class CreateUserDtoValidator : AbstractValidator<CreateUserDto>
{
    public CreateUserDtoValidator()
    {
        RuleFor(dto => dto.FullName).FullName();
        RuleFor(dto => dto.Email).EmailRule();
        RuleFor(dto => dto.Role).RoleRule();
        RuleFor(dto => dto.Department).MaximumLength(100).WithMessage("Department can be at most 100 characters.");
        RuleFor(dto => dto.ReportingManagerId!.Value).GreaterThan(0).WithMessage("Choose a valid reporting manager.").When(dto => dto.ReportingManagerId.HasValue);
        RuleFor(dto => dto.Password).StrongPassword();
    }
}

public sealed class UpdateUserDtoValidator : AbstractValidator<UpdateUserDto>
{
    public UpdateUserDtoValidator()
    {
        RuleFor(dto => dto.FullName).FullName();
        RuleFor(dto => dto.Email).EmailRule();
        RuleFor(dto => dto.Role).RoleRule();
        RuleFor(dto => dto.Department).MaximumLength(100).WithMessage("Department can be at most 100 characters.");
        RuleFor(dto => dto.ReportingManagerId!.Value).GreaterThan(0).WithMessage("Choose a valid reporting manager.").When(dto => dto.ReportingManagerId.HasValue);
    }
}

public sealed class SetPasswordDtoValidator : AbstractValidator<SetPasswordDto>
{
    public SetPasswordDtoValidator() => RuleFor(dto => dto.NewPassword).StrongPassword();
}

public sealed class UserListQueryValidator : AbstractValidator<UserListQuery>
{
    private static readonly int[] AllowedPageSizes = [10, 25, 50];

    public UserListQueryValidator()
    {
        RuleFor(query => query.Page).GreaterThanOrEqualTo(1).WithMessage("Page must be 1 or higher.");
        RuleFor(query => query.PageSize).Must(size => AllowedPageSizes.Contains(size)).WithMessage("Page size must be 10, 25 or 50.");
        RuleFor(query => query.Role!)
            .Must(role => UserRules.AllRoles.Contains(role))
            .WithMessage("Role must be Requester, Assignee or Admin.")
            .When(query => !string.IsNullOrEmpty(query.Role));
        RuleFor(query => query.Search).MaximumLength(100).WithMessage("Search text can be at most 100 characters.");
    }
}

internal static class UserFieldRules
{
    public static IRuleBuilderOptions<T, string> FullName<T>(this IRuleBuilderInitial<T, string> rule) =>
        rule
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Full name is required.")
            .Must(name => name.Trim().Length >= 2).WithMessage("Full name must be at least 2 characters.")
            .MaximumLength(100).WithMessage("Full name can be at most 100 characters.");

    public static IRuleBuilderOptions<T, string> EmailRule<T>(this IRuleBuilderInitial<T, string> rule) =>
        rule
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Email is required.")
            .EmailAddress().WithMessage("Enter a valid email address.")
            .MaximumLength(256).WithMessage("Email is too long.");

    public static IRuleBuilderOptions<T, string> RoleRule<T>(this IRuleBuilderInitial<T, string> rule) =>
        rule
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Role is required.")
            .Must(role => UserRules.AllRoles.Contains(role)).WithMessage("Role must be Requester, Assignee or Admin.");
}

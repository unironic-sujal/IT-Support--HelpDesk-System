using System.Reflection;
using HelpDesk.Api.Common.Dev;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;

namespace HelpDesk.UnitTests.Security;

/// <summary>Lists every API endpoint with who may call it, read from the controllers themselves.</summary>
public static class EndpointInventory
{
    public static IReadOnlyList<string> Describe()
    {
        var lines = new List<string>();
        var controllers = typeof(Program).Assembly.GetTypes()
            .Where(type => typeof(ControllerBase).IsAssignableFrom(type) && !type.IsAbstract);

        foreach (var controller in controllers)
        {
            var prefix = controller.GetCustomAttribute<RouteAttribute>()?.Template;
            foreach (var action in controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                foreach (var verb in action.GetCustomAttributes<HttpMethodAttribute>())
                {
                    lines.Add($"{verb.HttpMethods.Single()} /{RouteOf(prefix, verb.Template)} => {AccessOf(controller, action)}");
                }
            }
        }

        return [.. lines.Order(StringComparer.Ordinal)];
    }

    private static string RouteOf(string? prefix, string? template)
    {
        if (template is not null && (template.StartsWith('/') || template.StartsWith("~/")))
        {
            return template.TrimStart('~', '/');
        }

        return string.Join('/', new[] { prefix, template }.Where(part => !string.IsNullOrEmpty(part)));
    }

    private static string AccessOf(Type controller, MethodInfo action)
    {
        var access = (action.GetCustomAttribute<AllowAnonymousAttribute>() ?? (object?)controller.GetCustomAttribute<AllowAnonymousAttribute>()) is not null
            ? "anonymous"
            : RolesOf(action.GetCustomAttributes<AuthorizeAttribute>()) ?? RolesOf(controller.GetCustomAttributes<AuthorizeAttribute>()) ?? "signed-in";

        if (controller.GetCustomAttribute<DevEndpointsOnlyAttribute>() is not null || action.GetCustomAttribute<DevEndpointsOnlyAttribute>() is not null)
        {
            access += " [dev only]";
        }

        if (controller.GetCustomAttribute<TestEndpointsOnlyAttribute>() is not null || action.GetCustomAttribute<TestEndpointsOnlyAttribute>() is not null)
        {
            access += " [test only]";
        }

        return access;
    }

    private static string? RolesOf(IEnumerable<AuthorizeAttribute> attributes)
    {
        var list = attributes.ToList();
        if (list.Count == 0)
        {
            return null;
        }

        var roles = string.Join(',', list.Select(item => item.Roles).Where(roles => !string.IsNullOrEmpty(roles)));
        return roles.Length == 0 ? "signed-in" : $"role {roles}";
    }
}

using System.Globalization;
using System.Threading.RateLimiting;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Infrastructure.Ai;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace HelpDesk.Api.Infrastructure.Security;

public static class SecurityServiceCollectionExtensions
{
    public const string TrustedProxiesKey = "Security:TrustedProxies";
    public const string CorsPolicyName = "frontend";
    public const string LoginRateLimitPolicy = "login";
    public const string ResetRateLimitPolicy = "reset";
    public const string AiRateLimitPolicy = "ai";

    /// <summary>How many times a minute one client address may ask for a reset link or use one.</summary>
    public const int ResetRequestsPerMinute = 5;

    public static IServiceCollection AddHelpDeskSecurity(this IServiceCollection services, IConfiguration configuration)
    {
        var origins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        services.AddCors(options => options.AddPolicy(
            CorsPolicyName,
            policy => policy
                .WithOrigins(origins)
                .WithHeaders("Authorization", "Content-Type")
                .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE")));

        // The API sits behind nginx, so the real client address arrives in X-Forwarded-For.
        // Without Security:TrustedProxies any caller may name the client (the demo and the tests do). A real deployment lists the
        // networks of its own proxies: the client is then the first address from the right that is not one of them.
        var trustedProxies = (configuration.GetSection(TrustedProxiesKey).Get<string[]>() ?? [])
            .Where(network => !string.IsNullOrWhiteSpace(network))
            .Select(network => System.Net.IPNetwork.Parse(network))
            .ToList();
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
            if (trustedProxies.Count > 0)
            {
                trustedProxies.ForEach(options.KnownIPNetworks.Add);
                options.ForwardLimit = null;
            }
        });

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.AddPolicy(LoginRateLimitPolicy, httpContext =>
            {
                var settings = httpContext.RequestServices.GetRequiredService<ISettingsService>();
                return RateLimitPartition.GetFixedWindowLimiter(
                    httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = settings.GetInt(SettingKeys.AuthLoginRateLimitPerMinute),
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                    });
            });

            // Asking for a reset link and using one have an allowance of their own, so they neither use up nor are starved by sign-ins.
            options.AddPolicy(ResetRateLimitPolicy, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = ResetRequestsPerMinute,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                    }));

            options.AddPolicy(AiRateLimitPolicy, httpContext =>
            {
                var limit = httpContext.RequestServices.GetRequiredService<IOptions<AiOptions>>().Value.CheckRateLimitPerMinute;
                return RateLimitPartition.GetFixedWindowLimiter(
                    httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = limit,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                    });
            });

            options.OnRejected = async (context, _) =>
            {
                var response = context.HttpContext.Response;
                response.StatusCode = StatusCodes.Status429TooManyRequests;
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                }

                var problems = context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
                await problems.TryWriteAsync(new ProblemDetailsContext
                {
                    HttpContext = context.HttpContext,
                    ProblemDetails = new ProblemDetails
                    {
                        Status = StatusCodes.Status429TooManyRequests,
                        Title = "Too many requests",
                        Detail = "Too many attempts. Wait a minute and try again.",
                    },
                });
            };
        });

        return services;
    }

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            var headers = context.Response.Headers;
            headers["X-Content-Type-Options"] = "nosniff";
            headers["X-Frame-Options"] = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            headers["Cross-Origin-Resource-Policy"] = "same-site";

            // The API only answers with data, so nothing it sends may load or run anything. Swagger UI is the exception
            // and exists only when Features:ApiDocs is on.
            if (!context.Request.Path.StartsWithSegments("/swagger"))
            {
                headers["Content-Security-Policy"] = "default-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'; sandbox";
            }

            // Answers hold personal data. Unless a response sets its own caching, no browser or proxy may keep a copy.
            context.Response.OnStarting(() =>
            {
                if (!headers.ContainsKey("Cache-Control"))
                {
                    headers["Cache-Control"] = "no-store";
                    headers["Pragma"] = "no-cache";
                }

                return Task.CompletedTask;
            });

            await next();
        });
}

using System.Text.Json.Serialization;
using FluentValidation;
using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Common.Health;
using HelpDesk.Api.Common.Validation;
using HelpDesk.Api.Data;
using HelpDesk.Api.Infrastructure.Ai;
using HelpDesk.Api.Infrastructure.Auth;
using HelpDesk.Api.Infrastructure.Email;
using HelpDesk.Api.Infrastructure.Reminders;
using HelpDesk.Api.Infrastructure.Security;
using HelpDesk.Api.Services;
using HelpDesk.Api.Services.Attachments;
using HelpDesk.Api.Services.Notifications;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Default");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "ConnectionStrings:Default is not set. Use user-secrets for local runs or the ConnectionStrings__Default environment variable in Docker.");
}

builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlServer(
    connectionString,
    // A cloud database drops a connection now and then (a failover, a busy moment). Those calls are tried again.
    sql => sql.EnableRetryOnFailure(maxRetryCount: 4, maxRetryDelay: TimeSpan.FromSeconds(5), errorNumbersToAdd: null)));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ISettingsService, SettingsService>();
builder.Services.AddHelpDeskIdentity();

builder.Services.AddScoped<DbSeeder>();
builder.Services.AddScoped<DbInitializer>();
builder.Services.AddScoped<ISystemInfoService, SystemInfoService>();
builder.Services.AddScoped<ICatalogService, CatalogService>();
builder.Services.AddScoped<ICatalogAdminService, CatalogAdminService>();
builder.Services.AddScoped<IAiAssistService, AiAssistService>();
builder.Services.AddScoped<IAssignmentService, AssignmentService>();
builder.Services.AddScoped<IApprovalService, ApprovalService>();
builder.Services.AddScoped<IApprovalDecisionService, ApprovalDecisionService>();
builder.Services.AddScoped<IApprovalReminderService, ApprovalReminderService>();
builder.Services.AddScoped<IReplyReminderService, ReplyReminderService>();
builder.Services.AddScoped<ISlaWarningService, SlaWarningService>();
builder.Services.AddScoped<IReportService, ReportService>();
builder.Services.AddScoped<IAuditLogService, AuditLogService>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<IRatingService, RatingService>();
builder.Services.AddScoped<IAiInteractionLog, AiInteractionLog>();
builder.Services.AddScoped<IIntakeService, IntakeService>();
builder.Services.AddScoped<IAssigneeSuggestionService, AssigneeSuggestionService>();
builder.Services.AddScoped<IPrioritySuggestionService, PrioritySuggestionService>();
builder.Services.AddScoped<IThreadAssistService, ThreadAssistService>();
builder.Services.AddScoped<IDigestService, DigestService>();
builder.Services.AddScoped<IAssistantService, AssistantService>();
builder.Services.AddScoped<IRequesterAssistantService, RequesterAssistantService>();
builder.Services.AddScoped<AdminAssistantTools>();
builder.Services.AddScoped<IAdminAssistantService, AdminAssistantService>();
builder.Services.AddSingleton<IAiFeatures, AiFeatures>();
builder.Services.AddScoped<IUserAdminService, UserAdminService>();
builder.Services.AddHostedService<ReminderWorker>();
builder.Services.AddScoped<IRequestNotifier, RequestNotifier>();
builder.Services.AddScoped<IRoutingService, RoutingService>();
builder.Services.AddScoped<IRequestService, RequestService>();
builder.Services.AddScoped<IRequestWorkflowService, RequestWorkflowService>();
builder.Services.AddScoped<IReassignAskService, ReassignAskService>();
builder.Services.AddScoped<ICommentService, CommentService>();
builder.Services.AddSingleton<IAttachmentStorage, FileAttachmentStorage>();
builder.Services.AddScoped<IAttachmentService, AttachmentService>();
builder.Services.AddScoped<ITestResetService, TestResetService>();
builder.Services.AddScoped<ITestToolsService, TestToolsService>();

builder.Services.AddHelpDeskEmail(builder.Configuration);
builder.Services.AddHelpDeskAi(builder.Configuration);
builder.Services.AddHelpDeskAuth(builder.Configuration);
builder.Services.AddHelpDeskSecurity(builder.Configuration);

builder.Services
    .AddControllers(options => options.Filters.Add<ValidationActionFilter>())
    .ConfigureApiBehaviorOptions(options => options.InvalidModelStateResponseFactory = ModelStateErrors.ToValidationException)
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddValidatorsFromAssemblyContaining<Program>();

builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context =>
        context.ProblemDetails.Extensions.TryAdd("traceId", context.HttpContext.TraceIdentifier));
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

builder.Services.AddHttpLogging(options =>
    options.LoggingFields = HttpLoggingFields.RequestMethod
        | HttpLoggingFields.RequestPath
        | HttpLoggingFields.ResponseStatusCode
        | HttpLoggingFields.Duration);

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks().AddDbContextCheck<AppDbContext>("database");

var app = builder.Build();

app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseHttpLogging();
app.UseSecurityHeaders();

if (app.Configuration.GetValue<bool>("Security:HttpsRedirection"))
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

// The API description and Swagger UI list every endpoint, so they exist only where Features:ApiDocs is on (dev and the compose stack).
if (app.Configuration.GetValue<bool>("Features:ApiDocs"))
{
    app.MapOpenApi().AllowAnonymous();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "HelpDesk API v1");
        options.RoutePrefix = "swagger";
        options.DocumentTitle = "HelpDesk IT Support API";
    });
}

app.UseCors(SecurityServiceCollectionExtensions.CorsPolicyName);
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<PasswordChangeRequiredMiddleware>();

app.MapControllers();
app.MapHealthChecks("/health", new HealthCheckOptions { ResponseWriter = HealthResponseWriter.WriteAsync }).AllowAnonymous();

// A deployment runs this first, on its own, with the administrator's login. The API itself then starts with a login that can do less.
if (app.Configuration.GetValue<bool>("Database:MigrateOnly"))
{
    using var scope = app.Services.CreateScope();
    var initializer = scope.ServiceProvider.GetRequiredService<DbInitializer>();
    await initializer.InitializeAsync();
    await initializer.EnsureAppLoginAsync();
    return;
}

if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<DbInitializer>().InitializeAsync();
}
else
{
    await app.Services.GetRequiredService<ISettingsService>().LoadAsync();
}

await app.RunAsync();

public partial class Program;

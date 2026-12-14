using System.Globalization;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Enums;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HelpDesk.Api.Services;

public interface ISettingsService
{
    Task LoadAsync(CancellationToken cancellationToken = default);

    int GetInt(string key);

    string GetString(string key);

    bool GetBool(string key);

    int GetSlaTargetMinutes(Priority priority);
}

/// <summary>Reads AppSettings once at startup and keeps them in memory. Change a value, then restart the API.</summary>
public sealed class SettingsService(IServiceScopeFactory scopeFactory) : ISettingsService
{
    private volatile IReadOnlyDictionary<string, string>? values;

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        values = await db.AppSettings
            .AsNoTracking()
            .ToDictionaryAsync(setting => setting.Key, setting => setting.Value, cancellationToken);

        var identityOptions = scope.ServiceProvider.GetService<IOptions<IdentityOptions>>()?.Value;
        if (identityOptions is not null)
        {
            identityOptions.Lockout.AllowedForNewUsers = true;
            identityOptions.Lockout.MaxFailedAccessAttempts = GetInt(SettingKeys.AuthMaxFailedAccessAttempts);
            identityOptions.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(GetInt(SettingKeys.AuthLockoutMinutes));
        }
    }

    public int GetInt(string key) => int.Parse(GetString(key), CultureInfo.InvariantCulture);

    public bool GetBool(string key) => bool.Parse(GetString(key));

    public string GetString(string key)
    {
        var current = values ?? throw new InvalidOperationException("Settings have not been loaded yet.");
        return current.TryGetValue(key, out var raw) ? raw : throw new InvalidOperationException($"Setting {key} is missing.");
    }

    public int GetSlaTargetMinutes(Priority priority) => GetInt(priority switch
    {
        Priority.Critical => SettingKeys.SlaCritical,
        Priority.High => SettingKeys.SlaHigh,
        Priority.Medium => SettingKeys.SlaMedium,
        Priority.Low => SettingKeys.SlaLow,
        _ => throw new ArgumentOutOfRangeException(nameof(priority), priority, "Unknown priority."),
    });
}
